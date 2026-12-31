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
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Reads a Canon CR3 file.
/// </summary>
internal sealed class Cr3DecoderCore : IImageDecoderInternals
{
    private const int DevelopedBitsPerPixel = 48;

    private const string DevelopedMessage =
        "Developing a CR3 raw image is not supported yet. Set Cr3Decoder.Target to Cr3DecodeTarget.EmbeddedPreview for the camera's JPEG. An HDR PQ file has no JPEG: its preview is HEVC, which is not supported.";

    private const string DevelopedHevcMessage =
        "Developing a CR3 raw image is not supported yet, and this HDR PQ file's embedded preview is HEVC, which is not supported either. Identify still reads the file and its metadata.";

    private const string HevcMessage =
        "Cr3DecodeTarget.EmbeddedPreview cannot read this CR3 file: it is an HDR PQ file, whose embedded preview is HEVC, and HEVC is not supported. Identify still reads its metadata.";

    // The longest XMP box read. The samples' are 64 KiB, padding included.
    private const int MaxXmpLength = 16 << 20;

    private readonly Cr3DecodeTarget target;

    private readonly bool ignoreMetadata;

    public Cr3DecoderCore(Configuration configuration, Cr3DecodeTarget target, bool ignoreMetadata)
    {
        this.Configuration = configuration ?? Configuration.Default;
        this.target = target;
        this.ignoreMetadata = ignoreMetadata;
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
        bool jpegPreview = container.Picture.Codec == Cr3PictureCodec.Jpeg;
        if (this.target != Cr3DecodeTarget.EmbeddedPreview)
        {
            throw new NotSupportedException(jpegPreview ? DevelopedMessage : DevelopedHevcMessage);
        }

        if (!jpegPreview)
        {
            throw new NotSupportedException(HevcMessage);
        }

        using IMemoryOwner<byte> jpeg = container.ReadPicture(stream, this.Configuration.MemoryAllocator);
        Image<TPixel> image = CanonPreviewJpeg.Decode<TPixel>(this.Configuration, jpeg.Memory, "CR3", cancellationToken);
        this.Dimensions = new Size(image.Width, image.Height);
        image.Metadata.ExifProfile = metadata.ExifProfile;
        image.Metadata.XmpProfile = metadata.XmpProfile;
        image.Metadata.GetCr3Metadata().CopyFrom(metadata.GetCr3Metadata());
        return image;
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
    // green of the blue rows, blue, the order of the white balance levels (WB_RGGBLevels). Averages of the masked
    // columns in LibRaw 0.22.3's unprocessed_raw mosaics support part of that: on the EOS M50 sample red is the
    // lowest there and in the first stored value, and on the EOS R sample (510.8, 510.3, 510.9, 510.1 against
    // 511, 510, 511, 510) the green of the blue rows is in the third. The second and fourth, green of the red
    // rows and blue, are not told apart by any sample; their order is an assumption.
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
