// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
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
/// TIFF files with 12-bit JPEG strips, or with strips whose precision is not the BitsPerSample of the image.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderTwelveBitJpegTests
{
    private const TiffPhotometricInterpretation BlackIsZero = TiffPhotometricInterpretation.BlackIsZero;

    private const TiffPhotometricInterpretation WhiteIsZero = TiffPhotometricInterpretation.WhiteIsZero;

    private const TiffPhotometricInterpretation Rgb = TiffPhotometricInterpretation.Rgb;

    private const TiffPhotometricInterpretation YCbCr = TiffPhotometricInterpretation.YCbCr;

    public static TheoryData<TiffPhotometricInterpretation, int, int, int, bool> TwelveBitImages
    {
        get
        {
            var data = new TheoryData<TiffPhotometricInterpretation, int, int, int, bool>();
            foreach (TiffPhotometricInterpretation photometric in new[] { BlackIsZero, WhiteIsZero, Rgb })
            {
                foreach ((int width, int height, int rowsPerStrip) in new[] { (40, 24, 24), (33, 21, 8), (1, 9, 4), (17, 16, 16) })
                {
                    data.Add(photometric, width, height, rowsPerStrip, false);
                    data.Add(photometric, width, height, rowsPerStrip, true);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(TwelveBitImages))]
    public void Decode_12BitStrips_KeepsThePrecisionThatThePixelFormatHolds(TiffPhotometricInterpretation photometric, int width, int height, int rowsPerStrip, bool jpegTables)
    {
        byte[][] strips = EncodeStrips(photometric == Rgb ? 3 : 1, width, height, rowsPerStrip);
        byte[] tiff = Build(photometric, 12, width, height, rowsPerStrip, jpegTables, strips);

        using Image<Rgb48> wide = Image.Load<Rgb48>(tiff);
        using Image<L16> gray = Image.Load<L16>(tiff);
        using Image<Rgb24> narrow = Image.Load<Rgb24>(tiff);

        Assert.Equal(new Size(width, height), wide.Size());
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double[] expected = Enumerable.Range(0, 3)
                    .Select(c => Sample(photometric == Rgb ? c : 0, x / 8, y / rowsPerStrip, (y % rowsPerStrip) / 8) / 4095D)
                    .Select(v => photometric == WhiteIsZero ? 1 - v : v)
                    .ToArray();

                // The color decoder works in single precision, so an exact half can round either way.
                Rgb48 pixel = wide[x, y];
                Assert.InRange(pixel.R - (expected[0] * 65535), -0.51, 0.51);
                Assert.InRange(pixel.G - (expected[1] * 65535), -0.51, 0.51);
                Assert.InRange(pixel.B - (expected[2] * 65535), -0.51, 0.51);

                Rgb24 pixel24 = narrow[x, y];
                Assert.InRange(pixel24.R - (expected[0] * 255), -0.51, 0.51);
                Assert.InRange(pixel24.G - (expected[1] * 255), -0.51, 0.51);
                Assert.InRange(pixel24.B - (expected[2] * 255), -0.51, 0.51);

                if (photometric != Rgb)
                {
                    Assert.Equal(pixel.R, gray[x, y].PackedValue);
                }
            }
        }
    }

    // The samples of this file differ inside each block. Its subsampled chroma shows that it is not RGB.
    [Fact]
    public void Decode_12BitPhoto_MatchesTheJpegDecoder()
    {
        byte[] jpeg = TestFile.Create(TestImages.Jpeg.Baseline.Testorig12bit).Bytes;
        using Image<Rgb48> expected = Image.Load<Rgb48>(jpeg);

        using Image<Rgb48> actual = Image.Load<Rgb48>(Build(Rgb, 12, expected.Width, expected.Height, expected.Height, false, jpeg));

        // The two decoders scale to 16 bits in single precision and can differ by one there, but not in the 12-bit samples.
        Assert.Equal(Pixels(expected).Select(TwelveBitSamples), Pixels(actual).Select(TwelveBitSamples));
        Assert.True(Pixels(actual).Select(p => p.G).Distinct().Count() > 256);

        static (double R, double G, double B) TwelveBitSamples(Rgb48 p) => (Math.Round(p.R * 4095D / 65535), Math.Round(p.G * 4095D / 65535), Math.Round(p.B * 4095D / 65535));
    }

    [Theory]
    [InlineData(BlackIsZero, false)]
    [InlineData(BlackIsZero, true)]
    [InlineData(Rgb, false)]
    [InlineData(Rgb, true)]
    [InlineData(YCbCr, false)]
    public void Decode_12BitStripsInAnImageOf8Bits_KeepsEightBits(TiffPhotometricInterpretation photometric, bool jpegTables)
    {
        byte[] jpeg = EncodeStrips(photometric == BlackIsZero ? 1 : 3, 40, 24, 24)[0];

        using Image<Rgb24> expected = Image.Load<Rgb24>(Build(photometric == YCbCr ? Rgb : photometric, 12, 40, 24, 24, jpegTables, jpeg));
        using Image<Rgb24> actual = Image.Load<Rgb24>(Build(photometric, 8, 40, 24, 24, jpegTables, jpeg));

        // As YCbCr the file holds other colors, which are those of the bare JPEG file without a marker.
        using Image<Rgb24> bare = Image.Load<Rgb24>(jpeg);
        Assert.Equal(Pixels(photometric == YCbCr ? bare : expected), Pixels(actual));
    }

    [Theory]
    [InlineData(BlackIsZero, 10, 12)]
    [InlineData(BlackIsZero, 16, 12)]
    [InlineData(BlackIsZero, 12, 8)]
    [InlineData(BlackIsZero, 16, 8)]
    [InlineData(BlackIsZero, 4, 8)]
    [InlineData(WhiteIsZero, 16, 12)]
    [InlineData(Rgb, 10, 12)]
    [InlineData(Rgb, 16, 12)]
    [InlineData(Rgb, 12, 8)]
    [InlineData(Rgb, 16, 8)]
    [InlineData(YCbCr, 12, 12)]
    public void Decode_StripsOfAnotherPrecision_ThrowsNotSupportedException(TiffPhotometricInterpretation photometric, int bitsPerSample, int precision)
    {
        int components = photometric is BlackIsZero or WhiteIsZero ? 1 : 3;
        byte[] jpeg = precision == 12 ? EncodeStrips(components, 40, 24, 24)[0] : EncodeEightBit(components, 40, 24);

        foreach (bool jpegTables in new[] { false, true })
        {
            byte[] tiff = Build(photometric, (ushort)bitsPerSample, 40, 24, 24, jpegTables, jpeg);
            Assert.Throws<NotSupportedException>(() => Image.Load<Rgb48>(tiff));
            Assert.Equal(new Size(40, 24), Image.Identify(tiff).Size());
        }
    }

    [Theory]
    [InlineData(BlackIsZero)]
    [InlineData(Rgb)]
    public void Decode_Damaged12BitStrips_ThrowsOnlyContentExceptions(TiffPhotometricInterpretation photometric)
    {
        byte[] jpeg = EncodeStrips(photometric == Rgb ? 3 : 1, 33, 21, 21)[0];
        for (int i = 0; i < jpeg.Length; i++)
        {
            byte[] changed = jpeg.ToArray();
            changed[i] ^= 0x55;
            foreach (byte[] strip in new[] { jpeg.Take(i).ToArray(), changed })
            {
                Exception exception = Record.Exception(() => Image.Load<Rgb48>(Build(photometric, 12, 33, 21, 21, false, strip)).Dispose());
                Assert.True(exception is null or InvalidImageContentException or NotSupportedException, $"{i}: {exception}");
            }
        }
    }

    // The frame has fewer rows than the strip, or more.
    [Theory]
    [InlineData(BlackIsZero)]
    [InlineData(Rgb)]
    public void Decode_12BitFrameOfAnotherHeight_KeepsTheRowsOfTheStrip(TiffPhotometricInterpretation photometric)
    {
        int components = photometric == Rgb ? 3 : 1;
        byte[] first = EncodeStrips(components, 33, 16, 16)[0];
        byte[] shorter = EncodeStrips(components, 33, 8, 8)[0];
        byte[] taller = EncodeStrips(components, 33, 32, 32)[0];

        using Image<Rgb48> image = Image.Load<Rgb48>(Build(photometric, 12, 33, 40, 16, false, first, shorter, taller));

        Assert.Equal(image[20, 4], image[20, 20]);
        Assert.Equal(image[20, 4], image[20, 36]);
        Assert.NotEqual(new Rgb48(0, 0, 0), image[20, 12]);
        Assert.Equal(new Rgb48(0, 0, 0), image[20, 28]);
    }

    private static int Sample(int component, int column, int strip, int row) => ((component * 1201) + (column * 733) + (strip * 389) + (row * 97) + 61) % 4096;

    private static byte[][] EncodeStrips(int components, int width, int height, int rowsPerStrip)
        => Enumerable.Range(0, (height + rowsPerStrip - 1) / rowsPerStrip)
            .Select(strip => TwelveBitJpeg.Encode(components, width, Math.Min(rowsPerStrip, height - (strip * rowsPerStrip)), (c, column, row) => Sample(c, column, strip, row)))
            .ToArray();

    private static byte[] EncodeEightBit(int components, int width, int height)
    {
        using var image = new Image<Rgb24>(width, height, new Rgb24(200, 100, 50));
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream, new JpegEncoder { ColorType = components == 1 ? JpegColorType.Luminance : JpegColorType.Rgb });
        return stream.ToArray();
    }

    private static TPixel[] Pixels<TPixel>(Image<TPixel> image)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var pixels = new TPixel[image.Width * image.Height];
        image.CopyPixelDataTo(pixels);
        return pixels;
    }

    private static byte[] Build(TiffPhotometricInterpretation photometric, ushort bitsPerSample, int width, int height, int rowsPerStrip, bool jpegTables, params byte[][] strips)
    {
        int samples = photometric is BlackIsZero or WhiteIsZero ? 1 : 3;
        TiffTestFileBuilder builder = new TiffTestFileBuilder()
            .AddPage(jpegTables ? strips.Select(JpegSegments.RemoveTables).ToArray() : strips)
            .AddLong(ExifTagValue.ImageWidth, (uint)width)
            .AddLong(ExifTagValue.ImageLength, (uint)height)
            .AddShort(ExifTagValue.BitsPerSample, Enumerable.Repeat(bitsPerSample, samples).ToArray())
            .AddShort(ExifTagValue.Compression, (ushort)TiffCompression.Jpeg)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)photometric)
            .AddShort(ExifTagValue.SamplesPerPixel, (ushort)samples)
            .AddLong(ExifTagValue.RowsPerStrip, (uint)rowsPerStrip);
        if (jpegTables)
        {
            byte[] tables = JpegSegments.GetTables(strips[0]);
            builder.AddEntry(ExifTagValue.JPEGTables, ExifDataType.Undefined, (uint)tables.Length, tables);
        }

        return builder.Build();
    }
}
