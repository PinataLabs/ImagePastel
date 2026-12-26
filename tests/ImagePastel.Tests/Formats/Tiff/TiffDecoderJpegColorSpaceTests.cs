// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// The PhotometricInterpretation gives the color space of JPEG strips, not the markers or the component ids of the
/// strips. ImageMagick 7.1.2 and Pillow 13.0 decode every combination here to the same colors.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderJpegColorSpaceTests
{
    private const int Size = 16;

    private static readonly byte[] Jfif = { 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0 };

    public static TheoryData<string, string, bool> Markers
    {
        get
        {
            var data = new TheoryData<string, string, bool>();
            foreach (string markers in new[] { string.Empty, "J", "0", "1", "2", "J0", "J1" })
            {
                foreach (string ids in new[] { "123", "012", "RGB" })
                {
                    // The JPEG decoder refuses an Adobe marker with transform 2 and other ids than 1, 2 and 3.
                    if (markers != "2" || ids == "123")
                    {
                        data.Add(markers, ids, false);
                        data.Add(markers, ids, true);
                    }
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Markers))]
    public void Decode_RgbStrips_IgnoresTheMarkers(string markers, string ids, bool jpegTables)
        => AssertColor(new Rgb24(200, 100, 50), Build(TiffPhotometricInterpretation.Rgb, Strip(markers, ids, JpegColorType.Rgb), jpegTables));

    [Theory]
    [MemberData(nameof(Markers))]
    public void Decode_YCbCrStrips_IgnoresTheMarkers(string markers, string ids, bool jpegTables)
    {
        AssertColor(new Rgb24(200, 100, 50), Build(TiffPhotometricInterpretation.YCbCr, Strip(markers, ids, JpegColorType.YCbCrRatio444), jpegTables));
        AssertColor(new Rgb24(200, 100, 50), Build(TiffPhotometricInterpretation.YCbCr, Strip(markers, ids, JpegColorType.YCbCrRatio420), jpegTables));
    }

    // Subsampled components are not RGB. ImageMagick and Pillow refuse such a file.
    [Theory]
    [InlineData("")]
    [InlineData("J")]
    [InlineData("1")]
    public void Decode_RgbImageWithSubsampledStrips_UsesTheMarkers(string markers)
        => AssertColor(new Rgb24(200, 100, 50), Build(TiffPhotometricInterpretation.Rgb, Strip(markers, "123", JpegColorType.YCbCrRatio420), jpegTables: false));

    // TIFF 6.0 requires the entry. ImageMagick and Pillow refuse a file without it.
    [Theory]
    [InlineData("J", "123", JpegColorType.YCbCrRatio444)]
    [InlineData("J", "123", JpegColorType.YCbCrRatio420)]
    [InlineData("1", "123", JpegColorType.YCbCrRatio444)]
    [InlineData("0", "123", JpegColorType.Rgb)]
    [InlineData("", "RGB", JpegColorType.Rgb)]
    public void Decode_NoPhotometricInterpretation_UsesTheMarkers(string markers, string ids, JpegColorType colorType)
        => AssertColor(new Rgb24(200, 100, 50), Build(null, Strip(markers, ids, colorType), jpegTables: false));

    private static void AssertColor(Rgb24 expected, byte[] tiff)
    {
        using Image<Rgb24> image = Image.Load<Rgb24>(tiff);
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                Rgb24 actual = image[x, y];
                Assert.InRange(actual.R - expected.R, -3, 3);
                Assert.InRange(actual.G - expected.G, -3, 3);
                Assert.InRange(actual.B - expected.B, -3, 3);
            }
        }
    }

    /// <summary>
    /// Makes a strip with the given markers, J for JFIF and a digit for Adobe with that transform, and component ids.
    /// </summary>
    private static byte[] Strip(string markers, string ids, JpegColorType colorType)
    {
        using var image = new Image<Rgb24>(Size, Size, new Rgb24(200, 100, 50));
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream, new JpegEncoder { ColorType = colorType, Quality = 100 });
        byte[] jpeg = stream.ToArray();

        var strip = new List<byte> { 0xFF, 0xD8 };
        foreach (char marker in markers)
        {
            strip.AddRange(marker == 'J' ? Jfif : new byte[] { 0xFF, 0xEE, 0, 14, (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', 0, 100, 0, 0, 0, 0, (byte)(marker - '0') });
        }

        int offset = 2;
        while (offset < jpeg.Length)
        {
            byte marker = jpeg[offset + 1];
            int length = 2 + (jpeg[offset + 2] << 8) + jpeg[offset + 3];
            byte[] segment = jpeg.Skip(offset).Take(marker == 0xDA ? jpeg.Length : length).ToArray();
            for (int i = 0; i < 3; i++)
            {
                if (marker == 0xC0)
                {
                    segment[10 + (3 * i)] = ids[i] < 'A' ? (byte)(ids[i] - '0') : (byte)ids[i];
                }
                else if (marker == 0xDA)
                {
                    segment[5 + (2 * i)] = ids[i] < 'A' ? (byte)(ids[i] - '0') : (byte)ids[i];
                }
            }

            if (marker is not (0xE0 or 0xEE))
            {
                strip.AddRange(segment);
            }

            offset += segment.Length;
        }

        return strip.ToArray();
    }

    private static byte[] Build(TiffPhotometricInterpretation? photometric, byte[] strip, bool jpegTables)
    {
        TiffTestFileBuilder builder = new TiffTestFileBuilder()
            .AddPage(jpegTables ? JpegSegments.RemoveTables(strip) : strip)
            .AddLong(ExifTagValue.ImageWidth, Size)
            .AddLong(ExifTagValue.ImageLength, Size)
            .AddShort(ExifTagValue.BitsPerSample, 8, 8, 8)
            .AddShort(ExifTagValue.Compression, (ushort)TiffCompression.Jpeg)
            .AddShort(ExifTagValue.SamplesPerPixel, 3)
            .AddLong(ExifTagValue.RowsPerStrip, Size);
        if (photometric is not null)
        {
            builder.AddShort(ExifTagValue.PhotometricInterpretation, (ushort)photometric);
        }

        if (jpegTables)
        {
            byte[] tables = JpegSegments.GetTables(strip);
            builder.AddEntry(ExifTagValue.JPEGTables, ExifDataType.Undefined, (uint)tables.Length, tables);
        }

        return builder.Build();
    }
}
