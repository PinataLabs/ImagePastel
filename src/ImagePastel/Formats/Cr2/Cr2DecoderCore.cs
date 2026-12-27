// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Reads a Canon CR2 file.
/// </summary>
internal sealed class Cr2DecoderCore : IImageDecoderInternals
{
    private const int MosaicBitsPerPixel = 16;

    private const int DevelopedBitsPerPixel = 48;

    // The first directory of a CR2 file is the embedded preview, and these say how the file stores it. They are
    // wrong for every image this decoder returns, and in a saved copy the offsets would point at other data.
    private static readonly ExifTag[] PreviewStorageTags =
    {
        ExifTag.ImageWidth,
        ExifTag.ImageLength,
        ExifTag.BitsPerSample,
        ExifTag.Compression,
        ExifTag.StripOffsets,
        ExifTag.StripByteCounts,
    };

    private readonly Cr2DecodeTarget target;

    private readonly bool ignoreMetadata;

    private readonly RawDevelopmentOptions development;

    public Cr2DecoderCore(Configuration configuration)
        : this(configuration, null)
    {
    }

    public Cr2DecoderCore(Configuration configuration, ICr2DecoderOptions options)
    {
        this.Configuration = configuration ?? Configuration.Default;
        this.target = options?.Target ?? Cr2DecodeTarget.Developed;
        this.development = options?.Development ?? new RawDevelopmentOptions();
        this.ignoreMetadata = options?.IgnoreMetadata ?? false;
    }

    /// <inheritdoc/>
    public Configuration Configuration { get; }

    /// <inheritdoc/>
    public Size Dimensions { get; private set; }

    /// <inheritdoc/>
    public Image<TPixel> Decode<TPixel>(BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Cr2Container container = Cr2Container.Read(stream, this.Configuration.MemoryAllocator);
        return this.target switch
        {
            Cr2DecodeTarget.EmbeddedPreview => this.DecodePreview<TPixel>(container, stream, cancellationToken),
            Cr2DecodeTarget.RawMosaic => this.DecodeRawMosaic<TPixel>(container, stream, cancellationToken),
            _ => this.DecodeDeveloped<TPixel>(container, stream, cancellationToken),
        };
    }

    /// <inheritdoc/>
    public IImageInfo Identify(BufferedReadStream stream, CancellationToken cancellationToken)
    {
        Cr2Container container = Cr2Container.Read(stream, this.Configuration.MemoryAllocator);
        if (this.target == Cr2DecodeTarget.EmbeddedPreview)
        {
            using IMemoryOwner<byte> preview = container.ReadPreview(stream, this.Configuration.MemoryAllocator);
            IImageInfo previewInfo = IdentifyJpeg(this.Configuration, preview.Memory, cancellationToken);
            this.Dimensions = new Size(previewInfo.Width, previewInfo.Height);
            return new ImageInfo(previewInfo.PixelType, previewInfo.Width, previewInfo.Height, this.CreateMetadata(container, null, null));
        }

        // Each target's size as Decode returns it. Reading the raw strip to measure the levels is what Identify avoids.
        bool mosaic = this.target == Cr2DecodeTarget.RawMosaic;
        Size size = mosaic ? container.SensorInfo.SensorSize : container.SensorInfo.ActiveArea.Size;
        this.Dimensions = size;

        ImageMetadata metadata = this.CreateMetadata(container, null, null);
        if (!mosaic)
        {
            this.ChooseColorMatrix(container, metadata.GetCr2Metadata());
        }

        return new ImageInfo(new PixelTypeInfo(mosaic ? MosaicBitsPerPixel : DevelopedBitsPerPixel), size.Width, size.Height, metadata);
    }

    /// <summary>
    /// Reads the raw mosaic of a CR2 file.
    /// </summary>
    /// <param name="stream">The stream, whose start is the start of the file.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The raw mosaic. The caller disposes it.</returns>
    /// <exception cref="InvalidImageContentException">The file is not a valid CR2 file.</exception>
    /// <exception cref="InvalidMemoryOperationException">The sensor has more than 2^28 photosites.</exception>
    /// <exception cref="NotSupportedException">The file is an sRAW or mRAW file, which has no raw mosaic.</exception>
    public RawMosaic DecodeMosaic(BufferedReadStream stream, CancellationToken cancellationToken)
        => this.DecodeMosaic(Cr2Container.Read(stream, this.Configuration.MemoryAllocator), stream, cancellationToken);

    private static IImageInfo IdentifyJpeg(Configuration configuration, ReadOnlyMemory<byte> jpeg, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new ReadOnlyMemoryStream(jpeg);
            return new JpegDecoder { IgnoreMetadata = true }.Identify(configuration, stream, cancellationToken);
        }
        catch (Exception ex) when (ex is NotSupportedException or (ImageFormatException and not InvalidImageContentException))
        {
            throw new InvalidImageContentException("CR2 embedded preview is not a JPEG that can be read.", ex);
        }
    }

    private Image<TPixel> DecodePreview<TPixel>(Cr2Container container, BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using IMemoryOwner<byte> jpeg = container.ReadPreview(stream, this.Configuration.MemoryAllocator);
        Image<TPixel> image;
        try
        {
            using var jpegStream = new ReadOnlyMemoryStream(jpeg.Memory);

            // The preview's own metadata is not read: its Exif is replaced by the container's below, and an
            // Exif of any size would be parsed without a budget.
            image = new JpegDecoder { IgnoreMetadata = true }.Decode<TPixel>(this.Configuration, jpegStream, cancellationToken);
        }
        catch (Exception ex) when (ex is NotSupportedException or (ImageFormatException and not InvalidImageContentException))
        {
            throw new InvalidImageContentException("CR2 embedded preview is not a JPEG that can be read.", ex);
        }

        this.Dimensions = new Size(image.Width, image.Height);
        this.AddMetadata(image.Metadata, container, null, null);
        return image;
    }

    private Image<TPixel> DecodeDeveloped<TPixel>(Cr2Container container, BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        if (container.FrameHeader.Kind != Cr2RawKind.Raw)
        {
            return this.DecodeDevelopedSRaw<TPixel>(container, stream, cancellationToken);
        }

        using RawMosaic mosaic = this.DecodeMosaic(container, stream, cancellationToken);

        Cr2Metadata cr2 = this.CreateMetadata(container, mosaic.BlackLevel, mosaic.WhiteLevel).GetCr2Metadata();
        RawDevelopmentParameters parameters = this.ChooseColorMatrix(container, cr2);
        Image<TPixel> image = RawDeveloper.Develop<TPixel>(mosaic, parameters, this.development, this.Configuration, cancellationToken);
        this.Dimensions = mosaic.ActiveArea.Size;

        // The developed image already has its ICC profile, so the file's metadata is added to it.
        this.AddMetadata(image.Metadata, container, mosaic.BlackLevel, mosaic.WhiteLevel);
        image.Metadata.GetCr2Metadata().ColorMatrixSource = cr2.ColorMatrixSource;
        return image;
    }

    private Image<TPixel> DecodeDevelopedSRaw<TPixel>(Cr2Container container, BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        CheckSensorSize(container.SensorInfo.SensorSize);

        Rectangle activeArea = container.SensorInfo.ActiveArea;
        Cr2SRawColor color = container.SRawColor;
        using Cr2YccImage stored = this.DecodeYcc(container, stream, cancellationToken);
        int white = Cr2SRawConverter.DetectWhite(stored, activeArea, color, this.Configuration.MemoryAllocator, cancellationToken);
        var black = new CfaBlackLevel(color.LumaBlack, color.LumaBlack, color.LumaBlack, color.LumaBlack);

        Cr2Metadata cr2 = this.CreateMetadata(container, black, white).GetCr2Metadata();
        RawDevelopmentParameters parameters = this.ChooseColorMatrix(container, cr2);

        using RawRgbPlanes planes = Cr2SRawConverter.ToCameraRgb(
            stored,
            activeArea,
            color,
            color.CameraScale ?? AssumedCameraScale(parameters),
            white,
            this.Configuration.MemoryAllocator,
            cancellationToken);
        Image<TPixel> image = RawDeveloper.Develop<TPixel>(planes, parameters, this.development, this.Configuration, cancellationToken);
        this.Dimensions = activeArea.Size;

        this.AddMetadata(image.Metadata, container, black, white);
        image.Metadata.GetCr2Metadata().ColorMatrixSource = cr2.ColorMatrixSource;
        return image;
    }

    /// <summary>
    /// The scale of a file whose own is unknown: the stored image is taken to be balanced for the white
    /// balance that development applies by default, so that the photo keeps the camera's colours. No
    /// sample supports this. On the 50D samples the file's own scale is within 1% of it, and on the 40D
    /// and 5D Mark III samples it is up to 24% away.
    /// </summary>
    private static Vector3 AssumedCameraScale(RawDevelopmentParameters parameters)
    {
        RawWhiteBalanceMultipliers balance = parameters.AsShotWhiteBalance is { IsValid: true } asShot
            ? asShot
            : RawDeveloper.DaylightMultipliers(parameters);
        return new Vector3(1 / balance.Red, 1 / balance.Green, 1 / balance.Blue);
    }

    private Cr2YccImage DecodeYcc(Cr2Container container, BufferedReadStream stream, CancellationToken cancellationToken)
    {
        Cr2RawKind kind = container.FrameHeader.Kind;
        LosslessPrediction prediction = kind == Cr2RawKind.MRaw ? LosslessPrediction.CodedOrder : LosslessPrediction.ComponentLines;
        using LosslessJpegFrame frame = DecodeRawStrip(this.Configuration, stream, container, prediction, cancellationToken);
        return Cr2YccImage.Read(frame, container.Slices, container.SensorInfo.SensorSize, kind, this.Configuration.MemoryAllocator, cancellationToken);
    }

    // The model comes from the container's Exif, which is read whether or not the caller keeps the profile.
    private RawDevelopmentParameters ChooseColorMatrix(Cr2Container container, Cr2Metadata metadata)
    {
        string model = container.ExifProfile.GetValue(ExifTag.Model)?.Value;
        RawDevelopmentParameters parameters = Cr2ColorMatrices.CreateParameters(metadata, model);
        if (this.development.OutputColorSpace == RawOutputColorSpace.CameraRgb)
        {
            metadata.ColorMatrixSource = Cr2ColorMatrixSource.None;
        }

        return parameters;
    }

    private Image<TPixel> DecodeRawMosaic<TPixel>(Cr2Container container, BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using RawMosaic mosaic = this.DecodeMosaic(container, stream, cancellationToken);

        Buffer2D<ushort> samples = mosaic.Samples;
        var image = new Image<TPixel>(this.Configuration, samples.Width, samples.Height, this.CreateMetadata(container, mosaic.BlackLevel, mosaic.WhiteLevel));
        Buffer2D<TPixel> pixels = image.GetRootFramePixelBuffer();
        PixelOperations<TPixel> operations = PixelOperations<TPixel>.Instance;
        for (int y = 0; y < samples.Height; y++)
        {
            ReadOnlySpan<L16> row = MemoryMarshal.Cast<ushort, L16>(samples.DangerousGetRowSpan(y));
            operations.FromL16(this.Configuration, row, pixels.DangerousGetRowSpan(y));
        }

        return image;
    }

    private ImageMetadata CreateMetadata(Cr2Container container, CfaBlackLevel? blackLevel, int? whiteLevel)
    {
        var metadata = new ImageMetadata();
        this.AddMetadata(metadata, container, blackLevel, whiteLevel);
        return metadata;
    }

    private void AddMetadata(ImageMetadata metadata, Cr2Container container, CfaBlackLevel? blackLevel, int? whiteLevel)
    {
        Cr2Metadata cr2 = metadata.GetCr2Metadata();
        cr2.RawKind = container.FrameHeader.Kind;
        cr2.SensorSize = container.SensorInfo.SensorSize;
        cr2.ActiveArea = container.SensorInfo.ActiveArea;
        cr2.CfaPattern = container.CfaPattern;
        cr2.BlackLevels = blackLevel is { } black ? new Vector4(black.TopLeft, black.TopRight, black.BottomLeft, black.BottomRight) : null;
        cr2.BitsPerSample = container.FrameHeader.Precision;
        cr2.WhiteLevel = whiteLevel;
        cr2.AsShotWhiteBalance = container.AsShotWhiteBalance;
        cr2.WhiteBalanceSource = container.WhiteBalanceSource;

        if (this.ignoreMetadata)
        {
            return;
        }

        metadata.ExifProfile = container.ExifProfile;
        IExifValue<byte[]> xmp = container.ExifProfile.GetValue(ExifTag.XMP);
        if (xmp is not null)
        {
            metadata.XmpProfile = new XmpProfile(xmp.Value);
        }

        foreach (ExifTag tag in PreviewStorageTags)
        {
            metadata.ExifProfile.RemoveValue(tag);
        }
    }

    private RawMosaic DecodeMosaic(Cr2Container container, BufferedReadStream stream, CancellationToken cancellationToken)
    {
        Size sensor = container.SensorInfo.SensorSize;
        this.Dimensions = sensor;

        CheckSensorSize(sensor);

        if (container.FrameHeader.Kind != Cr2RawKind.Raw)
        {
            throw new NotSupportedException(
                "A CR2 sRAW or mRAW file has no raw mosaic: it stores a full-colour image. Set Cr2Decoder.Target to Cr2DecodeTarget.Developed for the photo, or to Cr2DecodeTarget.EmbeddedPreview for the camera's JPEG.");
        }

        using LosslessJpegFrame frame = DecodeRawStrip(this.Configuration, stream, container, LosslessPrediction.ComponentLines, cancellationToken);
        CheckFrame(frame, container.Slices, sensor);

        Buffer2D<ushort> samples = this.Configuration.MemoryAllocator.Allocate2D<ushort>(sensor.Width, sensor.Height);
        try
        {
            Unslice(frame.Samples, container.Slices, samples, cancellationToken);
            DropLeadingSamples(samples, container.LeadingSampleCount);

            Rectangle activeArea = container.SensorInfo.ActiveArea;
            CfaBlackLevel blackLevel = Cr2BlackLevel.Measure(samples, container.SensorInfo);

            // The lossless JPEG's precision is the most the file says about the white level: no sample can
            // be higher. The samples tell where the sensor clips.
            int sampleMaximum = (1 << frame.Precision) - 1;
            int whiteLevel = RawWhiteLevel.Detect(samples, activeArea, blackLevel, sampleMaximum, this.Configuration.MemoryAllocator, cancellationToken);

            return new RawMosaic(samples, activeArea, container.CfaPattern, blackLevel, whiteLevel);
        }
        catch
        {
            samples.Dispose();
            throw;
        }
    }

    private static void CheckSensorSize(Size sensor)
    {
        if ((long)sensor.Width * sensor.Height > Cr2Constants.MaxMosaicPixels)
        {
            throw new InvalidMemoryOperationException(
                $"The CR2 sensor of {sensor.Width}x{sensor.Height} exceeds {Cr2Constants.MaxMosaicPixels} photosites.");
        }
    }

    private static LosslessJpegFrame DecodeRawStrip(
        Configuration configuration,
        BufferedReadStream stream,
        Cr2Container container,
        LosslessPrediction prediction,
        CancellationToken cancellationToken)
    {
        stream.Position = container.RawStripOffset;
        LosslessJpegFrame frame;
        try
        {
            frame = LosslessScanDecoder.DecodeFrame(configuration, stream, cancellationToken, prediction: prediction);
        }
        catch (NotSupportedException ex)
        {
            throw new InvalidImageContentException("CR2 raw strip is not a Huffman-coded lossless JPEG (SOF3).", ex);
        }

        // #392: a short strip is an error. The decoder stops at the end-of-image marker, so a read past the strip means the strip ended first.
        if (frame is null || !frame.IsComplete || stream.Position > container.RawStripOffset + container.RawStripLength)
        {
            frame?.Dispose();
            throw new InvalidImageContentException("CR2 raw strip ends before its lossless JPEG does.");
        }

        return frame;
    }

    private static void CheckFrame(LosslessJpegFrame frame, Cr2Slices slices, Size sensor)
    {
        if (frame.SamplesPerMcu != frame.Components.Length)
        {
            throw new InvalidImageContentException("CR2 raw mosaic has subsampled lossless JPEG components.");
        }

        // The 5D Mark IV samples settle what must agree: their frame is 13760 samples wide and 2272 lines
        // high for a 6880x4544 sensor, with two slices of 3440. So the frame holds as many samples as the
        // sensor has photosites, in any shape, and the slices tile the sensor's width.
        if ((long)frame.Samples.Width * frame.Samples.Height != (long)sensor.Width * sensor.Height)
        {
            throw new InvalidImageContentException(
                $"CR2 lossless JPEG frame of {frame.Width}x{frame.Height} with {frame.Components.Length} components does not hold the photosites of the {sensor.Width}x{sensor.Height} sensor.");
        }

        if (slices.LastWidth == 0 || (slices.LeadingCount > 0 && slices.LeadingWidth == 0) || slices.TotalWidth != sensor.Width)
        {
            throw new InvalidImageContentException(
                $"CR2 slices ({slices.LeadingCount} of {slices.LeadingWidth}, then {slices.LastWidth}) do not tile the sensor width of {sensor.Width}.");
        }
    }

    /// <summary>
    /// Moves the decoded samples to their places on the sensor. The lossless JPEG is one run of samples:
    /// every row of the first slice, then every row of the next slice to its right.
    /// </summary>
    private static void Unslice(Buffer2D<ushort> decoded, Cr2Slices slices, Buffer2D<ushort> sensor, CancellationToken cancellationToken)
    {
        int decodedRow = 0;
        int decodedColumn = 0;
        int left = 0;
        for (int slice = 0; slice < slices.Count; slice++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int width = slices.WidthOf(slice);
            for (int y = 0; y < sensor.Height; y++)
            {
                Span<ushort> destination = sensor.DangerousGetRowSpan(y).Slice(left, width);
                while (!destination.IsEmpty)
                {
                    ReadOnlySpan<ushort> source = decoded.DangerousGetRowSpan(decodedRow).Slice(decodedColumn);
                    int count = Math.Min(source.Length, destination.Length);
                    source.Slice(0, count).CopyTo(destination);
                    destination = destination.Slice(count);

                    decodedColumn += count;
                    if (decodedColumn == decoded.Width)
                    {
                        decodedColumn = 0;
                        decodedRow++;
                    }
                }
            }

            left += width;
        }
    }

    /// <summary>
    /// Moves every sample back by <paramref name="count"/> places in row order, so that the sample after
    /// the leading ones is the sensor's first photosite. The places left at the end are zero.
    /// </summary>
    private static void DropLeadingSamples(Buffer2D<ushort> sensor, int count)
    {
        if (count == 0)
        {
            return;
        }

        for (int y = 0; y < sensor.Height; y++)
        {
            Span<ushort> row = sensor.DangerousGetRowSpan(y);
            row.Slice(count).CopyTo(row);

            Span<ushort> end = row.Slice(row.Length - count);
            if (y + 1 < sensor.Height)
            {
                sensor.DangerousGetRowSpan(y + 1).Slice(0, count).CopyTo(end);
            }
            else
            {
                end.Clear();
            }
        }
    }
}
