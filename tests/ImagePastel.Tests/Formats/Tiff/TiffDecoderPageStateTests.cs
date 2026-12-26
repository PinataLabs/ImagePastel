// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// The entries of a page do not change how the pages after it are decoded.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderPageStateTests
{
    private const ushort AssociatedAlpha = 1;
    private const ushort UnassociatedAlpha = 2;

    [Theory]
    [InlineData(AssociatedAlpha)]
    [InlineData(UnassociatedAlpha)]
    public void Decode_PageWithoutExtraSamplesAfterAPageWithAlpha_LoadsAsItDoesAlone(ushort firstPageAlpha)
    {
        using var alone = Image.Load<Rgba32>(AddPage(new TiffTestFileBuilder(), null).Build());
        using var pages = Image.Load<Rgba32>(AddPage(AddPage(new TiffTestFileBuilder(), firstPageAlpha), null).Build());

        Assert.Equal(alone[0, 0], pages.Frames[1][0, 0]);
    }

    private static TiffTestFileBuilder AddPage(TiffTestFileBuilder builder, ushort? alpha)
    {
        byte[] pixels = Enumerable.Repeat(new byte[] { 100, 50, 20, 128 }, 4).SelectMany(p => p).ToArray();
        builder.AddPage(pixels)
            .AddLong(ExifTagValue.ImageWidth, 2)
            .AddLong(ExifTagValue.ImageLength, 2)
            .AddShort(ExifTagValue.BitsPerSample, 8, 8, 8, 8)
            .AddShort(ExifTagValue.Compression, (ushort)TiffCompression.None)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)TiffPhotometricInterpretation.Rgb)
            .AddShort(ExifTagValue.SamplesPerPixel, 4)
            .AddLong(ExifTagValue.RowsPerStrip, 2);
        return alpha is ushort value ? builder.AddShort(ExifTagValue.ExtraSamples, value) : builder;
    }
}
