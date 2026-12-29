// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Numerics;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Canon;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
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

    // The longest XMP box read. The samples' are 64 KiB, padding included.
    private const int MaxXmpLength = 16 << 20;

    private readonly bool ignoreMetadata;

    public Cr3DecoderCore(Configuration configuration, bool ignoreMetadata)
    {
        this.Configuration = configuration ?? Configuration.Default;
        this.ignoreMetadata = ignoreMetadata;
    }

    /// <inheritdoc/>
    public Configuration Configuration { get; }

    /// <inheritdoc/>
    public Size Dimensions { get; private set; }

    /// <inheritdoc/>
    public Image<TPixel> Decode<TPixel>(BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public IImageInfo Identify(BufferedReadStream stream, CancellationToken cancellationToken)
    {
        Cr3Container container = Cr3Container.Read(stream, cancellationToken);
        this.Dimensions = container.SensorInfo.ActiveArea.Size;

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

        return new ImageInfo(new PixelTypeInfo(DevelopedBitsPerPixel), this.Dimensions.Width, this.Dimensions.Height, metadata);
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
