// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

// ReSharper disable InconsistentNaming
namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// Tests for scans whose entropy-coded data ends before the scan covers the frame.
/// </summary>
[Trait("Format", "Jpg")]
public partial class JpegDecoderTests
{
    private const int ShortScanWidth = 200;
    private const int ShortScanHeight = 320;

    // The MCUs of a frame whose components all have the sampling factors 1x1.
    private const int ShortScanMcusPerLine = ShortScanWidth / 8;
    private const int ShortScanMcus = ShortScanMcusPerLine * (ShortScanHeight / 8);

    // Edits the entropy-coded data of a scan.
    private delegate byte[] ScanEdit(int scanIndex, byte[] data);

    // The scans, whether luma has the sampling factors 2x2, and whether the frame is progressive.
    public static TheoryData<string, bool, bool> ShortScanFrames { get; } = new()
    {
        { "0", false, false },
        { "012", false, false },
        { "012", true, false },
        { "0 1 2", false, false },
        { "0 1 2", true, false },
        { "01 2", true, false },
        { "0", false, true },
        { "012", false, true },
        { "012", true, true },
    };

    [Theory]
    [MemberData(nameof(ShortScanFrames))]
    public void Decode_LastScanEndsEarly_BytesAfterEndOfImageChangeNothing(string scans, bool subsampled, bool progressive)
    {
        int lastScan = CountScans(scans, progressive) - 1;
        byte[] data = BuildShortScanJpeg(scans, subsampled, progressive, 0, (i, scan) => i == lastScan ? scan[..(scan.Length / 4)] : scan);
        byte[] withTrailingBytes = Concat(data, new byte[64]);

        AssertSamePixels<Rgba32>(data, withTrailingBytes);
        Assert.True(DecodeRawSamples(data).AsSpan().SequenceEqual(DecodeRawSamples(withTrailingBytes)), "The raw samples differ.");
    }

    [Theory]
    [InlineData("0 1 2", false, 0)]
    [InlineData("0 12", false, 0)]
    [InlineData("0 1 2", false, 1)]
    [InlineData("01 2", false, 0)]
    [InlineData("0", true, null)]
    [InlineData("012", true, null)]
    [InlineData("0 1 2", true, null)]
    public void Decode_ScanEndsEarlyBeforeAnother_LeavesItsLastBlocksAtMidGrey(string scans, bool progressive, int? onlyShortScan)
    {
        byte[] expected = DecodeRawSamples(BuildShortScanJpeg(scans, false, progressive, 0, (_, scan) => scan));
        byte[] actual = DecodeRawSamples(BuildShortScanJpeg(
            scans,
            false,
            progressive,
            0,
            (i, scan) => onlyShortScan is null || i == onlyShortScan ? scan[..(scan.Length / 4)] : scan));

        string shortComponents = onlyShortScan is int index ? scans.Split(' ')[index] : scans;
        int componentCount = scans.Contains('2') ? 3 : 1;
        int lastRow = expected.Length - (ShortScanWidth * componentCount);
        for (int i = lastRow; i < expected.Length; i++)
        {
            Assert.Equal(shortComponents.Contains((char)('0' + (i % componentCount))) ? 128 : expected[i], actual[i]);
        }
    }

    public static TheoryData<string, bool, byte[]> ShortIntervalData { get; } = BuildShortIntervalData();

    [Theory]
    [MemberData(nameof(ShortIntervalData))]
    public void Decode_RestartIntervalEndsEarly_RecoversEveryOtherInterval(string scans, bool progressive, byte[] strayBytes)
    {
        const int interval = 200;
        const int shortInterval = 2;

        // What is left of the interval, and the bits that the decoder reads in place of the missing ones, cover fewer blocks than this.
        const int firstMissingMcu = (shortInterval * interval) + 120;

        byte[] expected = DecodeRawSamples(BuildShortScanJpeg(scans, false, progressive, interval, (_, scan) => scan));
        byte[] actual = DecodeRawSamples(BuildShortScanJpeg(
            scans,
            false,
            progressive,
            interval,
            (_, scan) => EditIntervals(scan, (i, data) => i == shortInterval ? Concat(data[..5], strayBytes) : data)));

        int componentCount = scans.Contains('2') ? 3 : 1;
        for (int mcu = 0; mcu < ShortScanMcus; mcu++)
        {
            if (mcu / interval != shortInterval)
            {
                Assert.True(McuSamples(expected, mcu, componentCount).SequenceEqual(McuSamples(actual, mcu, componentCount)), $"MCU {mcu} differs.");
            }
            else if (mcu >= firstMissingMcu)
            {
                Assert.All(McuSamples(actual, mcu, componentCount), sample => Assert.Equal(128, sample));
            }
        }
    }

    [Theory]
    [MemberData(nameof(UnresumableScanData))]
    public void Decode_NoRestartMarkerFollowsTheData_LeavesTheRowsAfterItUnread(string scans, int interval, byte[] bytesAfterData)
    {
        // Two intervals of real data, or a few MCUs of it when the interval is longer than that.
        byte[] jpeg = BuildShortScanJpeg(
            scans,
            false,
            false,
            interval,
            (_, scan) => Concat(interval is > 0 and < 100 ? JoinIntervals(SplitIntervals(scan).Take(2)) : scan[..40], bytesAfterData));

        // The end of the file must not be what stops the decoder.
        byte[] data = Concat(jpeg, new byte[64]);

        using Image<Rgba32> image = Image.Load<Rgba32>(data);

        // Rows that no scan reached keep the cleared pixels of a new image, as they do when the file ends there.
        Assert.Equal(byte.MaxValue, image[0, 0].A);
        for (int y = 24; y < image.Height; y++)
        {
            Assert.Equal(default, image[0, y]);
            Assert.Equal(default, image[image.Width - 1, y]);
        }
    }

    public static TheoryData<string, int, byte[]> UnresumableScanData { get; } = BuildUnresumableScanData();

    [Theory]
    [InlineData("0", false, 0)]
    [InlineData("012", false, 0)]
    [InlineData("0 1 2", false, 0)]
    [InlineData("0", true, 0)]
    [InlineData("012", true, 0)]
    [InlineData("0", false, 7)]
    [InlineData("012", false, 7)]
    [InlineData("0 1 2", false, 7)]
    [InlineData("0", true, 7)]
    [InlineData("012", true, 7)]
    [InlineData("012", true, 1000)]
    public void Decode_LastByteOfTheDataIsMissing_KeepsTheOtherBlocks(string scans, bool progressive, int interval)
    {
        byte[] expected = DecodeRawSamples(BuildShortScanJpeg(scans, false, progressive, interval, (_, scan) => scan));
        byte[] actual = DecodeRawSamples(Concat(
            BuildShortScanJpeg(scans, false, progressive, interval, (_, scan) => EditIntervals(scan, (_, data) => data[..^1])),
            new byte[64]));

        // A block takes at least 4 bits, so the missing byte belongs to the last three blocks of an interval at most.
        int componentCount = scans.Contains('2') ? 3 : 1;
        int mcusPerInterval = interval == 0 ? ShortScanMcus : interval;
        for (int mcu = 0; mcu < ShortScanMcus; mcu++)
        {
            int intervalEnd = Math.Min(((mcu / mcusPerInterval) + 1) * mcusPerInterval, ShortScanMcus);
            if (mcu < intervalEnd - 3)
            {
                Assert.True(McuSamples(expected, mcu, componentCount).SequenceEqual(McuSamples(actual, mcu, componentCount)), $"MCU {mcu} differs.");
            }
        }
    }

    private static TheoryData<string, bool, byte[]> BuildShortIntervalData()
    {
        TheoryData<string, bool, byte[]> data = new();
        foreach ((string scans, bool progressive) in new[] { ("0", false), ("012", false), ("0 1 2", false), ("0", true), ("012", true) })
        {
            // The interval stops at the next restart marker, or at a marker with a reserved code and data that no longer counts.
            data.Add(scans, progressive, Array.Empty<byte>());
            data.Add(scans, progressive, new byte[] { 0xFF, 0x1C, 0x12, 0x34, 0x56 });
        }

        return data;
    }

    private static TheoryData<string, int, byte[]> BuildUnresumableScanData()
    {
        TheoryData<string, int, byte[]> data = new();
        foreach (string scans in new[] { "0", "012" })
        {
            foreach (int interval in new[] { 0, 1, 7, ushort.MaxValue })
            {
                data.Add(scans, interval, new byte[] { 0xFF, JpegConstants.Markers.EOI });
                data.Add(scans, interval, new byte[] { 0xFF, 0x1C, 0x12, 0x34 });
            }
        }

        return data;
    }

    private static int CountScans(string scans, bool progressive)
        => scans.Split(' ').Length + (progressive ? (scans.Contains('2') ? 3 : 1) : 0);

    /// <summary>
    /// Writes a JPEG with the blocks of <see cref="WriteScan"/>, and passes the entropy-coded data of every scan through
    /// <paramref name="edit"/>. A progressive frame gets one more scan per component, for the AC coefficients.
    /// </summary>
    private static byte[] BuildShortScanJpeg(string scans, bool subsampled, bool progressive, int restartInterval, ScanEdit edit)
    {
        int componentCount = scans.Contains('2') ? 3 : 1;
        (int H, int V)[] sampling = Enumerable.Range(0, componentCount).Select(c => c == 0 && subsampled ? (2, 2) : (1, 1)).ToArray();

        using var ms = new MemoryStream();
        ms.Write(new byte[] { 0xFF, JpegConstants.Markers.SOI });

        // Without a color transform, the raw samples of a component depend on no other component.
        WriteSegment(ms, JpegConstants.Markers.APP14, new byte[] { (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', 0, 100, 0, 0, 0, 0, JpegConstants.Adobe.ColorTransformUnknown });
        WriteSegment(ms, JpegConstants.Markers.DQT, Enumerable.Repeat((byte)8, 65).Select((b, i) => i == 0 ? (byte)0 : b).ToArray());

        byte[] sof = { 8, ShortScanHeight >> 8, ShortScanHeight & 0xFF, 0, ShortScanWidth, (byte)componentCount };
        for (int c = 0; c < componentCount; c++)
        {
            sof = Concat(sof, new byte[] { (byte)(c + 1), (byte)((sampling[c].H << 4) | sampling[c].V), 0 });
        }

        WriteSegment(ms, progressive ? JpegConstants.Markers.SOF2 : JpegConstants.Markers.SOF0, sof);

        // The tables of BuildMultiScanJpeg: the symbols 0 to 8 as 4-bit codes of the same value.
        foreach (byte tableId in new byte[] { 0x00, 0x10 })
        {
            WriteSegment(ms, JpegConstants.Markers.DHT, new byte[] { tableId, 0, 0, 0, 9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 });
        }

        WriteSegment(ms, JpegConstants.Markers.DRI, new byte[] { (byte)(restartInterval >> 8), (byte)restartInterval });

        int scanIndex = 0;
        foreach (string scan in scans.Split(' '))
        {
            AddScan(scan, dc: true, ac: !progressive);
        }

        for (int c = 0; progressive && c < componentCount; c++)
        {
            AddScan(c.ToString(), dc: false, ac: true);
        }

        ms.Write(new byte[] { 0xFF, JpegConstants.Markers.EOI });
        return ms.ToArray();

        void AddScan(string scan, bool dc, bool ac)
        {
            using var scanStream = new MemoryStream();
            WriteScan(scanStream, scan, sampling, ShortScanWidth, ShortScanHeight, restartInterval, dc, ac);
            byte[] bytes = scanStream.ToArray();
            int headerLength = SegmentEnd(bytes, 0);
            ms.Write(bytes.AsSpan(0, headerLength));
            ms.Write(edit(scanIndex++, bytes[headerLength..]));
        }
    }

    private static byte[] EditIntervals(byte[] scan, ScanEdit edit)
        => JoinIntervals(SplitIntervals(scan).Select((data, i) => edit(i, data)));

    // Splits the data of a scan into its restart intervals, without the markers between them.
    private static List<byte[]> SplitIntervals(byte[] scan)
    {
        List<byte[]> intervals = new();
        int start = 0;
        for (int i = 0; i + 1 < scan.Length; i++)
        {
            if (scan[i] == JpegConstants.Markers.XFF && scan[i + 1] is >= JpegConstants.Markers.RST0 and <= JpegConstants.Markers.RST7)
            {
                intervals.Add(scan[start..i]);
                start = i + 2;
            }
        }

        intervals.Add(scan[start..]);
        return intervals;
    }

    private static byte[] JoinIntervals(IEnumerable<byte[]> intervals)
    {
        using var ms = new MemoryStream();
        int index = 0;
        foreach (byte[] interval in intervals)
        {
            if (index > 0)
            {
                ms.Write(new byte[] { 0xFF, (byte)(JpegConstants.Markers.RST0 + ((index - 1) % 8)) });
            }

            ms.Write(interval);
            index++;
        }

        return ms.ToArray();
    }

    // The samples of one MCU of a frame whose components all have the sampling factors 1x1.
    private static byte[] McuSamples(byte[] samples, int mcu, int componentCount)
    {
        int rowLength = 8 * componentCount;
        byte[] result = new byte[8 * rowLength];
        int offset = ((mcu / ShortScanMcusPerLine) * 8 * ShortScanWidth * componentCount) + ((mcu % ShortScanMcusPerLine) * rowLength);
        for (int y = 0; y < 8; y++)
        {
            samples.AsSpan(offset + (y * ShortScanWidth * componentCount), rowLength).CopyTo(result.AsSpan(y * rowLength));
        }

        return result;
    }
}
