// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Numerics;
using System.Threading;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// Develops a raw image into an RGB image. It works full-frame in float32, one plane per channel, and knows no file format.
/// </summary>
/// <remarks>
/// The stages run in this order: black and white levels, white balance and exposure (one gain per channel),
/// demosaicing, clipping at the lowest white-balanced saturation level (the white level's place in the encoding
/// range, so a frame that clips is no brighter than one that does not), the colour matrix, clamping, the output
/// transfer curve. The clip comes before the matrix because only then is a saturated pixel still neutral: a pixel
/// that one channel clipped would otherwise leave the matrix tinted.
/// </remarks>
internal static class RawDeveloper
{
    private const int RowBand = 32;

    /// <summary>
    /// The highest ratio between two white balance multipliers. Demosaicing calculates one channel from its difference
    /// to another in <see cref="float"/>, so the channel with the lowest gain loses precision in proportion to the
    /// ratio. At this ratio the error is about 1/65535.
    /// </summary>
    private const float MaxMultiplierRatio = 100;

    // Multipliers that are rounded to float, and the division, can put a ratio of exactly the limit two steps above it.
    private const float RatioTolerance = 1 + (1F / (1 << 22));

    /// <summary>
    /// Develops a raw mosaic.
    /// </summary>
    /// <typeparam name="TPixel">The pixel type of the result.</typeparam>
    /// <param name="mosaic">The mosaic. It is not changed.</param>
    /// <param name="parameters">What the container knows about the image.</param>
    /// <param name="options">The development options.</param>
    /// <param name="configuration">The configuration, whose allocator limits apply.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The image, the size of the mosaic's active area.</returns>
    /// <exception cref="ArgumentException">The custom white balance or the camera matrix cannot be used.</exception>
    /// <exception cref="InvalidImageContentException">The levels or the as-shot white balance cannot be used.</exception>
    /// <exception cref="InvalidMemoryOperationException">The planes or the image are too large to allocate.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static Image<TPixel> Develop<TPixel>(
        RawMosaic mosaic,
        RawDevelopmentParameters parameters,
        RawDevelopmentOptions options,
        Configuration configuration,
        CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(mosaic, nameof(mosaic));
        Guard.NotNull(parameters, nameof(parameters));
        Guard.NotNull(options, nameof(options));
        Guard.NotNull(configuration, nameof(configuration));

        Gains gains = ResolveGains(parameters, options);
        IRawDemosaicer demosaicer = GetDemosaicer(options.DemosaicQuality);
        Rectangle area = mosaic.ActiveArea;

        using RawRgbPlanes planes = RawRgbPlanes.Allocate(configuration.MemoryAllocator, area.Width, area.Height);
        float clipLevel = FillPlanes(mosaic, gains, planes, cancellationToken);
        demosaicer.Demosaic(planes, mosaic.Pattern, configuration.MemoryAllocator, cancellationToken);
        return Finish<TPixel>(planes, parameters, options, clipLevel, configuration, cancellationToken);
    }

    /// <summary>
    /// Develops an image that already has three channels, joining after demosaicing. The planes hold linear camera
    /// RGB with the black level subtracted and 1 as the saturation level.
    /// </summary>
    /// <typeparam name="TPixel">The pixel type of the result.</typeparam>
    /// <param name="cameraRgb">The planes. They are overwritten.</param>
    /// <param name="parameters">What the container knows about the image.</param>
    /// <param name="options">The development options.</param>
    /// <param name="configuration">The configuration, whose allocator limits apply.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The image.</returns>
    /// <exception cref="ArgumentException">The custom white balance or the camera matrix cannot be used.</exception>
    /// <exception cref="InvalidImageContentException">The as-shot white balance cannot be used.</exception>
    /// <exception cref="InvalidMemoryOperationException">The image is too large to allocate.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static Image<TPixel> Develop<TPixel>(
        RawRgbPlanes cameraRgb,
        RawDevelopmentParameters parameters,
        RawDevelopmentOptions options,
        Configuration configuration,
        CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(cameraRgb, nameof(cameraRgb));
        Guard.NotNull(parameters, nameof(parameters));
        Guard.NotNull(options, nameof(options));
        Guard.NotNull(configuration, nameof(configuration));

        Gains gains = ResolveGains(parameters, options);
        for (int channel = 0; channel < 3; channel++)
        {
            Buffer2D<float> plane = cameraRgb.Plane(channel);
            float gain = gains.Channel(channel);
            for (int y = 0; y < plane.Height; y++)
            {
                ThrowIfCancelled(y, cancellationToken);
                foreach (ref float value in plane.DangerousGetRowSpan(y))
                {
                    value *= gain;
                }
            }
        }

        return Finish<TPixel>(cameraRgb, parameters, options, gains.ClipLevel, configuration, cancellationToken);
    }

    private static IRawDemosaicer GetDemosaicer(RawDemosaicQuality quality)
        => quality switch
        {
            RawDemosaicQuality.Fast => HamiltonAdamsDemosaicer.Instance,
            RawDemosaicQuality.Quality => DlmmseDemosaicer.Instance,
            _ => throw new ArgumentOutOfRangeException(nameof(quality), quality, "Unknown demosaicing quality."),
        };

    /// <summary>
    /// Applies the levels and the gains. Each photosite's value goes to the plane of its colour. Samples are
    /// scaled by the whole encoding range above black, so that brightness does not depend on where the
    /// sensor clips.
    /// </summary>
    /// <returns>
    /// The level at which a saturated photosite lies once the gains are applied: the lowest gain times the
    /// saturation <c>(white - black) / (maximum - black)</c>, the lowest over the CFA places. It is the lowest
    /// gain when the sensor saturates at the maximum.
    /// </returns>
    private static float FillPlanes(RawMosaic mosaic, Gains gains, RawRgbPlanes planes, CancellationToken cancellationToken)
    {
        Rectangle area = mosaic.ActiveArea;
        CfaPattern pattern = mosaic.Pattern;

        Span<float> black = stackalloc float[CfaPosition.Count];
        Span<float> scale = stackalloc float[CfaPosition.Count];
        float saturation = 1;
        for (int position = 0; position < CfaPosition.Count; position++)
        {
            int row = position >> 1;
            int column = position & 1;
            float blackLevel = mosaic.BlackLevel.At(row, column);
            float range = mosaic.SampleMaximum - blackLevel;
            float clipRange = mosaic.WhiteLevel - blackLevel;
            if (!(clipRange > 0) || !(range >= clipRange) || float.IsInfinity(range))
            {
                throw new InvalidImageContentException($"The white level {mosaic.WhiteLevel} is not above the black level {blackLevel}, or the sample maximum {mosaic.SampleMaximum} is below it.");
            }

            saturation = Math.Min(saturation, clipRange / range);

            black[position] = blackLevel;
            scale[position] = gains.Channel((int)pattern.ColorAt(row, column)) / range;
        }

        for (int y = 0; y < area.Height; y++)
        {
            ThrowIfCancelled(y, cancellationToken);

            ReadOnlySpan<ushort> source = mosaic.Samples.DangerousGetRowSpan(area.Y + y).Slice(area.X, area.Width);
            for (int phase = 0; phase < 2; phase++)
            {
                int position = CfaPosition.IndexOf(y, phase);
                Span<float> destination = planes.Plane((int)pattern.ColorAt(y, phase)).DangerousGetRowSpan(y);
                float blackLevel = black[position];
                float factor = scale[position];
                for (int x = phase; x < source.Length; x += 2)
                {
                    destination[x] = (source[x] - blackLevel) * factor;
                }
            }
        }

        return saturation * gains.ClipLevel;
    }

    private static Gains ResolveGains(RawDevelopmentParameters parameters, RawDevelopmentOptions options)
    {
        RawWhiteBalanceMultipliers multipliers;
        switch (options.WhiteBalance)
        {
            case RawWhiteBalance.AsShot when parameters.AsShotWhiteBalance is { } asShot:
                if (!asShot.IsValid)
                {
                    throw new InvalidImageContentException("The as-shot white balance multipliers are not positive finite numbers.");
                }

                multipliers = asShot;
                break;
            case RawWhiteBalance.AsShot:
            case RawWhiteBalance.Daylight:
                multipliers = DaylightMultipliers(parameters);
                break;
            case RawWhiteBalance.Custom:
                if (options.CustomWhiteBalance is not { IsValid: true } custom)
                {
                    throw new ArgumentException("Custom white balance needs positive finite CustomWhiteBalance multipliers.", nameof(options));
                }

                multipliers = custom;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(options), options.WhiteBalance, "Unknown white balance.");
        }

        // The lowest multiplier belongs to the channel that saturates first once balanced. Scaling it to 1 makes
        // every channel clip at that level, so a clipped highlight is neutral at s · exposure, where
        // s = (white - black) / (maximum - black): grey, not white, when the sensor clips below the maximum.
        float lowest = Math.Min(multipliers.Red, Math.Min(multipliers.Green, multipliers.Blue));
        var ratios = new RawWhiteBalanceMultipliers(multipliers.Red / lowest, multipliers.Green / lowest, multipliers.Blue / lowest);
        float highestRatio = Math.Max(ratios.Red, Math.Max(ratios.Green, ratios.Blue));
        if (!ratios.IsValid || highestRatio > MaxMultiplierRatio * RatioTolerance)
        {
            string message = $"The white balance multipliers are too far apart: the ratio of the highest to the lowest is above {MaxMultiplierRatio}.";
            if (options.WhiteBalance == RawWhiteBalance.AsShot && parameters.AsShotWhiteBalance is not null)
            {
                throw new InvalidImageContentException(message);
            }

            // The camera matrix gives the daylight multipliers.
            throw new ArgumentException(message, options.WhiteBalance == RawWhiteBalance.Custom ? nameof(options) : nameof(parameters));
        }

        float exposure = (float)Math.Pow(2, options.ExposureEv);
        return new Gains(ratios.Red * exposure, ratios.Green * exposure, ratios.Blue * exposure, exposure);
    }

    /// <summary>
    /// The multipliers for which the camera's response to a D65 neutral comes out equal in all channels. The matrix
    /// maps that response to the D65 white, so the response is the matrix's inverse applied to the white.
    /// </summary>
    private static RawWhiteBalanceMultipliers DaylightMultipliers(RawDevelopmentParameters parameters)
    {
        double[] response = NeutralResponse(parameters);
        return new RawWhiteBalanceMultipliers((float)(response[1] / response[0]), 1, (float)(response[1] / response[2]));
    }

    private static double[] NeutralResponse(RawDevelopmentParameters parameters)
    {
        double[] inverse = RawColorMath.Invert(parameters.CameraToXyz.ToRowMajor());
        if (inverse is null)
        {
            throw new ArgumentException("The camera colour matrix cannot be inverted.", nameof(parameters));
        }

        double[] response = RawColorMath.Transform(inverse, RawColorMath.WhiteXyz(0.3127, 0.3290));
        if (!(response[0] > 0 && response[1] > 0 && response[2] > 0))
        {
            throw new ArgumentException("The camera colour matrix gives a D65 neutral a negative response.", nameof(parameters));
        }

        return response;
    }

    /// <summary>
    /// Gets the matrix from balanced camera RGB to the output space's linear RGB. Balanced camera RGB
    /// is scaled per channel by the response to a D65 neutral, so that a balanced neutral maps to the D65
    /// white whatever white balance made it neutral.
    /// </summary>
    private static float[] CombinedMatrix(RawDevelopmentParameters parameters, RawOutputSpace space)
    {
        double[] cameraToXyz = RawColorMath.Multiply(parameters.CameraToXyz.ToRowMajor(), RawColorMath.Diagonal(NeutralResponse(parameters)));
        double[] combined = RawColorMath.Multiply(space.XyzD65ToLinear(), cameraToXyz);
        var result = new float[9];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = (float)combined[i];
        }

        return result;
    }

    private static Image<TPixel> Finish<TPixel>(
        RawRgbPlanes planes,
        RawDevelopmentParameters parameters,
        RawDevelopmentOptions options,
        float clipLevel,
        Configuration configuration,
        CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        RawOutputSpace space = RawOutputSpace.For(options.ColorSpace);
        float[] m = space.UsesMatrix ? CombinedMatrix(parameters, space) : null;
        bool clip = options.HighlightMode == RawHighlightMode.Clip;
        float ceiling = clip ? 1 : float.PositiveInfinity;
        PixelOperations<TPixel> operations = PixelOperations<TPixel>.Instance;

        var image = new Image<TPixel>(configuration, planes.Width, planes.Height, new ImageMetadata());
        try
        {
            image.Metadata.IccProfile = space.CreateProfile();
            Buffer2D<TPixel> pixels = image.GetRootFramePixelBuffer();
            using IMemoryOwner<Vector4> scratch = configuration.MemoryAllocator.Allocate<Vector4>(planes.Width);
            Span<Vector4> vectors = scratch.Memory.Span;

            for (int y = 0; y < planes.Height; y++)
            {
                ThrowIfCancelled(y, cancellationToken);

                Span<float> red = planes.Plane(0).DangerousGetRowSpan(y);
                Span<float> green = planes.Plane(1).DangerousGetRowSpan(y);
                Span<float> blue = planes.Plane(2).DangerousGetRowSpan(y);
                for (int x = 0; x < red.Length; x++)
                {
                    float r = red[x];
                    float g = green[x];
                    float b = blue[x];
                    if (clip)
                    {
                        r = Math.Min(r, clipLevel);
                        g = Math.Min(g, clipLevel);
                        b = Math.Min(b, clipLevel);
                    }

                    if (m != null)
                    {
                        float lr = (m[0] * r) + (m[1] * g) + (m[2] * b);
                        float lg = (m[3] * r) + (m[4] * g) + (m[5] * b);
                        b = (m[6] * r) + (m[7] * g) + (m[8] * b);
                        r = lr;
                        g = lg;
                    }

                    red[x] = Math.Min(Math.Max(r, 0), ceiling);
                    green[x] = Math.Min(Math.Max(g, 0), ceiling);
                    blue[x] = Math.Min(Math.Max(b, 0), ceiling);
                }

                space.Encode(red);
                space.Encode(green);
                space.Encode(blue);
                for (int x = 0; x < red.Length; x++)
                {
                    vectors[x] = new Vector4(red[x], green[x], blue[x], 1);
                }

                operations.FromVector4Destructive(configuration, vectors.Slice(0, red.Length), pixels.DangerousGetRowSpan(y));
            }

            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    private static void ThrowIfCancelled(int row, CancellationToken cancellationToken)
    {
        if (row % RowBand == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private readonly struct Gains
    {
        private readonly float red;
        private readonly float green;
        private readonly float blue;

        public Gains(float red, float green, float blue, float clipLevel)
        {
            this.red = red;
            this.green = green;
            this.blue = blue;
            this.ClipLevel = clipLevel;
        }

        /// <summary>
        /// Gets the level at which the channel that saturates first clips, once the gains are applied.
        /// </summary>
        public float ClipLevel { get; }

        public float Channel(int channel) => channel == 0 ? this.red : channel == 1 ? this.green : this.blue;
    }
}
