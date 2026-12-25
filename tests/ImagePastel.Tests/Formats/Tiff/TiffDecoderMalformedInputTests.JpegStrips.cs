// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Tests.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <content>
/// Lossless and planar JPEG strips that claim more rows than they give, or that share their data.
/// </content>
public partial class TiffDecoderMalformedInputTests
{
    private const int RowsOfTallFrame = 11;

    // With 65,535 rows the frame needs over 4 MB, which the memory limit does not allow.
    [Theory]
    [InlineData("gray8-psv1", false, false)]
    [InlineData("gray8-psv1", true, false)]
    [InlineData("gray8-psv1", true, true)]
    [InlineData("gray8-psv4-restart1", false, false)]
    [InlineData("gray8-psv4-restart1", true, false)]
    [InlineData("rgb8-psv1", false, false)]
    [InlineData("rgb8-psv1", true, false)]
    [InlineData("rgb8-psv5-restart2", true, false)]
    [InlineData("rgb8-noninterleaved", false, false)]
    public void Decode_LosslessFrameTallerThanStrip_DecodesTheRowsOfTheStrip(string name, bool jpegTables, bool planar)
    {
        byte[] jpeg = LosslessJpeg(name);
        (int width, int rowsInFrame) = JpegSegments.GetSize(jpeg);
        Assert.InRange(rowsInFrame, RowsOfTallFrame + 1, ushort.MaxValue);
        byte[] tables = jpegTables ? JpegSegments.GetTables(jpeg) : null;
        byte[] strip = jpegTables ? JpegSegments.RemoveTables(jpeg) : jpeg;
        int samples = name.StartsWith("rgb", StringComparison.Ordinal) || planar ? 3 : 1;
        byte[][] strips = Enumerable.Repeat(strip, planar ? 3 : 1).ToArray();
        using Image<Rgb24> expected = Decode<Rgb24>(BuildTiff(JpegStripsPage(width, rowsInFrame, samples, planar, rowsInFrame, tables, strips)));

        BinaryPrimitives.WriteUInt16BigEndian(strip.AsSpan(JpegSegments.FindFrame(strip) + 5), ushort.MaxValue);
        byte[] tiff = BuildTiff(JpegStripsPage(width, RowsOfTallFrame, samples, planar, RowsOfTallFrame, tables, strips));
        using Image<Rgb24> actual = Decode<Rgb24>(tiff, CreateConfiguration(allocationLimitMegabytes: 1));

        Assert.Equal(Pixels(expected).Take(width * RowsOfTallFrame), Pixels(actual));
    }

    [Fact]
    public void Decode_LosslessFrameMuchWiderThanTheImage_ThrowsWithoutDecodingTheFrame()
    {
        byte[] strip = LosslessJpeg("rgb8-psv1");
        BinaryPrimitives.WriteUInt32BigEndian(strip.AsSpan(JpegSegments.FindFrame(strip) + 5), uint.MaxValue);

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(
            () => Decode<Rgb24>(BuildTiff(JpegStripsPage(16, 16, 3, false, 16, null, strip)), CreateConfiguration(allocationLimitMegabytes: 1)));

        Assert.Equal("TIFF JPEG strip is 65535 pixels wide and 65535 pixels high, but needs 16 by 16 pixels.", ex.Message);
    }

    // The JPEGTables define one table 400 times.
    [Fact]
    public void Decode_ManyLosslessStripsWithJpegTables_ReadsTheTablesOnce()
    {
        const int stripCount = 50;
        byte[] jpeg = LosslessJpeg("gray8-psv1");
        (int width, int height) = JpegSegments.GetSize(jpeg);
        byte[] strip = JpegSegments.RemoveTables(jpeg);
        byte[] unusedTable = { 0xFF, JpegConstants.Markers.DHT, 0, 20, 3, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        byte[] tables = JpegSegments.GetTables(jpeg);
        tables = tables.Take(tables.Length - 2).Concat(Enumerable.Repeat(unusedTable, 400).SelectMany(t => t)).Concat(tables.Skip(tables.Length - 2)).ToArray();
        TestMemoryAllocator allocator = new();
        allocator.EnableNonThreadSafeLogging();
        Configuration configuration = Configuration.CreateDefaultInstance();
        configuration.MemoryAllocator = allocator;

        using Image<L8> image = Decode<L8>(BuildTiff(JpegStripsPage(width, height * stripCount, 1, false, height, tables, Enumerable.Repeat(strip, stripCount).ToArray())), configuration);

        using Image<L8> expected = Decode<L8>(BuildTiff(JpegStripsPage(width, height, 1, false, height, null, jpeg)));
        for (int i = 0; i < stripCount; i++)
        {
            Assert.Equal(Pixels(expected), Pixels(image).Skip(i * width * height).Take(width * height));
        }

        Assert.InRange(allocator.AllocationLog.Count, 1, 5000);
    }

    // The last strip has fewer rows than the others.
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Decode_JpegStripsThatShareTheirData_MatchStripsWithTheirOwn(bool lossless, bool planar, bool jpegTables)
    {
        const int stripCount = 5;
        byte[][] strips = planar ? GrayJpegStrips(lossless) : new[] { ColorJpegStrip(lossless) };
        (int width, int rowsPerStrip) = JpegSegments.GetSize(strips[0]);
        int height = (rowsPerStrip * stripCount) - 3;

        // Fill bytes before the first marker, so that reading a strip again reads the file again.
        strips = strips.Select(s => s.Take(2).Concat(Enumerable.Repeat((byte)0xFF, 20_000)).Concat(s.Skip(2)).ToArray()).ToArray();

        // Tables that define nothing. The strips have their own.
        byte[] tables = jpegTables ? new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 } : null;
        TiffPage own = JpegStripsPage(width, height, 3, planar, rowsPerStrip, tables, RepeatStrips(strips, stripCount));
        TiffPage shared = JpegStripsPage(width, height, 3, planar, rowsPerStrip, tables, strips);
        shared.StripOffsets = RepeatStrips(shared.StripOffsets, stripCount);
        shared.StripByteCounts = RepeatStrips(shared.StripByteCounts, stripCount);
        using CountingStream stream = new(BuildTiff(shared));

        using Image<Rgb24> expected = Decode<Rgb24>(BuildTiff(own));
        using Image<Rgb24> actual = Image.Load<Rgb24>(Configuration.Default, stream, new TiffDecoder());

        Assert.Equal(Pixels(expected), Pixels(actual));

        // Each strip is read once for its headers and once for its samples, and the first strip can be read before that.
        Assert.InRange(stream.BytesRead, 1, 4 * stream.Length);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Decode_JpegStripsThatShareDataOfAnotherShape_ThrowAsStripsWithTheirOwn(bool lossless, bool wrongComponentCount)
    {
        const int stripCount = 5;
        byte[][] strips = GrayJpegStrips(lossless);
        (int width, int rowsPerStrip) = JpegSegments.GetSize(strips[0]);
        if (wrongComponentCount)
        {
            strips[2] = ColorJpegStrip(lossless);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(strips[2].AsSpan(JpegSegments.FindFrame(strips[2]) + 5), (ushort)(rowsPerStrip - 1));
        }

        TiffPage own = JpegStripsPage(width, rowsPerStrip * stripCount, 3, true, rowsPerStrip, null, RepeatStrips(strips, stripCount));
        TiffPage shared = JpegStripsPage(width, rowsPerStrip * stripCount, 3, true, rowsPerStrip, null, strips);
        shared.StripOffsets = RepeatStrips(shared.StripOffsets, stripCount);
        shared.StripByteCounts = RepeatStrips(shared.StripByteCounts, stripCount);

        string expected = Assert.Throws<InvalidImageContentException>(() => Decode<Rgb24>(BuildTiff(own))).Message;
        string actual = Assert.Throws<InvalidImageContentException>(() => Decode<Rgb24>(BuildTiff(shared))).Message;

        Assert.StartsWith(wrongComponentCount ? "TIFF JPEG strip has 3 components" : $"TIFF JPEG strip is {width} pixels wide and {rowsPerStrip - 1} pixels high", expected);
        Assert.Equal(expected, actual);
    }

    // The decoder looks at the first strip of a YCbCr page before it decodes the page.
    [Fact]
    public void Decode_YCbCrPagesThatShareAStripWithALongHeader_ThrowsBeforeReadingThemAll()
    {
        const int pageCount = 100;
        byte[] jpeg = JpegStrip(8, 8, true);
        byte[] quantizationTable = new byte[] { 0xFF, JpegConstants.Markers.DQT, 0, 67, 3 }.Concat(Enumerable.Repeat((byte)1, 64)).ToArray();
        byte[] strip = jpeg.Take(2).Concat(Enumerable.Repeat(quantizationTable, 5000).SelectMany(b => b)).Concat(jpeg.Skip(2)).ToArray();
        TiffPage[] pages = Enumerable.Range(0, pageCount)
            .Select(_ => TiffPage.Create(8, 8, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.YCbCr, false, 8, new[] { strip }))
            .ToArray();
        foreach (TiffPage page in pages)
        {
            page.Compression = TiffCompression.Jpeg;
        }

        ShareDataOfFirstPage(pages);
        using CountingStream stream = new(BuildTiff(pages));

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgb24>(Configuration.Default, stream, new TiffDecoder()));

        Assert.StartsWith("The TIFF strips hold more than ", ex.Message);
        long limit = (16 * stream.Length) + (4 * 1024 * 1024);
        Assert.InRange(stream.BytesRead, 0, 2 * (limit + stream.Length));
    }

    /// <summary>
    /// Creates three frames of one component and one size that decode to different samples.
    /// </summary>
    private static byte[][] GrayJpegStrips(bool lossless)
    {
        if (lossless)
        {
            return new[] { "gray8-psv1", "gray8-psv1-pt2", "gray8-psv4-pt3" }.Select(LosslessJpeg).ToArray();
        }

        byte[][] strips = Enumerable.Range(0, 3).Select(_ => JpegStrip(16, 16, false)).ToArray();
        for (int i = 0; i < strips.Length; i++)
        {
            // The quantization value of the DC coefficients.
            strips[i][strips[i].AsSpan().IndexOf(new byte[] { 0xFF, JpegConstants.Markers.DQT }) + 5] += (byte)(5 * i);
        }

        return strips;
    }

    private static byte[] ColorJpegStrip(bool lossless) => lossless ? LosslessJpeg("rgb8-psv1") : JpegStrip(16, 16, true);

    // The bytes of a test file are shared by all tests, and some tests change them.
    private static byte[] LosslessJpeg(string name) => (byte[])TestFile.Create($"Jpg/lossless/{name}.jpg").Bytes.Clone();

    private static T[] RepeatStrips<T>(T[] planes, int count) => planes.SelectMany(s => Enumerable.Repeat(s, count)).ToArray();

    private static TiffPage JpegStripsPage(int width, int height, int samples, bool planar, int rowsPerStrip, byte[] tables, params byte[][] strips)
    {
        TiffPhotometricInterpretation photometric = samples == 3 ? TiffPhotometricInterpretation.Rgb : TiffPhotometricInterpretation.BlackIsZero;
        TiffPage page = TiffPage.Create(width, height, Enumerable.Repeat((ushort)8, samples).ToArray(), photometric, planar, (uint)rowsPerStrip, strips);
        page.Compression = TiffCompression.Jpeg;
        if (tables is not null)
        {
            page.ExtraEntries.Add((ExifTagValue.JPEGTables, ExifDataType.Undefined, tables.Select(b => (uint)b).ToArray()));
        }

        return page;
    }
}
