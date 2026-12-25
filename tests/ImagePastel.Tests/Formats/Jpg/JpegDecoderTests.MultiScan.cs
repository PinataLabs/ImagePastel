// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

// ReSharper disable InconsistentNaming
namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// Tests for frames that code their components in several scans, in every grouping and order (#460).
/// </summary>
[Trait("Format", "Jpg")]
public partial class JpegDecoderTests
{
    // Odd in blocks both ways, so an interleaved scan codes padding blocks that a scan of one component does not.
    private const int MultiScanWidth = 37;
    private const int MultiScanHeight = 45;

    public enum MultiScanFrame
    {
        YCbCr444,
        YCbCr422,
        YCbCr420,
        Cmyk,
        Ycck,
    }

    // Scans are separated by a space. Each digit is the index of a component.
    private static readonly string[] ThreeComponentScans =
    {
        "0 12", "12 0", "01 2", "2 01", "02 1", "1 02", "0 1 2", "0 2 1", "1 0 2", "1 2 0", "2 0 1", "2 1 0",

        // A component coded again, which djpeg decodes too.
        "0 12 0", "0 12 12", "0 1 2 1", "0 12 012",
    };

    private static readonly string[] FourComponentScans =
    {
        "0 123", "123 0", "012 3", "3 012", "01 23", "23 01", "02 13", "0 12 3", "3 12 0", "0 1 2 3", "3 2 1 0",
    };

    public static TheoryData<MultiScanFrame, string, int, bool> MultiScanData { get; } = BuildMultiScanData();

    public static TheoryData<MultiScanFrame, bool, string, string, string> RedefinedTableData { get; } = new()
    {
        { MultiScanFrame.YCbCr420, false, "000", "q02 0 q05 1 q08 2", "258" },
        { MultiScanFrame.YCbCr444, false, "000", "q02 2 q05 1 q08 0", "852" },

        // Partly interleaved, with the two components of a scan on one table.
        { MultiScanFrame.YCbCr422, false, "000", "q02 0 q05 12", "255" },
        { MultiScanFrame.YCbCr420, false, "001", "q02 q15 01 q08 q18 2", "228" },

        // Components in different scans on one table, which changes for the third.
        { MultiScanFrame.YCbCr444, false, "000", "q02 0 1 q08 2", "228" },

        // Redefined before the first scan of any component that uses it, and after the last scan.
        { MultiScanFrame.YCbCr420, false, "011", "q09 q02 q19 0 q15 12 q09 q19", "255" },

        // Four components.
        { MultiScanFrame.Cmyk, false, "0000", "q02 0 q05 12 q08 3", "2558" },
        { MultiScanFrame.Ycck, false, "0101", "q02 q15 01 q08 q13 23", "2583" },

        // Each component completes its scans before its table changes.
        { MultiScanFrame.YCbCr420, true, "000", "q02 0 0a q05 1 1a q08 2 2a", "258" },
        { MultiScanFrame.YCbCr420, true, "011", "q02 q15 012 0a q09 1a 2a q19", "255" },
    };

    [Theory]
    [MemberData(nameof(MultiScanData))]
    public void Decode_ComponentsInSeveralScans_GivesThePixelsOfOneScan(MultiScanFrame frame, string scans, int restartInterval, bool progressive)
    {
        byte[] oneScan = BuildMultiScanJpeg(frame, frame >= MultiScanFrame.Cmyk ? "0123" : "012");
        byte[] severalScans = BuildMultiScanJpeg(frame, scans, restartInterval, progressive);

        AssertSamePixels<Rgba32>(oneScan, severalScans);
        AssertSamePixels<Rgba64>(oneScan, severalScans);
        Assert.True(DecodeRawSamples(oneScan).AsSpan().SequenceEqual(DecodeRawSamples(severalScans)), "The raw samples differ.");
    }

    [Theory]
    [InlineData("0 123", 0)]
    [InlineData("01 23", 0)]
    [InlineData("01 23", 7)]
    [InlineData("0 1 2 3", 0)]
    public void Decode_LastScanMissing_LeavesItsComponentsAtMidGrey(string scans, int restartInterval)
    {
        // The raw samples of a CMYK frame are the stored components. djpeg gives 128 for a component no scan codes too.
        string presentScans = scans[..scans.LastIndexOf(' ')];
        byte[] expected = DecodeRawSamples(BuildMultiScanJpeg(MultiScanFrame.Cmyk, "0123"));
        byte[] actual = DecodeRawSamples(BuildMultiScanJpeg(MultiScanFrame.Cmyk, presentScans, restartInterval));

        for (int i = 0; i < expected.Length; i++)
        {
            bool present = presentScans.Contains((char)('0' + (i % 4)));
            Assert.Equal(present ? expected[i] : 128, actual[i]);
        }
    }

    [Theory]
    [InlineData("0 123")]
    [InlineData("01 23")]
    public void Decode_LastScanTruncated_KeepsWhatWasDecoded(string scans)
    {
        byte[] complete = BuildMultiScanJpeg(MultiScanFrame.Cmyk, scans);
        int lastScanLength = complete.Length - BuildMultiScanJpeg(MultiScanFrame.Cmyk, scans[..scans.LastIndexOf(' ')]).Length;
        byte[] truncated = complete[..^(lastScanLength / 2)];

        byte[] expected = DecodeRawSamples(BuildMultiScanJpeg(MultiScanFrame.Cmyk, "0123"));
        byte[] actual = DecodeRawSamples(truncated);

        // Two of the six block rows lie well before the cut.
        int intactSamples = 16 * MultiScanWidth * 4;
        Assert.True(expected.AsSpan(0, intactSamples).SequenceEqual(actual.AsSpan(0, intactSamples)), "The rows before the cut differ.");

        for (int i = 0; i < expected.Length; i++)
        {
            if (!scans[scans.LastIndexOf(' ')..].Contains((char)('0' + (i % 4))))
            {
                Assert.Equal(expected[i], actual[i]);
            }
        }
    }

    /// <summary>
    /// ITU T.81 B.2.2 (Tqi) lets a table change once all scans of the components that use it are complete, so each
    /// component keeps the table that was installed when its first scan started (#470).
    /// </summary>
    [Theory]
    [MemberData(nameof(RedefinedTableData))]
    public void Decode_QuantizationTableRedefinedBetweenScans_UsesTheTableOfTheFirstScan(MultiScanFrame frame, bool progressive, string tableIds, string script, string quantizers)
    {
        // The expected file gives each component a table of its own, all of them in front of the only scan.
        string components = "0123"[..quantizers.Length];
        string tables = string.Concat(quantizers.Select((q, c) => $"q{c}{q} "));
        byte[] expected = BuildMultiScanJpeg(frame, tables + components, tableIds: components);
        byte[] actual = BuildMultiScanJpeg(frame, script, progressive: progressive, tableIds: tableIds);

        AssertSamePixels<Rgba32>(expected, actual);
        Assert.True(DecodeRawSamples(expected).AsSpan().SequenceEqual(DecodeRawSamples(actual)), "The raw samples differ.");
    }

    // Not valid, and djpeg rejects such a file, but it has always loaded with the table that arrives late.
    [Theory]
    [InlineData(false, "0 q05 1 2")]
    [InlineData(false, "0 1 2 q05")]
    [InlineData(false, "0 12 q05")]
    [InlineData(true, "012 0a q05 1a 2a")]
    [InlineData(true, "012 0a 1a 2a q05")]
    public void Decode_QuantizationTableDefinedAfterTheFirstScan_IsStillApplied(bool progressive, string script)
    {
        byte[] expected = BuildMultiScanJpeg(MultiScanFrame.YCbCr420, "q05 012", tableIds: "000");
        byte[] actual = BuildMultiScanJpeg(MultiScanFrame.YCbCr420, script, progressive: progressive, tableIds: "000");

        AssertSamePixels<Rgba32>(expected, actual);
    }

    [Theory]
    [InlineData("000", "q02 0 q09 1 2")]
    [InlineData("011", "q02 q15 0 12 q09 q19")]
    [InlineData("011", "q02 q15 012 q09 q19")]
    public void Decode_QuantizationTableRedefinedAfterUse_KeepsTheQualityOfTheUsedTable(string tableIds, string script)
    {
        byte[] data = BuildMultiScanJpeg(MultiScanFrame.YCbCr444, script, tableIds: tableIds);

        using Image image = Image.Load(data);
        Assert.Equal(Image.Identify(data).Metadata.GetJpegMetadata().Quality, image.Metadata.GetJpegMetadata().Quality);
    }

    private static byte[] DecodeRawSamples(byte[] data)
        => JpegRawDecoder.Decode(data, cancellationToken: TestContext.Current.CancellationToken).Samples.ToArray();

    private static TheoryData<MultiScanFrame, string, int, bool> BuildMultiScanData()
    {
        TheoryData<MultiScanFrame, string, int, bool> data = new();
        foreach (MultiScanFrame frame in Enum.GetValues<MultiScanFrame>())
        {
            foreach (string scans in frame >= MultiScanFrame.Cmyk ? FourComponentScans : ThreeComponentScans)
            {
                // With an interval of 7, scans end inside a restart interval.
                data.Add(frame, scans, 0, false);
                data.Add(frame, scans, 7, false);
                data.Add(frame, scans, 7, true);
            }
        }

        return data;
    }

    /// <summary>
    /// Writes a JPEG whose blocks hold a DC and one AC coefficient that depend only on the component and the block
    /// position, so files that differ only in <paramref name="scans"/> hold the same image.
    /// </summary>
    /// <remarks>
    /// With <paramref name="tableIds"/>, one digit per component, <paramref name="scans"/> also places the
    /// quantization tables: "q15" sets every value of table 1 to 5. A progressive file then lists its AC scans too, as
    /// "0a" for component 0. Without it, one table is in front of the frame header.
    /// </remarks>
    internal static byte[] BuildMultiScanJpeg(MultiScanFrame frame, string scans, int restartInterval = 0, bool progressive = false, string tableIds = null)
    {
        int count = frame >= MultiScanFrame.Cmyk ? 4 : 3;
        int maxH = frame is MultiScanFrame.YCbCr422 or MultiScanFrame.YCbCr420 ? 2 : 1;
        int maxV = frame is MultiScanFrame.YCbCr420 ? 2 : 1;
        (int H, int V)[] sampling = Enumerable.Range(0, count).Select(c => c == 0 ? (maxH, maxV) : (1, 1)).ToArray();

        using var ms = new MemoryStream();
        ms.Write(new byte[] { 0xFF, JpegConstants.Markers.SOI });
        if (count == 4)
        {
            byte transform = frame == MultiScanFrame.Ycck ? JpegConstants.Adobe.ColorTransformYcck : JpegConstants.Adobe.ColorTransformUnknown;
            WriteSegment(ms, JpegConstants.Markers.APP14, new byte[] { (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', 0, 100, 0, 0, 0, 0, transform });
        }

        if (tableIds is null)
        {
            WriteQuantizationTable(ms, 0, 8);
        }

        byte[] sof = { 8, 0, MultiScanHeight, 0, MultiScanWidth, (byte)count };
        for (int c = 0; c < count; c++)
        {
            sof = Concat(sof, new byte[] { (byte)(c + 1), c == 0 ? (byte)((maxH << 4) | maxV) : (byte)0x11, (byte)(tableIds is null ? 0 : tableIds[c] - '0') });
        }

        WriteSegment(ms, progressive ? JpegConstants.Markers.SOF2 : JpegConstants.Markers.SOF0, sof);

        // Each table has the symbols 0 to 8 as 4-bit codes of the same value: the DC categories, and for AC the end
        // of block and the sizes of a coefficient that follows no zeros.
        foreach (byte tableId in new byte[] { 0x00, 0x10 })
        {
            WriteSegment(ms, JpegConstants.Markers.DHT, new byte[] { tableId, 0, 0, 0, 9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 });
        }

        WriteSegment(ms, JpegConstants.Markers.DRI, new byte[] { 0, (byte)restartInterval });

        foreach (string scan in scans.Split(' '))
        {
            if (scan[0] == 'q')
            {
                WriteQuantizationTable(ms, (byte)(scan[1] - '0'), (byte)(scan[2] - '0'));
                continue;
            }

            bool acScan = scan[^1] == 'a';
            WriteScan(ms, scan.TrimEnd('a'), sampling, MultiScanWidth, MultiScanHeight, restartInterval, dc: !acScan, ac: acScan || !progressive);
        }

        for (int c = 0; progressive && tableIds is null && c < count; c++)
        {
            WriteScan(ms, c.ToString(), sampling, MultiScanWidth, MultiScanHeight, restartInterval, dc: false, ac: true);
        }

        ms.Write(new byte[] { 0xFF, JpegConstants.Markers.EOI });
        return ms.ToArray();
    }

    /// <summary>
    /// Writes a scan of the components that the digits of <paramref name="scan"/> index. A block holds its DC
    /// coefficient when <paramref name="dc"/> is set, and when <paramref name="ac"/> is set the first
    /// <paramref name="acCount"/> AC coefficients and an end of block.
    /// </summary>
    private static void WriteScan(MemoryStream ms, string scan, (int H, int V)[] sampling, int width, int height, int restartInterval, bool dc, bool ac, int acCount = 1)
    {
        int[] components = scan.Select(c => c - '0').ToArray();
        byte[] header = { (byte)components.Length };
        foreach (int c in components)
        {
            header = Concat(header, new byte[] { (byte)(c + 1), 0 });
        }

        WriteSegment(ms, JpegConstants.Markers.SOS, Concat(header, new byte[] { dc ? (byte)0 : (byte)1, ac ? (byte)63 : (byte)0, 0 }));

        // The MCU of a scan of one component is one block, whatever its sampling factors (ITU T.81 A.2.2).
        bool interleaved = components.Length > 1;
        int maxH = sampling.Max(s => s.H);
        int maxV = sampling.Max(s => s.V);
        (int H, int V) only = sampling[components[0]];
        int mcusPerLine = interleaved ? DivideCeil(width, 8 * maxH) : DivideCeil(DivideCeil(width * only.H, maxH), 8);
        int mcusPerColumn = interleaved ? DivideCeil(height, 8 * maxV) : DivideCeil(DivideCeil(height * only.V, maxV), 8);

        int[] predictors = new int[4];
        ulong bits = 0;
        int bitCount = 0;

        void Put(int value, int length)
        {
            for (int i = length - 1; i >= 0; i--)
            {
                bits = (bits << 1) | (uint)((value >> i) & 1);
                if (++bitCount == 8)
                {
                    ms.WriteByte((byte)bits);
                    if ((byte)bits == 0xFF)
                    {
                        ms.WriteByte(0);
                    }

                    bits = 0;
                    bitCount = 0;
                }
            }
        }

        void PutCoefficient(int value)
        {
            int size = value == 0 ? 0 : (int)Math.Log2(Math.Abs(value)) + 1;
            Put(size, 4);
            Put(value < 0 ? value + (1 << size) - 1 : value, size);
        }

        void PutBlock(int c, int column, int row)
        {
            if (dc)
            {
                int value = BlockDc(c, column, row);
                PutCoefficient(value - predictors[c]);
                predictors[c] = value;
            }

            if (ac)
            {
                // The first coefficient changes the samples along a row of the block, the second along a column.
                if (acCount > 0)
                {
                    PutCoefficient(1 + ((column + (row * 3) + c) % 30));
                }

                if (acCount > 1)
                {
                    int value = 1 + (((column * 5) + row + (c * 7)) % 23);
                    PutCoefficient((column + row) % 2 == 0 ? value : -value);
                }

                Put(0, 4);
            }
        }

        for (int mcu = 0; mcu < mcusPerLine * mcusPerColumn; mcu++)
        {
            if (restartInterval > 0 && mcu > 0 && mcu % restartInterval == 0)
            {
                PadToByte();
                ms.Write(new byte[] { 0xFF, (byte)(JpegConstants.Markers.RST0 + (((mcu / restartInterval) - 1) % 8)) });
                Array.Clear(predictors);
            }

            int mcuColumn = mcu % mcusPerLine;
            int mcuRow = mcu / mcusPerLine;
            foreach (int c in components)
            {
                int h = interleaved ? sampling[c].H : 1;
                int v = interleaved ? sampling[c].V : 1;
                for (int i = 0; i < h * v; i++)
                {
                    PutBlock(c, (mcuColumn * h) + (i % h), (mcuRow * v) + (i / h));
                }
            }
        }

        PadToByte();

        void PadToByte()
        {
            while (bitCount != 0)
            {
                Put(1, 1);
            }
        }
    }

    private static int BlockDc(int c, int column, int row) => (((column * 37) + (row * 59) + (c * 83)) % 201) - 100;

    private static int DivideCeil(int value, int divisor) => (value + divisor - 1) / divisor;

    private static void WriteQuantizationTable(MemoryStream ms, byte id, byte value)
        => WriteSegment(ms, JpegConstants.Markers.DQT, Concat(new byte[] { id }, Enumerable.Repeat(value, 64).ToArray()));

    private static void WriteSegment(MemoryStream ms, byte marker, byte[] content)
    {
        int length = content.Length + 2;
        ms.Write(new byte[] { 0xFF, marker, (byte)(length >> 8), (byte)length });
        ms.Write(content);
    }
}
