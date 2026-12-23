// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jpeg;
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

    /// <summary>
    /// Gets bytes to add before the frame header, or null to change the first byte of the strip, and whether the image has JPEGTables.
    /// </summary>
    public static TheoryData<byte[], bool> StrayBytes
    {
        get
        {
            var data = new TheoryData<byte[], bool>();
            foreach (byte[] bytes in new[] { new byte[] { 0x12, 0x34, 0x56 }, new byte[] { 0x00 }, new byte[] { 0xFF, 0x00 }, null })
            {
                data.Add(bytes, false);
                data.Add(bytes, true);
            }

            return data;
        }
    }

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

    // ITU T.81 B.1.1.2 and B.1.1.4: fill bytes may precede a marker, and TEM and RSTn have no length.
    [Theory]
    [InlineData(new byte[] { 0xFF }, true)]
    [InlineData(new byte[] { 0xFF, 0xFF, 0xFF }, true)]
    [InlineData(new byte[] { 0xFF }, false)]
    [InlineData(new byte[] { 0xFF, 0x01, 0xFF, 0xD0, 0xFF, 0xD7 }, true)]
    public void Decode_LosslessYCbCrWithBytesBeforeAMarker_MatchesTheFileWithout(byte[] bytes, bool beforeFrame)
    {
        byte[] jpeg = ReadJpeg("rgb8-psv1");
        (int width, int height) = JpegSegments.GetSize(jpeg);
        byte[] strip = Insert(jpeg, beforeFrame ? JpegSegments.FindFrame(jpeg) : 2, bytes);

        AssertSamePixels(width, height, TiffPhotometricInterpretation.YCbCr, jpeg, strip);
    }

    [Theory]
    [InlineData(TiffPhotometricInterpretation.YCbCr)]
    [InlineData(TiffPhotometricInterpretation.Rgb)]
    public void Decode_DctStripWithFillBytes_MatchesTheFileWithout(TiffPhotometricInterpretation photometric)
    {
        byte[] jpeg = EncodeColor(16, 16);
        byte[] strip = Insert(jpeg, JpegSegments.FindFrame(jpeg), 0xFF, 0xFF);

        AssertSamePixels(16, 16, photometric, jpeg, strip);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_FillBytesBeforeAFrameWithTheWrongComponentCount_ThrowsInvalidImageContentException(bool lossless)
    {
        byte[] jpeg = lossless ? ReadJpeg("gray8-psv1") : EncodeColor(16, 16, JpegColorType.Luminance);
        (int width, int height) = JpegSegments.GetSize(jpeg);
        byte[] strip = Insert(jpeg, JpegSegments.FindFrame(jpeg), 0xFF);

        InvalidImageContentException exception = Assert.Throws<InvalidImageContentException>(
            () => Image.Load<Rgb24>(Build(width, height, height, 8, 3, null, strip)));

        Assert.Contains("1 components", exception.Message);
    }

    // The JPEG decoder skips bytes that are not a marker, and takes any first byte in front of D8 as the SOI marker.
    [Theory]
    [MemberData(nameof(StrayBytes))]
    public void Decode_StrayBytesAndTheWrongComponentCount_ThrowsInvalidImageContentException(byte[] bytes, bool jpegTables)
    {
        foreach ((byte[] jpeg, int channels, TiffPhotometricInterpretation photometric) in new[]
        {
            (EncodeColor(16, 16), 1, TiffPhotometricInterpretation.BlackIsZero),
            (EncodeColor(16, 16), 1, TiffPhotometricInterpretation.WhiteIsZero),
            (EncodeColor(16, 16, JpegColorType.Luminance), 3, TiffPhotometricInterpretation.Rgb),
            (EncodeColor(16, 16, JpegColorType.Luminance), 3, TiffPhotometricInterpretation.YCbCr),
            (ReadJpeg("rgb8-psv1"), 1, TiffPhotometricInterpretation.BlackIsZero),
            (ReadJpeg("gray8-psv1"), 3, TiffPhotometricInterpretation.Rgb),
            (ReadJpeg("gray8-psv1"), 3, TiffPhotometricInterpretation.YCbCr),
        })
        {
            (int width, int height) = JpegSegments.GetSize(jpeg);
            byte[] tiff = Build(width, height, height, 8, channels, jpegTables ? EmptyTables : null, photometric, TiffCompression.Jpeg, AddStrayBytes(jpeg, bytes));

            InvalidImageContentException exception = Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgb24>(tiff));
            Assert.Contains("samples per pixel", exception.Message);
        }
    }

    [Theory]
    [MemberData(nameof(StrayBytes))]
    public void Decode_StrayBytesAndTheRightComponentCount_MatchesTheFileWithout(byte[] bytes, bool jpegTables)
    {
        foreach ((byte[] jpeg, int channels, TiffPhotometricInterpretation photometric) in new[]
        {
            (EncodeColor(16, 16, JpegColorType.Luminance), 1, TiffPhotometricInterpretation.BlackIsZero),
            (EncodeColor(16, 16), 3, TiffPhotometricInterpretation.Rgb),
            (EncodeColor(16, 16), 3, TiffPhotometricInterpretation.YCbCr),
            (ReadJpeg("gray8-psv1"), 1, TiffPhotometricInterpretation.BlackIsZero),
            (ReadJpeg("rgb8-psv1"), 3, TiffPhotometricInterpretation.Rgb),
        })
        {
            (int width, int height) = JpegSegments.GetSize(jpeg);
            byte[] tables = jpegTables ? EmptyTables : null;
            using Image<Rgb24> expected = Image.Load<Rgb24>(Build(width, height, height, 8, channels, tables, photometric, TiffCompression.Jpeg, jpeg));
            using Image<Rgb24> actual = Image.Load<Rgb24>(Build(width, height, height, 8, channels, tables, photometric, TiffCompression.Jpeg, AddStrayBytes(jpeg, bytes)));

            ImageComparer.Exact.VerifySimilarity(expected, actual);
        }
    }

    [Theory]
    [InlineData(new byte[] { 0x12, 0x34, 0x56 })]
    [InlineData(new byte[] { 0x00 })]
    [InlineData(new byte[] { 0xFF, 0x00 })]
    [InlineData(null)]
    public void Decode_LosslessYCbCrWithStrayBytes_MatchesTheFileWithout(byte[] bytes)
    {
        byte[] jpeg = ReadJpeg("rgb8-psv1");
        (int width, int height) = JpegSegments.GetSize(jpeg);

        AssertSamePixels(width, height, TiffPhotometricInterpretation.YCbCr, jpeg, AddStrayBytes(jpeg, bytes));
    }

    // The strip runs past the end of the file. What such a strip decodes to is kept, but not when it contradicts the TIFF entries.
    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0xFF, 0xFF })]
    [InlineData(new byte[] { 0x12, 0x34, 0x56 })]
    public void Decode_StripPastTheEndOfFileWithTheWrongComponentCount_ThrowsInvalidImageContentException(byte[] bytes)
    {
        foreach ((byte[] jpeg, int channels, TiffPhotometricInterpretation photometric) in new[]
        {
            (EncodeColor(16, 16), 1, TiffPhotometricInterpretation.BlackIsZero),
            (EncodeColor(16, 16, JpegColorType.Luminance), 3, TiffPhotometricInterpretation.Rgb),
            (EncodeColor(16, 16, JpegColorType.Luminance), 3, TiffPhotometricInterpretation.YCbCr),
            (ReadJpeg("gray8-psv1"), 3, TiffPhotometricInterpretation.YCbCr),
        })
        {
            (int width, int height) = JpegSegments.GetSize(jpeg);
            byte[] tiff = Build(width, height, height, 8, channels, null, photometric, TiffCompression.Jpeg, AddStrayBytes(jpeg, bytes));

            InvalidImageContentException exception = Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgb24>(WithStripPastTheEndOfFile(tiff)));
            Assert.Contains("samples per pixel", exception.Message);
        }
    }

    [Fact]
    public void Decode_StripPastTheEndOfFileWithTheRightComponentCount_KeepsWhatItHolds()
    {
        byte[] jpeg = EncodeColor(16, 16);
        byte[] tiff = Build(16, 16, 16, 8, 3, null, jpeg);
        byte[] corrupt = Build(16, 16, 16, 8, 3, null, Insert(jpeg, 2, 0xFF, 0xDB, 0x00, 0x03, 0x00));

        using Image<Rgb24> expected = Image.Load<Rgb24>(tiff);
        using Image<Rgb24> actual = Image.Load<Rgb24>(WithStripPastTheEndOfFile(tiff));
        using Image<Rgb24> blank = Image.Load<Rgb24>(WithStripPastTheEndOfFile(corrupt));

        ImageComparer.Exact.VerifySimilarity(expected, actual);
        Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgb24>(corrupt));
        Assert.Equal(default, blank[8, 8]);
    }

    // The JPEG decoder reads the length of a reserved marker and then looks for the next marker, so it reads the COM
    // segment. A reader that skips the length lands in the payload, which holds a frame header with another component count.
    [Theory]
    [InlineData(TiffPhotometricInterpretation.BlackIsZero, false)]
    [InlineData(TiffPhotometricInterpretation.Rgb, false)]
    [InlineData(TiffPhotometricInterpretation.YCbCr, false)]
    [InlineData(TiffPhotometricInterpretation.BlackIsZero, true)]
    [InlineData(TiffPhotometricInterpretation.Rgb, true)]
    [InlineData(TiffPhotometricInterpretation.YCbCr, true)]
    public void Decode_ReservedMarkerBeforeACommentThatHoldsAFrameHeader_MatchesTheFileWithout(TiffPhotometricInterpretation photometric, bool lossless)
    {
        bool gray = photometric == TiffPhotometricInterpretation.BlackIsZero;
        byte[] jpeg = lossless
            ? ReadJpeg(gray ? "gray8-psv1" : "rgb8-psv1")
            : EncodeColor(16, 16, gray ? JpegColorType.Luminance : JpegColorType.YCbCrRatio420);
        (int width, int height) = JpegSegments.GetSize(jpeg);

        byte[] frameHeader = { 0xFF, 0xC0, 0, 11, 8, 0, 16, 0, 16, (byte)(gray ? 3 : 1), 1, 0x11, 0 };
        byte[] bytes = new byte[] { 0xFF, 0x12, 0, 8, 0xFF, 0xFE, 0, 17, 0, 0 }.Concat(frameHeader).ToArray();
        byte[] strip = Insert(jpeg, JpegSegments.FindFrame(jpeg), bytes);

        int channels = gray ? 1 : 3;
        using Image<Rgb24> expected = Image.Load<Rgb24>(Build(width, height, height, 8, channels, null, photometric, TiffCompression.Jpeg, jpeg));
        using Image<Rgb24> actual = Image.Load<Rgb24>(Build(width, height, height, 8, channels, null, photometric, TiffCompression.Jpeg, strip));

        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Theory]
    [InlineData(0xC0, 5)]
    [InlineData(0xC0, 2)]
    [InlineData(0xC3, 4)]
    [InlineData(0xC5, 3)]
    [InlineData(0xC9, 3)]
    public void Decode_FrameThatTheJpegDecoderRefuses_WithTheWrongComponentCount_ThrowsInvalidImageContentException(byte marker, byte components)
    {
        byte[] strip = EncodeColor(16, 16, JpegColorType.Luminance);
        int frame = JpegSegments.FindFrame(strip);
        strip[frame + 1] = marker;
        strip[frame + 9] = components;

        InvalidImageContentException exception = Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgb24>(Build(16, 16, 16, 8, 1, null, strip)));

        Assert.Contains($"{components} components", exception.Message);
    }

    [Fact]
    public void Decode_YCbCrStripOfFillBytes_ThrowsInvalidImageContentException()
    {
        byte[] strip = Enumerable.Repeat((byte)0xFF, 100_000).ToArray();
        strip[1] = 0xD8;

        Assert.Throws<InvalidImageContentException>(
            () => Image.Load<Rgb24>(Build(8, 8, 8, 8, 3, null, TiffPhotometricInterpretation.YCbCr, TiffCompression.Jpeg, strip)));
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

    private static void AssertSamePixels(int width, int height, TiffPhotometricInterpretation photometric, byte[] expectedStrip, byte[] actualStrip)
    {
        using Image<Rgb24> expected = Image.Load<Rgb24>(Build(width, height, height, 8, 3, null, photometric, TiffCompression.Jpeg, expectedStrip));
        using Image<Rgb24> actual = Image.Load<Rgb24>(Build(width, height, height, 8, 3, null, photometric, TiffCompression.Jpeg, actualStrip));

        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    /// <summary>
    /// Sets the StripByteCounts value of a TIFF with one strip to more bytes than the file holds.
    /// </summary>
    private static byte[] WithStripPastTheEndOfFile(byte[] tiff)
    {
        byte[] entry = { 0x17, 0x01, (byte)ExifDataType.Long, 0, 1, 0, 0, 0 };
        byte[] result = tiff.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(result.AsSpan().LastIndexOf(entry) + entry.Length), 2 * tiff.Length);
        return result;
    }

    private static byte[] AddStrayBytes(byte[] jpeg, byte[] bytes)
    {
        if (bytes is not null)
        {
            return Insert(jpeg, JpegSegments.FindFrame(jpeg), bytes);
        }

        byte[] strip = jpeg.ToArray();
        strip[0] = 0;
        return strip;
    }

    private static byte[] Insert(byte[] jpeg, int offset, params byte[] bytes)
        => jpeg.Take(offset).Concat(bytes).Concat(jpeg.Skip(offset)).ToArray();

    private static byte[] EncodeColor(int width, int height, JpegColorType colorType = JpegColorType.YCbCrRatio420)
    {
        using var image = new Image<Rgb24>(width, height, new Rgb24(200, 100, 50));
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream, new JpegEncoder { ColorType = colorType });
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
