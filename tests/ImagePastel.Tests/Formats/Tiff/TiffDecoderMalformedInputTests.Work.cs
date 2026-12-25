// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Numerics;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Jpg;
using PinataLabs.ImagePastel.Tests.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <content>
/// Small files whose entries claim much more data than the file or the strip holds.
/// </content>
public partial class TiffDecoderMalformedInputTests
{
    // The rows of the frame below the strip are not part of the image.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Decode_JpegFrameTallerThanStrip_DecodesTheRowsOfTheStrip(bool rgb, bool fillByteBeforeFrame)
    {
        const int width = 40;
        const int rowsInFrame = 32;
        const int rowsInStrip = 11;
        byte[] strip = JpegStrip(width, rowsInFrame, rgb);
        byte[] complete = BuildJpegTiff(width, rowsInFrame, rgb, strip);

        // With 65,535 rows the frame needs over 2 MB, which the memory limit does not allow.
        int frame = strip.AsSpan().IndexOf(new byte[] { 0xFF, 0xC0 });
        BinaryPrimitives.WriteUInt16BigEndian(strip.AsSpan(frame + 5), ushort.MaxValue);
        if (fillByteBeforeFrame)
        {
            byte[] filled = new byte[strip.Length + 1];
            strip.AsSpan(0, frame).CopyTo(filled);
            filled[frame] = 0xFF;
            strip.AsSpan(frame).CopyTo(filled.AsSpan(frame + 1));
            strip = filled;
        }

        using Image<Rgb24> expected = Decode<Rgb24>(complete);
        using Image<Rgb24> actual = Decode<Rgb24>(BuildJpegTiff(width, rowsInStrip, rgb, strip), CreateConfiguration(allocationLimitMegabytes: 1));

        for (int y = 0; y < rowsInStrip; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Assert.Equal(expected[x, y], actual[x, y]);
            }
        }
    }

    public static TheoryData<string, int, bool, bool, bool, bool> TallJpegFrameData()
    {
        TheoryData<string, int, bool, bool, bool, bool> data = new();
        bool[] both = { false, true };
        foreach (string scans in new[] { "012", "0 12", "0 1 2" })
        {
            foreach (int restartInterval in new[] { 0, 7 })
            {
                foreach (bool progressive in both)
                {
                    foreach (bool subsampled in both)
                    {
                        foreach (bool tables in both)
                        {
                            data.Add(scans, restartInterval, progressive, subsampled, tables, false);
                            data.Add(scans, restartInterval, progressive, subsampled, tables, true);
                        }
                    }
                }
            }
        }

        return data;
    }

    // The frame holds more rows than the strip, and its header can claim 65,535.
    [Theory]
    [MemberData(nameof(TallJpegFrameData))]
    public void Decode_TallJpegFrameOfAnyLayout_DecodesTheRowsOfTheStrip(string scans, int restartInterval, bool progressive, bool subsampled, bool tables, bool claimsMoreRows)
    {
        JpegDecoderTests.MultiScanFrame layout = subsampled ? JpegDecoderTests.MultiScanFrame.YCbCr420 : JpegDecoderTests.MultiScanFrame.YCbCr444;
        byte[] strip = JpegDecoderTests.BuildMultiScanJpeg(layout, scans, restartInterval, progressive);
        int frame = strip.AsSpan().IndexOf(new byte[] { 0xFF, progressive ? JpegConstants.Markers.SOF2 : JpegConstants.Markers.SOF0 });
        int rowsInFrame = BinaryPrimitives.ReadUInt16BigEndian(strip.AsSpan(frame + 5));
        int width = BinaryPrimitives.ReadUInt16BigEndian(strip.AsSpan(frame + 7));
        const int rowsInStrip = 11;
        using Image<Rgb24> expected = Decode<Rgb24>(BuildJpegTiff(width, rowsInFrame, true, strip, tables));
        if (claimsMoreRows)
        {
            BinaryPrimitives.WriteUInt16BigEndian(strip.AsSpan(frame + 5), ushort.MaxValue);
        }

        using Image<Rgb24> actual = Decode<Rgb24>(BuildJpegTiff(width, rowsInStrip, true, strip, tables), CreateConfiguration(allocationLimitMegabytes: 1));

        Assert.Equal(Pixels(expected).Take(width * rowsInStrip), Pixels(actual));
    }

    // The DHT segment is too short to hold a table, so the JPEG decoder reads none of it and finds the frame header
    // whose first byte is the last of the segment.
    [Fact]
    public void Decode_TallJpegFrameThatStartsInAnotherSegment_DecodesTheRowsOfTheStrip()
    {
        const int width = 40;
        const int rowsInStrip = 11;
        byte[] strip = JpegStrip(width, 32, false);
        int frame = strip.AsSpan().IndexOf(new byte[] { 0xFF, 0xC0 });
        using Image<Rgb24> expected = Decode<Rgb24>(BuildJpegTiff(width, rowsInStrip, false, strip));
        BinaryPrimitives.WriteUInt16BigEndian(strip.AsSpan(frame + 5), ushort.MaxValue);
        strip = strip.Take(frame).Concat(new byte[] { 0xFF, 0xC4, 0, 4, 0 }).Concat(strip.Skip(frame)).ToArray();

        using Image<Rgb24> actual = Decode<Rgb24>(BuildJpegTiff(width, rowsInStrip, false, strip), CreateConfiguration(allocationLimitMegabytes: 1));

        Assert.Equal(Pixels(expected), Pixels(actual));
    }

    [Fact]
    public void Decode_TallJpegFramePastTheEndOfItsStrip_ThrowsWithoutDecodingTheFrame()
    {
        byte[] strip = JpegStrip(40, 32, false);
        BinaryPrimitives.WriteUInt16BigEndian(strip.AsSpan(strip.AsSpan().IndexOf(new byte[] { 0xFF, 0xC0 }) + 5), ushort.MaxValue);
        TiffPage page = JpegPage(40, 11, false, strip);
        page.StripByteCounts[0] = 2;

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Decode<Rgb24>(BuildTiff(page), CreateConfiguration(allocationLimitMegabytes: 1)));

        Assert.Equal("Out of range when reading a strip.", ex.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_JpegFrameMuchWiderThanTheImage_ThrowsWithoutDecodingTheFrame(bool tables)
    {
        byte[] strip = JpegStrip(40, 32, true);
        BinaryPrimitives.WriteUInt16BigEndian(strip.AsSpan(strip.AsSpan().IndexOf(new byte[] { 0xFF, 0xC0 }) + 7), ushort.MaxValue);

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(
            () => Decode<Rgb24>(BuildJpegTiff(40, 32, true, strip, tables), CreateConfiguration(allocationLimitMegabytes: 1)));

        Assert.Equal("TIFF JPEG strip is 65535 pixels wide, but the image is 40 pixels wide.", ex.Message);
    }

    // The JPEGTables define one table 400 times, and a strip can replace a table for itself alone.
    [Fact]
    public void Decode_ManyStripsWithJpegTables_ReadsTheTablesOnce()
    {
        const int width = 16;
        const int stripCount = 50;
        byte[] jpeg = JpegStrip(width, 8, false);
        int quantization = jpeg.AsSpan().IndexOf(new byte[] { 0xFF, JpegConstants.Markers.DQT });
        int quantizationLength = 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(quantization + 2));
        int huffman = jpeg.AsSpan().IndexOf(new byte[] { 0xFF, JpegConstants.Markers.DHT });
        int huffmanLength = 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(huffman + 2));
        int frame = jpeg.AsSpan().IndexOf(new byte[] { 0xFF, JpegConstants.Markers.SOF0 });
        int frameLength = 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(frame + 2));
        int scan = jpeg.AsSpan().IndexOf(new byte[] { 0xFF, JpegConstants.Markers.SOS });

        byte[] quantizationTable = jpeg.AsSpan(quantization, quantizationLength).ToArray();
        byte[] coarseTable = quantizationTable.Select((b, i) => i is < 5 or > 68 ? b : (byte)200).ToArray();
        byte[] body = jpeg.AsSpan(frame, frameLength).ToArray().Concat(jpeg.Skip(scan)).ToArray();
        byte[] start = { 0xFF, JpegConstants.Markers.SOI };
        byte[] strip = start.Concat(body).ToArray();
        byte[] coarseStrip = start.Concat(coarseTable).Concat(body).ToArray();
        byte[] unusedTable = { 0xFF, JpegConstants.Markers.DHT, 0, 20, 3, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        byte[] tables = start.Concat(quantizationTable)
            .Concat(jpeg.AsSpan(huffman, huffmanLength).ToArray())
            .Concat(Enumerable.Repeat(unusedTable, 400).SelectMany(t => t))
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.EOI })
            .ToArray();
        TiffPage page = TiffPage.Create(width, 8 * stripCount, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 8, Enumerable.Range(0, stripCount).Select(i => i % 2 == 0 ? strip : coarseStrip).ToArray());
        page.Compression = TiffCompression.Jpeg;
        page.ExtraEntries.Add((ExifTagValue.JPEGTables, ExifDataType.Undefined, tables.Select(b => (uint)b).ToArray()));
        TestMemoryAllocator allocator = new();
        allocator.EnableNonThreadSafeLogging();
        Configuration configuration = Configuration.CreateDefaultInstance();
        configuration.MemoryAllocator = allocator;

        using Image<L8> image = Decode<L8>(BuildTiff(page), configuration);

        using Image<L8> fine = Image.Load<L8>(jpeg);
        using Image<L8> coarse = Image.Load<L8>(jpeg.Take(quantization).Concat(coarseTable).Concat(jpeg.Skip(quantization + quantizationLength)).ToArray());
        Assert.NotEqual(Pixels(fine), Pixels(coarse));
        for (int i = 0; i < stripCount; i++)
        {
            Assert.Equal(Pixels(i % 2 == 0 ? fine : coarse), Pixels(image).Skip(i * width * 8).Take(width * 8));
        }

        Assert.InRange(allocator.AllocationLog.Count, 1, 5000);
    }

    // The decoder limits the rows of the frame. An earlier way to do that copied the whole strip, padding included.
    [Fact]
    public void Decode_TallJpegFramesWithPadding_DoesNotReadThePadding()
    {
        // The byte counts differ, so no two strips are equal.
        const int stripCount = 15;
        byte[] jpeg = JpegStrip(8, 32, false);
        byte[] strip = new byte[2_000_000];
        jpeg.CopyTo(strip, 0);
        TiffPage page = TiffPage.Create(8, stripCount, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 1, new[] { strip });
        page.Compression = TiffCompression.Jpeg;
        page.RepeatStrip(stripCount);
        for (int i = 0; i < stripCount; i++)
        {
            page.StripByteCounts[i] -= (uint)i;
        }

        using CountingStream stream = new(BuildTiff(page));
        using Image<L8> image = Image.Load<L8>(Configuration.Default, stream, new TiffDecoder());

        Assert.InRange(stream.BytesRead, 1, stream.Length);
        Assert.Equal(Enumerable.Repeat(Pixels(image).Take(8), stripCount).SelectMany(p => p), Pixels(image));
    }

    // Writers may store one blank strip and point every blank entry at it.
    [Theory]
    [InlineData(false, TiffCompression.PackBits)]
    [InlineData(true, TiffCompression.PackBits)]
    [InlineData(false, TiffCompression.Deflate)]
    public void Decode_StripsThatShareTheirData_ReadsTheDataOnce(bool planar, TiffCompression compression)
    {
        const int stripCount = 50;
        ushort[] bitsPerSample = planar ? new ushort[] { 8, 8, 8 } : new ushort[] { 8 };
        byte[] strip = compression == TiffCompression.PackBits ? PaddedPackBitsStrip(100_000) : PaddedDeflateStrip(100_000);
        TiffPhotometricInterpretation photometric = planar ? TiffPhotometricInterpretation.Rgb : TiffPhotometricInterpretation.BlackIsZero;
        TiffPage page = TiffPage.Create(4, (stripCount * 2) - 1, bitsPerSample, photometric, planar, 2, new[] { strip });
        page.Compression = compression;
        page.RepeatStrip(stripCount * bitsPerSample.Length);
        using CountingStream stream = new(BuildTiff(page));

        using Image<L8> image = Image.Load<L8>(Configuration.Default, stream, new TiffDecoder());

        Assert.InRange(stream.BytesRead, 1, stream.Length * (bitsPerSample.Length + 1));
        Assert.Equal(Enumerable.Range(0, stripCount).SelectMany(_ => new[] { 1, 2, 3, 4, 5, 6, 7, 8 }).Take(image.Width * image.Height), Pixels(image).Select(p => (int)p.PackedValue));
    }

    // Every second entry, or every second entry of the last plane, differs from the one before.
    [Theory]
    [InlineData(false, true, TiffCompression.PackBits)]
    [InlineData(false, false, TiffCompression.Deflate)]
    [InlineData(false, true, TiffCompression.Deflate)]
    [InlineData(true, false, TiffCompression.Deflate)]
    public void Decode_StripsThatTakeTurnsToShareTheirData_ReadsTheDataOfEachOnce(bool planar, bool sameOffset, TiffCompression compression)
    {
        const int stripCount = 50;
        ushort[] bitsPerSample = planar ? new ushort[] { 8, 8, 8 } : new ushort[] { 8 };
        byte[] first = compression == TiffCompression.PackBits ? PaddedPackBitsStrip(100_000) : PaddedDeflateStrip(100_000);
        byte[] second = first.ToArray();
        if (!sameOffset)
        {
            // The last sample of the last row.
            second[^5] = 9;
        }

        TiffPhotometricInterpretation photometric = planar ? TiffPhotometricInterpretation.Rgb : TiffPhotometricInterpretation.BlackIsZero;
        TiffPage page = TiffPage.Create(4, stripCount * 2, bitsPerSample, photometric, planar, 2, new[] { first, second });
        page.Compression = compression;
        uint offset = page.StripOffsets[1];
        page.RepeatStrip(stripCount * bitsPerSample.Length);
        for (int i = page.StripOffsets.Length - stripCount + 1; i < page.StripOffsets.Length; i += 2)
        {
            if (sameOffset)
            {
                page.StripByteCounts[i]++;
            }
            else
            {
                page.StripOffsets[i] = offset;
            }
        }

        using CountingStream stream = new(BuildTiff(page));

        using Image<Rgb24> image = Image.Load<Rgb24>(Configuration.Default, stream, new TiffDecoder());

        Assert.InRange(stream.BytesRead, 1, stream.Length * ((2 * bitsPerSample.Length) + 1));
        byte last = (byte)(sameOffset ? 8 : 9);
        Assert.Equal(
            Enumerable.Range(0, stripCount).SelectMany(i => new byte[] { 1, 2, 3, 4, 5, 6, 7, i % 2 == 0 ? (byte)8 : last }),
            Pixels(image).Select(p => p.B));
    }

    [Fact]
    public void Decode_PackBitsStripLongerThanItsRows_ReadsOnlyWhatFillsTheRows()
    {
        // Each strip starts one byte after the one before, so no two are equal, and runs to the end of the file.
        const int stripCount = 15;
        byte[] data = new byte[1_000_000];
        data.AsSpan().Fill(0xFF);
        TiffPage page = TiffPage.Create(4, stripCount, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 1, new[] { data });
        page.Compression = TiffCompression.PackBits;
        page.RepeatStrip(stripCount);
        for (int i = 0; i < stripCount; i++)
        {
            page.StripOffsets[i] += (uint)i;
            page.StripByteCounts[i] -= (uint)i;
        }

        using CountingStream stream = new(BuildTiff(page));
        using Image<L8> image = Image.Load<L8>(Configuration.Default, stream, new TiffDecoder());

        Assert.InRange(stream.BytesRead, 1, stream.Length);
        Assert.All(Pixels(image), p => Assert.Equal(0xFF, p.PackedValue));
    }

    // The runs of no-operation bytes overlap, but no two strips are equal.
    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(0, 1, 1)]
    [InlineData(5000, 3, 1)]
    [InlineData(1, 0, 2)]
    public void Decode_PackBitsStripsThatShareNoOperationBytes_ReadsThemOnce(int offsetStep, int byteCountStep, int runs)
    {
        const int stripCount = 15;
        const int padding = 1_000_000;
        byte[] data = Enumerable.Repeat(PaddedPackBitsStrip(padding).Skip(5), runs).SelectMany(s => s).ToArray();
        int run = data.Length / runs;
        TiffPage page = TiffPage.Create(4, stripCount, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 1, new[] { data });
        page.Compression = TiffCompression.PackBits;
        page.RepeatStrip(stripCount);
        for (int i = 0; i < stripCount; i++)
        {
            int start = i * offsetStep;
            page.StripOffsets[i] = (uint)(start + ((i % runs) * run));

            // With a byte count step, the last strip alone reaches the literal.
            int end = byteCountStep == 0 ? run : run - 5 - ((stripCount - 1 - i) * byteCountStep) + (i == stripCount - 1 ? 5 : 0);
            page.StripByteCounts[i] = (uint)(end - start);
        }

        using CountingStream stream = new(BuildTiff(page));
        using Image<L8> image = Image.Load<L8>(Configuration.Default, stream, new TiffDecoder());

        Assert.InRange(stream.BytesRead, 1, stream.Length * 5);
        for (int i = 0; i < stripCount; i++)
        {
            byte[] expected = byteCountStep == 0 || i == stripCount - 1 ? new byte[] { 5, 6, 7, 8 } : new byte[4];
            Assert.Equal(expected, Pixels(image).Skip(i * 4).Take(4).Select(p => p.PackedValue));
        }
    }

    // The file holds data for one row or none, so the other rows all have the same pixels.
    [Theory]
    [InlineData(TiffPhotometricInterpretation.Rgb, 3, 14, false, 200u)]
    [InlineData(TiffPhotometricInterpretation.Rgb, 3, 14, false, 1u)]
    [InlineData(TiffPhotometricInterpretation.Rgb, 3, 8, true, 200u)]
    [InlineData(TiffPhotometricInterpretation.Rgb, 3, 8, true, 1u)]
    [InlineData(TiffPhotometricInterpretation.BlackIsZero, 1, 1, false, 200u)]
    [InlineData(TiffPhotometricInterpretation.WhiteIsZero, 1, 1, false, 7u)]
    [InlineData(TiffPhotometricInterpretation.YCbCr, 3, 8, false, 200u)]
    [InlineData(TiffPhotometricInterpretation.YCbCr, 3, 8, true, 200u)]
    public void Decode_RowsWithoutData_ConvertsOneOfThem(TiffPhotometricInterpretation photometric, int samples, ushort bits, bool planar, uint rowsPerStrip)
    {
        const int width = 64;
        const int height = 200;
        ushort[] bitsPerSample = Enumerable.Repeat(bits, samples).ToArray();
        byte[] row = Enumerable.Range(0, width * (planar ? 1 : samples) * bits / 8).Select(i => (byte)(i + 1)).ToArray();
        int strips = (int)((height + rowsPerStrip - 1) / rowsPerStrip) * (planar ? samples : 1);
        TiffPage page = TiffPage.Create(width, height, bitsPerSample, photometric, planar, rowsPerStrip, Enumerable.Range(0, strips).Select(i => i == 0 ? row : Array.Empty<byte>()).ToArray());
        page.ExtraEntries.Add((ExifTagValue.YCbCrSubsampling, ExifDataType.Short, new uint[] { 2, 2 }));
        byte[] tiff = BuildTiff(page);
        CountingPixel.Conversions = 0;

        using Image<CountingPixel> image = Decode<CountingPixel>(tiff);

        Assert.InRange(CountingPixel.Conversions, 1, width * 8);
        Rgba32 blank = photometric switch
        {
            TiffPhotometricInterpretation.WhiteIsZero => new Rgba32(255, 255, 255),
            TiffPhotometricInterpretation.YCbCr => new Rgba32(0, 135, 0),
            _ => new Rgba32(0, 0, 0),
        };
        Assert.All(Pixels(image).Skip(width * 8), p => Assert.Equal(blank, p.Value));
    }

    // A literal of 8 samples, split by bytes that do nothing.
    private static byte[] PaddedPackBitsStrip(int padding)
    {
        byte[] strip = new byte[padding + 10];
        strip.AsSpan().Fill(0x80);
        new byte[] { 3, 1, 2, 3, 4 }.CopyTo(strip, 0);
        new byte[] { 3, 5, 6, 7, 8 }.CopyTo(strip, padding + 5);
        return strip;
    }

    // Empty stored blocks, then a stored block of 8 samples.
    private static byte[] PaddedDeflateStrip(int padding)
    {
        using MemoryStream strip = new();
        strip.Write(new byte[] { 0x78, 0x01 });
        for (int i = 0; i < padding / 5; i++)
        {
            strip.Write(new byte[] { 0, 0, 0, 0xFF, 0xFF });
        }

        strip.Write(new byte[] { 1, 8, 0, 0xF7, 0xFF, 1, 2, 3, 4, 5, 6, 7, 8, 0, 0, 0, 0 });
        return strip.ToArray();
    }

    private static byte[] JpegStrip(int width, int height, bool rgb)
    {
        using MemoryStream jpeg = new();
        using Image<Rgb24> source = new(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                source[x, y] = new Rgb24(Sample(x, y, 0), Sample(x, y, 1), Sample(x, y, 2));
            }
        }

        source.SaveAsJpeg(jpeg, new JpegEncoder { ColorType = rgb ? JpegColorType.YCbCrRatio420 : JpegColorType.Luminance });
        return jpeg.ToArray();
    }

    private static byte[] BuildJpegTiff(int width, int height, bool rgb, byte[] strip, bool tables = false)
    {
        TiffPage page = JpegPage(width, height, rgb, strip);
        if (tables)
        {
            // Tables that define nothing. The strip has its own.
            page.ExtraEntries.Add((ExifTagValue.JPEGTables, ExifDataType.Undefined, new uint[] { 0xFF, 0xD8, 0xFF, 0xD9 }));
        }

        return BuildTiff(page);
    }

    private static TiffPage JpegPage(int width, int height, bool rgb, byte[] strip)
    {
        ushort[] bitsPerSample = rgb ? new ushort[] { 8, 8, 8 } : new ushort[] { 8 };
        TiffPhotometricInterpretation photometric = rgb ? TiffPhotometricInterpretation.Rgb : TiffPhotometricInterpretation.BlackIsZero;
        TiffPage page = TiffPage.Create(width, height, bitsPerSample, photometric, false, null, new[] { strip });
        page.Compression = TiffCompression.Jpeg;
        return page;
    }

    private sealed class CountingStream : MemoryStream
    {
        public CountingStream(byte[] buffer)
            : base(buffer, false)
        {
        }

        public long BytesRead { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = base.Read(buffer, offset, count);
            this.BytesRead += read;
            return read;
        }

        public override int Read(Span<byte> destination)
        {
            Span<byte> source = this.ToArray().AsSpan((int)this.Position);
            int read = Math.Min(source.Length, destination.Length);
            source.Slice(0, read).CopyTo(destination);
            this.Position += read;
            this.BytesRead += read;
            return read;
        }
    }

    // Counts the pixels that are converted from samples.
    private struct CountingPixel : IPixel<CountingPixel>
    {
        public static int Conversions { get; set; }

        public Rgba32 Value { get; private set; }

        public PixelOperations<CountingPixel> CreatePixelOperations() => new();

        public void FromScaledVector4(Vector4 vector) => this.Set(new Rgba32(vector));

        public Vector4 ToScaledVector4() => this.Value.ToScaledVector4();

        public void FromVector4(Vector4 vector) => this.Set(new Rgba32(vector));

        public Vector4 ToVector4() => this.Value.ToVector4();

        public void FromArgb32(Argb32 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void FromBgra5551(Bgra5551 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void FromBgr24(Bgr24 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void FromBgra32(Bgra32 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void FromAbgr32(Abgr32 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void FromL8(L8 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void FromL16(L16 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void FromLa16(La16 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void FromLa32(La32 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void FromRgb24(Rgb24 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void FromRgba32(Rgba32 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void FromRgb48(Rgb48 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void FromRgba64(Rgba64 source) => this.Set(new Rgba32(source.ToScaledVector4()));

        public void ToRgba32(ref Rgba32 dest) => dest = this.Value;

        public bool Equals(CountingPixel other) => this.Value.Equals(other.Value);

        private void Set(Rgba32 value)
        {
            Conversions++;
            this.Value = value;
        }
    }
}
