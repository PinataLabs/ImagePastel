// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Decodes TIFF files whose strips are lossless JPEG streams, with and without a JPEGTables entry. The strips are the
/// files of tests/Images/Input/Jpg/lossless, which hold the samples of the PGM or PPM file they were made from.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderLosslessJpegTests
{
    private static readonly byte[] EmptyTables = { 0xFF, 0xD8, 0xFF, 0xD9 };

    public enum TablesIn
    {
        Strip,
        JpegTables,
        Both,
        StripWithoutEntry,
    }

    [Theory]
    [InlineData("gray8-psv1", TablesIn.Strip)]
    [InlineData("gray8-psv1", TablesIn.JpegTables)]
    [InlineData("gray8-psv1", TablesIn.Both)]
    [InlineData("gray8-psv1", TablesIn.StripWithoutEntry)]
    [InlineData("gray8-psv4-restart1", TablesIn.JpegTables)]
    [InlineData("rgb8-psv1", TablesIn.Strip)]
    [InlineData("rgb8-psv1", TablesIn.JpegTables)]
    [InlineData("rgb8-psv1", TablesIn.Both)]
    [InlineData("rgb8-psv1", TablesIn.StripWithoutEntry)]
    [InlineData("rgb8-psv5-restart2", TablesIn.JpegTables)]
    [InlineData("rgb8-noninterleaved", TablesIn.Strip)]
    public void Decode_LosslessStrips_MatchesSource(string name, TablesIn tablesIn)
    {
        byte[] jpeg = ReadJpeg(name);
        byte[] tables = tablesIn switch
        {
            TablesIn.Strip => EmptyTables,
            TablesIn.StripWithoutEntry => null,
            _ => JpegSegments.GetTables(jpeg),
        };
        byte[] strip = tablesIn == TablesIn.JpegTables ? JpegSegments.RemoveTables(jpeg) : jpeg;
        (int width, int height, byte[] samples) = ReadSource(name);
        int channels = samples.Length / (width * height);

        // The second strip is cut by the image height, so its last rows are ignored.
        int imageHeight = (2 * height) - 3;
        byte[] tiff = Build(width, imageHeight, height, 8, channels, tables, strip, strip);

        using Image<Rgb24> image = Image.Load<Rgb24>(tiff);

        Assert.Equal(new Size(width, imageHeight), image.Size());
        for (int y = 0; y < imageHeight; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (((y % height) * width) + x) * channels;
                Assert.Equal(new Rgb24(samples[i], samples[i + (channels / 2)], samples[i + channels - 1]), image[x, y]);
            }
        }

        IImageInfo info = Image.Identify(tiff);
        Assert.Equal(new Size(width, imageHeight), info.Size());
        Assert.Equal(8 * channels, info.PixelType.BitsPerPixel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_LosslessYCbCr_ConvertsOnce(bool jpegTables)
    {
        byte[] jpeg = ReadJpeg("rgb8-psv1");
        (int width, int height, byte[] samples) = ReadSource("rgb8-psv1");

        using Image<Rgb24> expected = Image.Load<Rgb24>(
            Build(width, 2 * height, height, 8, 3, null, TiffPhotometricInterpretation.YCbCr, TiffCompression.None, samples, samples));
        using Image<Rgb24> actual = Image.Load<Rgb24>(
            Build(width, 2 * height, height, 8, 3, jpegTables ? EmptyTables : null, TiffPhotometricInterpretation.YCbCr, TiffCompression.Jpeg, jpeg, jpeg));

        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Fact]
    public void Decode_LosslessRgbWithJfifMarker_KeepsTheColorsOfTheTiffEntry()
    {
        byte[] jpeg = ReadJpeg("rgb8-psv1");
        byte[] jfif = { 0xFF, 0xE0, 0, 16, 0x4A, 0x46, 0x49, 0x46, 0, 1, 1, 0, 0, 1, 0, 1, 0, 0 };

        // The file starts with an Adobe marker of 16 bytes, which says RGB and would win over the JFIF marker.
        Assert.Equal(0xEE, jpeg[3]);
        byte[] strip = jpeg.Take(2).Concat(jfif).Concat(jpeg.Skip(2 + 16)).ToArray();
        (int width, int height, byte[] samples) = ReadSource("rgb8-psv1");

        using Image<Rgb24> image = Image.Load<Rgb24>(Build(width, height, height, 8, 3, null, strip));

        byte[] actual = new byte[samples.Length];
        image.CopyPixelDataTo(actual);
        Assert.Equal(samples, actual);
    }

    [Fact]
    public void Decode_YCbCrJpegWithoutStrips_ThrowsOnlyInvalidImageContentException()
    {
        Exception exception = Record.Exception(
            () => Image.Load<Rgb24>(Build(8, 8, 8, 8, 3, null, TiffPhotometricInterpretation.YCbCr, TiffCompression.Jpeg)).Dispose());

        Assert.True(exception is null or InvalidImageContentException, exception?.ToString());
    }

    // The first strip decides whether the JPEG decoder or the TIFF decoder converts the colors.
    [Fact]
    public void Decode_YCbCrWithLosslessStripAfterDctStrip_ThrowsNotSupportedException()
    {
        byte[] lossless = ReadJpeg("rgb8-psv1");
        (int width, int height) = JpegSegments.GetSize(lossless);
        byte[] tiff = Build(width, 2 * height, height, 8, 3, null, TiffPhotometricInterpretation.YCbCr, TiffCompression.Jpeg, EncodeColor(width, height), lossless);

        Assert.Throws<NotSupportedException>(() => Image.Load<Rgb24>(tiff));
    }

    [Fact]
    public void Decode_YCbCrWithDctStripAfterLosslessStrip_ConvertsBothOnce()
    {
        byte[] lossless = ReadJpeg("rgb8-psv1");
        (int width, int height) = JpegSegments.GetSize(lossless);
        byte[] tiff = Build(width, 2 * height, height, 8, 3, null, TiffPhotometricInterpretation.YCbCr, TiffCompression.Jpeg, lossless, EncodeColor(width, height));

        using Image<Rgb24> image = Image.Load<Rgb24>(tiff);

        Rgb24 pixel = image[width / 2, height + (height / 2)];
        Assert.InRange(pixel.R, 197, 203);
        Assert.InRange(pixel.G, 97, 103);
        Assert.InRange(pixel.B, 47, 53);
    }

    [Theory]
    [InlineData("gray2-psv1", 2, false)]
    [InlineData("gray2-psv1", 2, true)]
    [InlineData("gray2-psv1", 8, false)]
    [InlineData("gray2-psv1", 8, true)]
    [InlineData("gray12-psv2", 12, false)]
    [InlineData("gray12-psv2", 12, true)]
    [InlineData("gray16-psv1", 16, false)]
    [InlineData("gray16-psv1", 16, true)]
    [InlineData("gray16-psv1", 8, false)]
    [InlineData("gray16-psv1", 8, true)]
    [InlineData("gray8-psv1", 16, false)]
    [InlineData("gray8-psv1", 16, true)]
    [InlineData("rgb16-psv4", 16, false)]
    [InlineData("rgb16-psv4", 16, true)]
    public void Decode_LosslessNotEightBit_ThrowsNotSupportedException(string name, int bitsPerSample, bool jpegTables)
    {
        (int width, int height) = JpegSegments.GetSize(ReadJpeg(name));
        byte[] tiff = Build(width, height, height, (ushort)bitsPerSample, name.StartsWith("rgb") ? 3 : 1, jpegTables ? EmptyTables : null, ReadJpeg(name));

        Assert.Throws<NotSupportedException>(() => Image.Load<Rgba32>(tiff));
        Assert.Equal(new Size(width, height), Image.Identify(tiff).Size());
    }

    [Fact]
    public void Decode_LosslessStripShorterThanTheImageNeeds_ThrowsInvalidImageContentException()
    {
        byte[] jpeg = ReadJpeg("gray8-psv1");
        (int width, int height) = JpegSegments.GetSize(jpeg);

        Assert.Throws<InvalidImageContentException>(
            () => Image.Load<Rgba32>(Build(width, height + 1, height + 1, 8, 1, EmptyTables, jpeg)));
    }

    // The frame is too large to allocate, so the message shows that its size is checked before its samples are decoded.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_LosslessFrameWiderThanTheImage_ThrowsBeforeTheSamplesAreDecoded(bool jpegTables)
    {
        byte[] jpeg = ReadJpeg("gray8-psv1").ToArray();
        (int width, int height) = JpegSegments.GetSize(jpeg);
        jpeg.AsSpan(JpegSegments.FindFrame(jpeg) + 5, 4).Fill(0xFF);

        InvalidImageContentException exception = Assert.Throws<InvalidImageContentException>(
            () => Image.Load<Rgba32>(Build(width, height, height, 8, 1, jpegTables ? EmptyTables : null, jpeg)));

        Assert.Contains("65535 pixels wide", exception.Message);
    }

    [Fact]
    public void Decode_LosslessWithTablesInNeitherPlace_ThrowsInvalidImageContentException()
    {
        byte[] jpeg = ReadJpeg("gray8-psv1");
        (int width, int height) = JpegSegments.GetSize(jpeg);

        Assert.Throws<InvalidImageContentException>(
            () => Image.Load<Rgba32>(Build(width, height, height, 8, 1, EmptyTables, JpegSegments.RemoveTables(jpeg))));
    }

    private static byte[] Build(int width, int height, int rowsPerStrip, ushort bits, int channels, byte[] tables, params byte[][] strips)
        => Build(width, height, rowsPerStrip, bits, channels, tables, channels == 1 ? TiffPhotometricInterpretation.BlackIsZero : TiffPhotometricInterpretation.Rgb, TiffCompression.Jpeg, strips);

    private static byte[] Build(int width, int height, int rowsPerStrip, ushort bits, int channels, byte[] tables, TiffPhotometricInterpretation photometric, TiffCompression compression, params byte[][] strips)
    {
        TiffTestFileBuilder builder = new TiffTestFileBuilder()
            .AddPage(strips)
            .AddLong(ExifTagValue.ImageWidth, (uint)width)
            .AddLong(ExifTagValue.ImageLength, (uint)height)
            .AddShort(ExifTagValue.BitsPerSample, Enumerable.Repeat(bits, channels).ToArray())
            .AddShort(ExifTagValue.Compression, (ushort)compression)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)photometric)
            .AddShort(ExifTagValue.SamplesPerPixel, (ushort)channels)
            .AddLong(ExifTagValue.RowsPerStrip, (uint)rowsPerStrip);
        if (photometric == TiffPhotometricInterpretation.YCbCr)
        {
            builder.AddShort(ExifTagValue.YCbCrSubsampling, 1, 1);
        }

        if (tables is not null)
        {
            builder.AddEntry(ExifTagValue.JPEGTables, ExifDataType.Undefined, (uint)tables.Length, tables);
        }

        return builder.Build();
    }

    private static byte[] EncodeColor(int width, int height)
    {
        using var image = new Image<Rgb24>(width, height, new Rgb24(200, 100, 50));
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return stream.ToArray();
    }

    private static byte[] ReadJpeg(string name) => TestFile.Create($"Jpg/lossless/{name}.jpg").Bytes;

    /// <summary>
    /// Reads the 8-bit PGM or PPM file that a JPEG file was made from.
    /// </summary>
    private static (int Width, int Height, byte[] Samples) ReadSource(string name)
    {
        string source = name.Split('-')[0];
        byte[] pnm = TestFile.Create($"Jpg/lossless/{source}.{(source.StartsWith("gray") ? "pgm" : "ppm")}").Bytes;
        (int width, int height) = JpegSegments.GetSize(ReadJpeg(name));
        return (width, height, pnm[^(width * height * (source.StartsWith("gray") ? 1 : 3))..]);
    }
}
