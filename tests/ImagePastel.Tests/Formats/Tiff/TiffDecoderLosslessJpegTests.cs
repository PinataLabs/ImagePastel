// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Decodes TIFF files whose strips are lossless JPEG streams and that have a JPEGTables entry. The strips are the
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
    }

    [Theory]
    [InlineData("gray8-psv1", TablesIn.Strip)]
    [InlineData("gray8-psv1", TablesIn.JpegTables)]
    [InlineData("gray8-psv1", TablesIn.Both)]
    [InlineData("gray8-psv4-restart1", TablesIn.JpegTables)]
    [InlineData("rgb8-psv1", TablesIn.Strip)]
    [InlineData("rgb8-psv1", TablesIn.JpegTables)]
    [InlineData("rgb8-psv1", TablesIn.Both)]
    [InlineData("rgb8-psv5-restart2", TablesIn.JpegTables)]
    [InlineData("rgb8-noninterleaved", TablesIn.Strip)]
    public void Decode_LosslessStripsWithJpegTables_MatchesSource(string name, TablesIn tablesIn)
    {
        byte[] jpeg = ReadJpeg(name);
        byte[] tables = tablesIn == TablesIn.Strip ? EmptyTables : JpegSegments.GetTables(jpeg);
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

    [Fact]
    public void Decode_LosslessYCbCrWithJpegTables_ConvertsOnce()
    {
        byte[] jpeg = ReadJpeg("rgb8-psv1");
        (int width, int height, byte[] samples) = ReadSource("rgb8-psv1");

        using Image<Rgb24> expected = Image.Load<Rgb24>(
            Build(width, height, height, 8, 3, null, TiffPhotometricInterpretation.YCbCr, TiffCompression.None, samples));
        using Image<Rgb24> actual = Image.Load<Rgb24>(
            Build(width, height, height, 8, 3, EmptyTables, TiffPhotometricInterpretation.YCbCr, TiffCompression.Jpeg, jpeg));

        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Theory]
    [InlineData("gray2-psv1", 2)]
    [InlineData("gray2-psv1", 8)]
    [InlineData("gray12-psv2", 12)]
    [InlineData("gray16-psv1", 16)]
    [InlineData("gray16-psv1", 8)]
    [InlineData("gray8-psv1", 16)]
    [InlineData("rgb16-psv4", 16)]
    public void Decode_LosslessNotEightBitWithJpegTables_ThrowsNotSupportedException(string name, int bitsPerSample)
    {
        (int width, int height) = JpegSegments.GetSize(ReadJpeg(name));
        byte[] tiff = Build(width, height, height, (ushort)bitsPerSample, name.StartsWith("rgb") ? 3 : 1, EmptyTables, ReadJpeg(name));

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
