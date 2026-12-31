// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.IO;
using System.Numerics;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Canon;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Reads a Canon CR3 file.
/// </summary>
internal sealed class Cr3DecoderCore : IImageDecoderInternals
{
    private const int DevelopedBitsPerPixel = 48;

    private const string CRawMessage =
        "This CR3 file is a C-RAW file. Developing its lossy raw image is not supported, only lossless RAW is. Set Cr3Decoder.Target to Cr3DecodeTarget.EmbeddedPreview for the camera's JPEG.";

    private const string CRawHevcMessage =
        "This CR3 file is a C-RAW file. Developing its lossy raw image is not supported, only lossless RAW is. It is also an HDR PQ file, whose embedded preview is HEVC, which is not supported either. Identify still reads the file and its metadata.";

    private const string HevcMessage =
        "Cr3DecodeTarget.EmbeddedPreview cannot read this CR3 file: it is an HDR PQ file, whose embedded preview is HEVC, and HEVC is not supported. Identify still reads its metadata.";

    // The longest XMP box read. The samples' are 64 KiB, padding included.
    private const int MaxXmpLength = 16 << 20;

    private readonly Cr3DecodeTarget target;

    private readonly bool ignoreMetadata;

    private readonly RawDevelopmentOptions development;

    public Cr3DecoderCore(Configuration configuration, Cr3DecodeTarget target, bool ignoreMetadata, RawDevelopmentOptions development = null)
    {
        this.Configuration = configuration ?? Configuration.Default;
        this.target = target;
        this.ignoreMetadata = ignoreMetadata;
        this.development = development ?? new RawDevelopmentOptions();
    }

    /// <inheritdoc/>
    public Configuration Configuration { get; }

    /// <inheritdoc/>
    public Size Dimensions { get; private set; }

    /// <inheritdoc/>
    public Image<TPixel> Decode<TPixel>(BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        (Cr3Container container, ImageMetadata metadata) = this.ReadFile(stream, cancellationToken);
        return this.target == Cr3DecodeTarget.EmbeddedPreview
            ? this.DecodePreview<TPixel>(container, metadata, stream, cancellationToken)
            : this.DecodeDeveloped<TPixel>(container, metadata, stream, cancellationToken);
    }

    private Image<TPixel> DecodePreview<TPixel>(Cr3Container container, ImageMetadata metadata, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        if (container.Picture.Codec != Cr3PictureCodec.Jpeg)
        {
            throw new NotSupportedException(HevcMessage);
        }

        using IMemoryOwner<byte> jpeg = container.ReadPicture(stream, this.Configuration.MemoryAllocator);
        Image<TPixel> image = CanonPreviewJpeg.Decode<TPixel>(this.Configuration, jpeg.Memory, "CR3", cancellationToken);
        this.Dimensions = new Size(image.Width, image.Height);
        CopyMetadata(metadata, image.Metadata);
        return image;
    }

    private Image<TPixel> DecodeDeveloped<TPixel>(Cr3Container container, ImageMetadata metadata, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        if (container.RawImage.Kind == Cr3RawKind.CRaw)
        {
            throw new NotSupportedException(container.Picture.Codec == Cr3PictureCodec.Jpeg ? CRawMessage : CRawHevcMessage);
        }

        Cr3Metadata cr3 = metadata.GetCr3Metadata();
        RawDevelopmentParameters parameters = this.ChooseColorMatrix(container, metadata, stream);
        using RawMosaic mosaic = this.DecodeMosaic(container, cr3, stream, cancellationToken);
        cr3.BlackLevels = mosaic.BlackLevel.ToVector4();
        cr3.WhiteLevel = mosaic.WhiteLevel;

        Image<TPixel> image = RawDeveloper.Develop<TPixel>(mosaic, parameters, this.development, this.Configuration, cancellationToken);
        this.Dimensions = mosaic.ActiveArea.Size;
        CopyMetadata(metadata, image.Metadata);
        return image;
    }

    // A developed image already has its ICC profile, and a preview what its JPEG says, so the file's metadata is added.
    private static void CopyMetadata(ImageMetadata source, ImageMetadata destination)
    {
        destination.ExifProfile = source.ExifProfile;
        destination.XmpProfile = source.XmpProfile;
        destination.GetCr3Metadata().CopyFrom(source.GetCr3Metadata());
    }

    private RawDevelopmentParameters ChooseColorMatrix(Cr3Container container, ImageMetadata metadata, Stream stream)
    {
        Cr3Metadata cr3 = metadata.GetCr3Metadata();
        string model = this.ignoreMetadata ? Cr3Exif.ReadModel(stream, container) : metadata.ExifProfile?.GetValue(ExifTag.Model)?.Value;
        Vector3? asShot = cr3.WhiteBalanceSource == Cr3WhiteBalanceSource.AsShot ? cr3.AsShotWhiteBalance : null;
        RawDevelopmentParameters parameters = CanonColorMatrices.Cr3.CreateParameters(model, asShot, out CanonColorMatrixSource source);
        cr3.ColorMatrixSource = source switch
        {
            _ when this.development.OutputColorSpace == RawOutputColorSpace.CameraRgb => Cr3ColorMatrixSource.None,
            CanonColorMatrixSource.Model => Cr3ColorMatrixSource.Model,
            CanonColorMatrixSource.SensorSibling => Cr3ColorMatrixSource.SensorSibling,
            _ => Cr3ColorMatrixSource.CanonAverage,
        };
        return parameters;
    }

    /// <inheritdoc/>
    public IImageInfo Identify(BufferedReadStream stream, CancellationToken cancellationToken)
    {
        (Cr3Container container, ImageMetadata metadata) = this.ReadFile(stream, cancellationToken);
        PixelTypeInfo pixelType;

        if (this.target == Cr3DecodeTarget.EmbeddedPreview && container.Picture.Codec == Cr3PictureCodec.Jpeg)
        {
            using IMemoryOwner<byte> jpeg = container.ReadPicture(stream, this.Configuration.MemoryAllocator);
            IImageInfo preview = CanonPreviewJpeg.Identify(this.Configuration, jpeg.Memory, "CR3", cancellationToken);
            this.Dimensions = new Size(preview.Width, preview.Height);
            pixelType = preview.PixelType;
        }
        else
        {
            this.Dimensions = container.SensorInfo.ActiveArea.Size;
            pixelType = new PixelTypeInfo(DevelopedBitsPerPixel);
        }

        if (this.target != Cr3DecodeTarget.EmbeddedPreview)
        {
            this.ChooseColorMatrix(container, metadata, stream);
        }

        return new ImageInfo(pixelType, this.Dimensions.Width, this.Dimensions.Height, metadata);
    }

    /// <summary>
    /// Reads the raw mosaic of a CR3 file. A Dual Pixel file gives its first raw image, the normal picture.
    /// </summary>
    /// <param name="stream">The stream, whose start is the start of the file.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The raw mosaic. The caller disposes it.</returns>
    /// <exception cref="InvalidImageContentException">The file is not a valid CR3 file.</exception>
    /// <exception cref="InvalidMemoryOperationException">The sensor has more than 2^28 photosites.</exception>
    /// <exception cref="NotSupportedException">The raw image is not in the lossless form that is known.</exception>
    public RawMosaic DecodeMosaic(BufferedReadStream stream, CancellationToken cancellationToken)
    {
        (Cr3Container container, ImageMetadata metadata) = this.ReadFile(stream, cancellationToken);
        return this.DecodeMosaic(container, metadata.GetCr3Metadata(), stream, cancellationToken);
    }

    private RawMosaic DecodeMosaic(Cr3Container container, Cr3Metadata metadata, Stream stream, CancellationToken cancellationToken)
    {
        Buffer2D<ushort> samples = CrxDecoder.Decode(this.Configuration, stream, container.RawImage, cancellationToken);
        try
        {
            CfaBlackLevel blackLevel = metadata.BlackLevels is { } black
                ? new CfaBlackLevel(black.X, black.Y, black.Z, black.W)
                : CanonBlackLevel.Measure(samples, container.SensorInfo);
            int sampleMaximum = (1 << metadata.BitsPerSample) - 1;
            int whiteLevel = RawWhiteLevel.Detect(samples, metadata.ActiveArea, blackLevel, sampleMaximum, this.Configuration.MemoryAllocator, cancellationToken);
            return new RawMosaic(samples, metadata.ActiveArea, metadata.CfaPattern, blackLevel, whiteLevel);
        }
        catch
        {
            samples.Dispose();
            throw;
        }
    }

    // Identify and every target start here, before any refusal. So a file that Identify calls invalid is
    // invalid to Decode too, and only a valid file is called unsupported.
    private (Cr3Container Container, ImageMetadata Metadata) ReadFile(Stream stream, CancellationToken cancellationToken)
    {
        Cr3Container container = Cr3Container.Read(stream, cancellationToken);
        var metadata = new ImageMetadata();
        FillCr3Metadata(metadata.GetCr3Metadata(), container, stream, cancellationToken);
        if (!this.ignoreMetadata)
        {
            metadata.ExifProfile = Cr3Exif.Read(stream, container);
            if (container.Xmp is { } xmp)
            {
                metadata.XmpProfile = new XmpProfile(xmp.ReadBytes(stream, MaxXmpLength));
            }
        }

        return (container, metadata);
    }

    private static void FillCr3Metadata(Cr3Metadata cr3, Cr3Container container, Stream stream, CancellationToken cancellationToken)
    {
        Rectangle activeArea = container.SensorInfo.ActiveArea;
        cr3.RawKind = container.RawImage.Kind;
        cr3.SensorSize = container.SensorInfo.SensorSize;
        cr3.ActiveArea = activeArea;
        cr3.CfaPattern = container.RawImage.CfaPattern.Shift(activeArea.Y, activeArea.X);
        cr3.BitsPerSample = container.RawImage.BitsPerSample;

        if (container.TimedMetadata is not { } timed
            || Cr3TimedMetadata.ReadColorMakerNote(stream, timed, cancellationToken) is not { } makerNote)
        {
            return;
        }

        CanonColorData color = CanonColorData.Read(makerNote);
        if (color.AsShotWhiteBalance is { } whiteBalance)
        {
            cr3.AsShotWhiteBalance = whiteBalance;
            cr3.WhiteBalanceSource = Cr3WhiteBalanceSource.AsShot;
        }

        if (color.BlackLevels is { } black)
        {
            cr3.BlackLevels = PlaceByColor(black, cr3.CfaPattern);
        }
    }

    // ExifTool's tag names give four black levels and no order. They are read as red, green of the red rows,
    // green of the blue rows, blue, the order of the white balance levels (WB_RGGBLevels). The masked columns of the
    // samples settle the first and the third. No file tells the second and the fourth apart, so their order is an
    // assumption (docs/cr3/development.md).
    private static Vector4 PlaceByColor(Vector4 levels, CfaPattern pattern)
    {
        Span<float> placed = stackalloc float[CfaPosition.Count];
        for (int row = 0; row < 2; row++)
        {
            for (int column = 0; column < 2; column++)
            {
                placed[CfaPosition.IndexOf(row, column)] = pattern.ColorAt(row, column) switch
                {
                    CfaColor.Red => levels.X,
                    CfaColor.Blue => levels.W,
                    _ => pattern.ColorAt(row, column ^ 1) == CfaColor.Red ? levels.Y : levels.Z,
                };
            }
        }

        return new Vector4(placed[0], placed[1], placed[2], placed[3]);
    }
}
