// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Color;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Jp2;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// Image decoder for JPEG 2000 images: a JP2 or JPX file, or a bare codestream. The first codestream of a
/// JPX file is decoded.
/// </summary>
/// <remarks>
/// <para>
/// The decoder maps the codestream's components to colour. A palette and component mapping, the channel
/// definitions, an enumerated colour space (sRGB, greyscale, sYCC and CMYK) and an ICC profile all apply.
/// Other enumerated colour spaces, such as CIELab, are read as their channel count implies. Use
/// <see cref="Jpeg2000RawDecoder"/> to get the components without any of that.
/// </para>
/// <para>
/// The output has an alpha channel when the file defines an opacity channel, or has one channel more than
/// its colour space needs. Premultiplied opacity is divided out of the colour. Channels beyond that are dropped.
/// </para>
/// <para>
/// The decoder does not go through <c>ImageDecoderUtilities</c>, which wraps <see cref="InvalidMemoryOperationException"/>
/// in <see cref="InvalidImageContentException"/>. A <see cref="MaxSamples"/> or <see cref="MaxMemoryBytes"/> error
/// therefore reaches the caller as <see cref="InvalidMemoryOperationException"/>.
/// </para>
/// </remarks>
public sealed class Jpeg2000Decoder : IImageDecoder, IImageInfoDetector, IColorProfileDecoderOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether the metadata should be ignored when the image is being decoded.
    /// An ignored ICC profile is neither kept nor used for a conversion, so the pixels are read as sRGB.
    /// </summary>
    public bool IgnoreMetadata { get; set; }

    /// <summary>
    /// Gets or sets the conversion from the embedded ICC profile that runs after the pixels are
    /// decoded. Defaults to <see cref="ColorProfileConversion.None"/>. Nothing is converted when
    /// <see cref="IgnoreMetadata"/> is set, when the image has no embedded profile, or when the
    /// embedded profile is corrupt or not supported; the image then keeps its embedded profile.
    /// </summary>
    public ColorProfileConversion ColorProfileConversion { get; set; }

    /// <summary>
    /// Gets or sets the profile to convert to when <see cref="ColorProfileConversion"/> is
    /// <see cref="ColorProfileConversion.ToTargetProfile"/>. Decoding throws when it is missing,
    /// corrupt or not supported.
    /// </summary>
    public IccProfile ColorProfileConversionTarget { get; set; }

    /// <summary>
    /// Gets or sets the number of highest resolution levels to discard, as
    /// <see cref="Jpeg2000RawDecoderOptions.DiscardLevels"/>. The image is then smaller by that many halvings.
    /// <see cref="Identify"/> reports the size at full resolution.
    /// </summary>
    public int DiscardLevels { get; set; }

    /// <summary>
    /// Gets or sets the most samples the decoded components may hold in total, as
    /// <see cref="Jpeg2000RawDecoderOptions.MaxSamples"/>, and the most the decoded image may hold, counting
    /// each channel of each pixel once the components are upsampled. Defaults to 2^28.
    /// </summary>
    public long MaxSamples { get; set; } = 1L << 28;

    /// <summary>
    /// Gets or sets the most bytes the decoder may allocate for the components and its working buffers, as
    /// <see cref="Jpeg2000RawDecoderOptions.MaxMemoryBytes"/>. The decoded image's samples must also fit in it.
    /// Defaults to 2^31.
    /// </summary>
    public long MaxMemoryBytes { get; set; } = 1L << 31;

    /// <inheritdoc/>
    /// <remarks>
    /// Throws <see cref="InvalidImageContentException"/> for malformed input, <see cref="NotSupportedException"/>
    /// for a valid feature that is not supported, and <see cref="InvalidMemoryOperationException"/> when
    /// <see cref="MaxSamples"/> or <see cref="MaxMemoryBytes"/> would be passed.
    /// </remarks>
    public Image<TPixel> Decode<TPixel>(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(configuration, nameof(configuration));
        Guard.NotNull(stream, nameof(stream));

        (Jpeg2000ColorConverter converter, ImageMetadata metadata) = this.Prepare(configuration, stream, Unsafe.SizeOf<TPixel>(), cancellationToken);
        return DecoderColorProfileConversion.Apply(CreateImage<TPixel>(configuration, converter, metadata, cancellationToken), this, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The pixel type follows the output channels and their bit depth, the largest that the colour and
    /// opacity channels have: <see cref="L8"/>, <see cref="La16"/>, <see cref="Rgb24"/> or <see cref="Rgba32"/>
    /// when every channel is 8 bits or less, and <see cref="L16"/>, <see cref="La32"/>, <see cref="Rgb48"/> or
    /// <see cref="Rgba64"/> otherwise.
    /// </remarks>
    public Image Decode(Configuration configuration, Stream stream, CancellationToken cancellationToken)
    {
        Guard.NotNull(configuration, nameof(configuration));
        Guard.NotNull(stream, nameof(stream));

        (Jpeg2000ColorConverter converter, ImageMetadata metadata) = this.Prepare(configuration, stream, pixelBytes: null, cancellationToken);
        Image image = (converter.IsGray, converter.HasAlpha, converter.Bits > 8) switch
        {
            (true, false, false) => CreateImage<L8>(configuration, converter, metadata, cancellationToken),
            (true, true, false) => CreateImage<La16>(configuration, converter, metadata, cancellationToken),
            (false, false, false) => CreateImage<Rgb24>(configuration, converter, metadata, cancellationToken),
            (false, true, false) => CreateImage<Rgba32>(configuration, converter, metadata, cancellationToken),
            (true, false, true) => CreateImage<L16>(configuration, converter, metadata, cancellationToken),
            (true, true, true) => CreateImage<La32>(configuration, converter, metadata, cancellationToken),
            (false, false, true) => CreateImage<Rgb48>(configuration, converter, metadata, cancellationToken),
            (false, true, true) => CreateImage<Rgba64>(configuration, converter, metadata, cancellationToken),
        };

        return DecoderColorProfileConversion.Apply(image, this, cancellationToken);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The size is the image area at full resolution, whatever <see cref="DiscardLevels"/> is. The bits per
    /// pixel are the coded bits of the colour and opacity channels.
    /// </remarks>
    public IImageInfo Identify(Configuration configuration, Stream stream, CancellationToken cancellationToken)
    {
        Guard.NotNull(configuration, nameof(configuration));
        Guard.NotNull(stream, nameof(stream));

        byte[] data = ReadAll(configuration, stream);
        Jpeg2000ColorMetadata colorMetadata = Jpeg2000ColorMetadata.Empty;
        ReadOnlySpan<byte> codestream = data;
        bool isJp2 = data.AsSpan().StartsWith(Jpeg2000Constants.FileSignature);
        if (isJp2)
        {
            Jp2File file = Jp2FileReader.Read(data);
            colorMetadata = file.ColorMetadata;
            codestream = codestream.Slice(file.CodestreamOffset, file.CodestreamLength);
        }
        else
        {
            CheckIsCodestream(data);
        }

        Jpeg2000CodestreamInfo info = Jpeg2000CodestreamDecoder.Identify(codestream);
        Jpeg2000ColorLayout layout = Jpeg2000ColorLayout.Create(colorMetadata, info.ComponentCount);
        ImageMetadata metadata = this.CreateMetadata(layout, isJp2 ? colorMetadata : null, out _);

        int bitsPerPixel = 0;
        for (int i = 0; i < layout.UsedChannelCount; i++)
        {
            Jpeg2000ColorLayout.Source source = layout.Channels[i < layout.ColorChannels.Length ? layout.ColorChannels[i] : layout.OpacityChannel];
            bitsPerPixel += source.PaletteColumn >= 0 && colorMetadata.Palette is { } palette && source.PaletteColumn < palette.ColumnCount
                ? Math.Min(palette.BitDepths[source.PaletteColumn], 31)
                : info.MaxBitDepth;
        }

        return new ImageInfo(new PixelTypeInfo(bitsPerPixel), info.Width, info.Height, metadata);
    }

    /// <summary>Decodes the components and works out how to convert them.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="stream">The stream.</param>
    /// <param name="pixelBytes">The bytes of a pixel of the image, or <see langword="null"/> if its type follows the file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    private (Jpeg2000ColorConverter Converter, ImageMetadata Metadata) Prepare(Configuration configuration, Stream stream, int? pixelBytes, CancellationToken cancellationToken)
    {
        byte[] data = ReadAll(configuration, stream);
        Jpeg2000RawDecoderOptions options = new()
        {
            DiscardLevels = this.DiscardLevels,
            MaxSamples = this.MaxSamples,
            MaxMemoryBytes = this.MaxMemoryBytes,
        };

        bool isJp2 = data.AsSpan().StartsWith(Jpeg2000Constants.FileSignature);
        if (!isJp2)
        {
            CheckIsCodestream(data);
        }

        cancellationToken.ThrowIfCancellationRequested();
        this.CheckAllocatorLimit(configuration.MemoryAllocator, data, isJp2, pixelBytes);
        Jpeg2000RawImage image = isJp2
            ? Jpeg2000RawDecoder.DecodeJp2(data, options, cancellationToken)
            : Jpeg2000RawDecoder.DecodeCodestream(data, options, cancellationToken);

        Jpeg2000ColorLayout layout = Jpeg2000ColorLayout.Create(image.ColorMetadata, image.Components.Count);
        ImageMetadata metadata = this.CreateMetadata(layout, isJp2 ? image.ColorMetadata : null, out IccColorTransform cmykTransform);
        Jpeg2000ColorConverter converter = new(image, layout, cmykTransform);
        this.CheckPixelLimits(converter);
        return (converter, metadata);
    }

    /// <summary>
    /// Refuses, before anything is decoded, an image that the allocator would refuse once the components are decoded.
    /// </summary>
    private void CheckAllocatorLimit(MemoryAllocator allocator, byte[] data, bool isJp2, int? pixelBytes)
    {
        if (this.DiscardLevels is < 0 or > Jpeg2000CodestreamDecoder.MaxDecompositionLevels)
        {
            // The decode rejects the value with the exception that is documented for it.
            return;
        }

        ReadOnlySpan<byte> codestream = data;
        Jpeg2000ColorMetadata colorMetadata = Jpeg2000ColorMetadata.Empty;
        if (isJp2)
        {
            Jp2File file = Jp2FileReader.Read(data);
            colorMetadata = file.ColorMetadata;
            codestream = codestream.Slice(file.CodestreamOffset, file.CodestreamLength);
        }

        ImageSize size = Jpeg2000CodestreamDecoder.ReadImageSize(codestream);
        long pixels = size.ReducedArea(this.DiscardLevels).Area;
        long limit = allocator.MemoryGroupAllocationLimitBytes;

        // No pixel type that the file can pick is larger than Rgba64.
        if (pixels <= limit / (pixelBytes ?? sizeof(ulong)))
        {
            return;
        }

        int bytesPerPixel = pixelBytes ?? GetPixelBytes(size, colorMetadata);
        if (pixels > limit / bytesPerPixel)
        {
            throw new InvalidMemoryOperationException($"Attempted to allocate a buffer for {pixels} pixels of {bytesPerPixel} bytes that exceeded the limit {limit}.");
        }
    }

    /// <summary>Gets the bytes of a pixel of the type that <see cref="Decode(Configuration, Stream, CancellationToken)"/> picks.</summary>
    private static int GetPixelBytes(ImageSize size, Jpeg2000ColorMetadata colorMetadata)
    {
        Jpeg2000ColorLayout layout = Jpeg2000ColorLayout.Create(colorMetadata, size.Components.Length);
        int deepest = 1;
        for (int i = 0; i < layout.UsedChannelCount; i++)
        {
            Jpeg2000ColorLayout.Source source = layout.Channels[i < layout.ColorChannels.Length ? layout.ColorChannels[i] : layout.OpacityChannel];
            int depth = source.PaletteColumn >= 0 && colorMetadata.Palette is { } palette && source.PaletteColumn < palette.ColumnCount
                ? palette.BitDepths[source.PaletteColumn]
                : size.Components[source.Component].BitDepth;
            deepest = Math.Max(deepest, depth);
        }

        int channels = (layout.IsGray ? 1 : 3) + (layout.HasAlpha ? 1 : 0);
        return channels * (deepest > 8 ? sizeof(ushort) : sizeof(byte));
    }

    private void CheckPixelLimits(Jpeg2000ColorConverter converter)
    {
        long samples = (long)converter.Width * converter.Height * converter.ChannelCount;
        long bytes = samples * (converter.Bits > 8 ? sizeof(ushort) : sizeof(byte));
        if (samples > this.MaxSamples || bytes > this.MaxMemoryBytes)
        {
            throw new InvalidMemoryOperationException("The decoded JPEG 2000 image holds more samples than MaxSamples or MaxMemoryBytes allows.");
        }
    }

    private ImageMetadata CreateMetadata(Jpeg2000ColorLayout layout, Jpeg2000ColorMetadata colorMetadata, out IccColorTransform cmykTransform)
    {
        cmykTransform = null;
        ImageMetadata metadata = new();
        if (this.IgnoreMetadata)
        {
            return metadata;
        }

        Jpeg2000Metadata format = metadata.GetFormatMetadata(Jpeg2000Format.Instance);
        format.ColorMetadata = colorMetadata;
        IccProfile profile = layout.Profile;
        if (profile is null)
        {
            return metadata;
        }

        format.EmbeddedIccProfile = profile.DeepClone();
        if (layout.Kind == Jpeg2000ColorKind.Cmyk)
        {
            DecoderColorProfileConversion.TryCreateCmykTransform(this, profile, out cmykTransform);
        }

        metadata.IccProfile = this.GetPixelProfile(layout, profile, cmykTransform);
        return metadata;
    }

    /// <summary>
    /// Gets the profile that describes the decoded pixels: the embedded one when it matches the colour space,
    /// the conversion target when a CMYK transform will convert the pixels, and otherwise <see langword="null"/>.
    /// </summary>
    private IccProfile GetPixelProfile(Jpeg2000ColorLayout layout, IccProfile embedded, IccColorTransform cmykTransform)
    {
        if (cmykTransform is not null)
        {
            return DecoderColorProfileConversion.GetConvertedProfile(this);
        }

        return layout.Kind is Jpeg2000ColorKind.Gray or Jpeg2000ColorKind.Rgb
            && DecoderColorProfileConversion.CanBePixelProfile(embedded, layout.IsGray)
            ? embedded.DeepClone()
            : null;
    }

    internal static Image<TPixel> CreateImage<TPixel>(Configuration configuration, Jpeg2000ColorConverter converter, ImageMetadata metadata, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Image<TPixel> image = null;
        try
        {
            image = new(configuration, converter.Width, converter.Height, metadata);
            int width = converter.Width;
            int channels = converter.ChannelCount;
            float scale = 1F / ((1 << converter.Bits) - 1);
            ushort[] row = new ushort[width * channels];
            using IMemoryOwner<Vector4> vectors = configuration.MemoryAllocator.Allocate<Vector4>(width);
            Span<Vector4> vectorRow = vectors.GetSpan();
            Buffer2D<TPixel> pixels = image.Frames.RootFrame.PixelBuffer;
            for (int y = 0; y < converter.Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                converter.ConvertRow(y, row);
                FillVectors(row, vectorRow, channels, converter.IsGray, converter.HasAlpha, scale);
                PixelOperations<TPixel>.Instance.FromVector4Destructive(configuration, vectorRow, pixels.DangerousGetRowSpan(y), PixelConversionModifiers.Scale);
            }

            return image;
        }
        catch
        {
            image?.Dispose();
            throw;
        }
    }

    private static void FillVectors(ReadOnlySpan<ushort> row, Span<Vector4> vectors, int channels, bool gray, bool alpha, float scale)
    {
        for (int x = 0; x < vectors.Length; x++)
        {
            ReadOnlySpan<ushort> p = row.Slice(x * channels, channels);
            float a = alpha ? p[channels - 1] * scale : 1F;
            vectors[x] = gray
                ? new Vector4(p[0] * scale, p[0] * scale, p[0] * scale, a)
                : new Vector4(p[0] * scale, p[1] * scale, p[2] * scale, a);
        }
    }

    private static void CheckIsCodestream(byte[] data)
    {
        if (data.Length < 2 || data[0] != 0xFF || data[1] != 0x4F)
        {
            throw new InvalidImageContentException("The data is neither a JP2 file nor a JPEG 2000 codestream.");
        }
    }

    private static byte[] ReadAll(Configuration configuration, Stream stream)
    {
        BufferedReadStream buffered = stream as BufferedReadStream ?? new BufferedReadStream(configuration, stream);
        try
        {
            long length = buffered.Length - buffered.Position;
            if (length > int.MaxValue)
            {
                throw new InvalidImageContentException("The JPEG 2000 file is too large.");
            }

            byte[] data = new byte[length];
            int read = 0;
            while (read < data.Length)
            {
                int n = buffered.Read(data, read, data.Length - read);
                if (n == 0)
                {
                    break;
                }

                read += n;
            }

            if (read != data.Length)
            {
                Array.Resize(ref data, read);
            }

            return data;
        }
        finally
        {
            if (!ReferenceEquals(buffered, stream))
            {
                buffered.Dispose();
            }
        }
    }
}
