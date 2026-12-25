// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg.Components;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// Tests for frames with many scans that are a few bytes long. Such a scan must not cost a pass over the frame.
/// </summary>
[Trait("Format", "Jpg")]
public class ManyScansJpegTests
{
    private const int Side = 2000;
    private const int FrameBlocks = (Side / 8) * (Side / 8);
    private const int RepeatedScans = 100;

    // The most blocks that the bits read in place of missing data can cover in one restart interval.
    private const int MaxVisitsPastData = 250;

    private const int MaxRestartInterval = ushort.MaxValue;

    // A table that no DHT segment defines. The decoder reads nothing for its symbols.
    private const byte UndefinedTable = 1;

    public enum ScanKind
    {
        FirstDC,
        FirstAC,
        RefinedDC,
        RefinedAC,
        RefinedLastAC,
        Sequential,
    }

    [Theory]
    [InlineData(ScanKind.FirstAC)]
    [InlineData(ScanKind.RefinedAC)]
    [InlineData(ScanKind.RefinedLastAC)]
    public void EndOfBandRunsOverTheFrame_DoNotVisitBlocksWithoutCoefficientsInTheBand(ScanKind kind)
    {
        // For the last band, every block has the first AC coefficient. A refinement scan can then read each block once
        // to find that the band is empty, but the scans after it cannot.
        bool firstCoefficient = kind == ScanKind.RefinedLastAC;
        byte[] scan = Concat(ScanHeader(kind, 0), EndOfBandRuns(FrameBlocks));

        long visits = CountVisits(BuildJpeg(progressive: true, 0, firstCoefficient, scan));

        Assert.InRange(visits, FrameBlocks, ((firstCoefficient ? 3 : 1) * (FrameBlocks + MaxVisitsPastData)) + (RepeatedScans * 20));
    }

    [Theory]
    [InlineData(ScanKind.FirstDC)]
    [InlineData(ScanKind.FirstAC)]
    [InlineData(ScanKind.RefinedDC)]
    [InlineData(ScanKind.RefinedAC)]
    [InlineData(ScanKind.Sequential)]
    public void RestartIntervalsWithoutData_DoNotVisitTheirBlocks(ScanKind kind)
    {
        // The frame has fewer blocks than one interval, so the restart marker only shows that the scan could go on.
        byte[] scan = Concat(ScanHeader(kind, 0), new byte[] { 0xFF, JpegConstants.Markers.RST0 });

        long visits = CountVisits(BuildJpeg(kind != ScanKind.Sequential, MaxRestartInterval, false, scan));

        Assert.InRange(visits, 1, FrameBlocks + ((RepeatedScans + 1) * MaxVisitsPastData));
    }

    [Theory]
    [InlineData(ScanKind.FirstDC, 0)]
    [InlineData(ScanKind.FirstAC, 0)]
    [InlineData(ScanKind.RefinedAC, 0)]
    [InlineData(ScanKind.Sequential, 0)]
    [InlineData(ScanKind.FirstDC, 1)]
    [InlineData(ScanKind.FirstAC, 1)]
    [InlineData(ScanKind.RefinedAC, 1)]
    [InlineData(ScanKind.Sequential, 1)]
    public void ScansWithoutHuffmanTables_DoNotVisitTheFrameEachTime(ScanKind kind, int restartInterval)
    {
        long visits = CountVisits(BuildJpeg(kind != ScanKind.Sequential, restartInterval, false, ScanHeader(kind, UndefinedTable)));

        // The first scan of the frame visits the blocks, a scan that changes them can, and so can the last one, which
        // the end of the file can stop early.
        Assert.InRange(visits, 0, 3 * FrameBlocks);
    }

    [Fact]
    public void RestartMarkersInAScanWithoutTables_DoNotRepeatTheSearchForItsBlocks()
    {
        // Only the last block has an AC coefficient, so the scan passes over every other interval of one block. The
        // refinement before it finds that the blocks which start an end-of-band run have none.
        byte[] refinement = ScanHeader(ScanKind.RefinedAC, UndefinedTable);
        byte[] lastBlock = Concat(Concat(ScanHeader(ScanKind.FirstAC, 0), LastBlockCoefficient()), refinement);
        byte[] restarts = Enumerable.Range(0, FrameBlocks - 1)
            .SelectMany(i => new byte[] { 0xFF, (byte)(JpegConstants.Markers.RST0 + (i % 8)) })
            .ToArray();
        byte[] scan = Concat(refinement, restarts);
        byte[] oneBlockIntervals = { 0xFF, JpegConstants.Markers.DRI, 0, 4, 0, 1 };

        // The end of the file must not be what stops the scan.
        byte[] jpeg = Concat(BuildFrame(true, 0, false, Concat(lastBlock, Concat(oneBlockIntervals, scan))), new byte[64]);

        Parse(jpeg, (scanDecoder, _) =>
        {
            // The first two AC scans visit the last block and the two that start a run, and the last scan only the last block.
            Assert.Equal(FrameBlocks + 3 + 3 + 1, scanDecoder.BlockVisits);
            Assert.InRange(scanDecoder.MasksRead, 1, FrameBlocks);
        });
    }

    [Theory]
    [InlineData(ScanKind.FirstDC)]
    [InlineData(ScanKind.RefinedAC)]
    [InlineData(ScanKind.Sequential)]
    public void ScansWithoutHuffmanTables_ReadFewMasksOfTheFrameEachTime(ScanKind kind)
    {
        // The scans together can read the masks of the frame a few times, to clear the blocks and to find out that they
        // are clear. Apart from that a scan of 10 bytes reads far fewer than the 977 masks of the groups of 64 blocks.
        const int scans = 2000;
        const int masksPerScan = 40;
        const int masksOnce = 6 * FrameBlocks;
        byte[] repeated = Enumerable.Repeat(ScanHeader(kind, UndefinedTable), scans).SelectMany(scan => scan).ToArray();
        byte[] lastBlock = kind == ScanKind.RefinedAC ? Concat(ScanHeader(ScanKind.FirstAC, 0), LastBlockCoefficient()) : Array.Empty<byte>();

        Parse(
            BuildFrame(kind != ScanKind.Sequential, 0, false, Concat(lastBlock, repeated)),
            (scanDecoder, _) => Assert.InRange(scanDecoder.MasksRead, 1, masksOnce + (scans * masksPerScan)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void RefinementRunOverSparseCoefficients_RefinesEachOfThem(int restartInterval)
    {
        // Coefficient 1 of every 100th block, first as 2 and then refined to 3 inside end-of-band runs. The first scan
        // has a value of 1 bit in those blocks and an end of band in the others.
        const int distance = 100;
        int interval = restartInterval == 0 ? FrameBlocks : restartInterval;
        var firstScan = new List<byte>(ScanHeader(ScanKind.FirstAC, 0));
        firstScan[^1] = 1;
        var refinement = new List<byte>(ScanHeader(ScanKind.RefinedAC, 0));
        for (int start = 0; start < FrameBlocks; start += interval)
        {
            int blocks = Math.Min(interval, FrameBlocks - start);
            AddBits(firstScan, start, string.Concat(Enumerable.Range(0, blocks).Select(i => i % distance == 0 ? "11010" : "0")));

            // The bits of a run follow its code, one for each coefficient that the run passes.
            var bits = new StringBuilder();
            for (int done = 0; done < blocks; done += 32766)
            {
                int run = Math.Min(32766, blocks - done);
                int coefficients = Enumerable.Range(done, run).Count(i => i % distance == 0);
                bits.Append("1011111111111110").Append('1', coefficients);
            }

            AddBits(refinement, start, bits.ToString());
        }

        AssertFirstCoefficient(BuildFrame(true, restartInterval, false, firstScan.Concat(refinement).ToArray()), i => i % distance == 0 ? 3 : 0);

        void AddBits(List<byte> scan, int start, string bits)
        {
            if (start > 0)
            {
                scan.AddRange(new byte[] { 0xFF, (byte)(JpegConstants.Markers.RST0 + (((start / interval) - 1) % 8)) });
            }

            for (int i = 0; i < bits.Length; i += 8)
            {
                byte value = Convert.ToByte(bits.Substring(i, Math.Min(8, bits.Length - i)).PadRight(8, '1'), 2);
                scan.Add(value);
                if (value == 0xFF)
                {
                    scan.Add(0);
                }
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ScanWithoutHuffmanTables_StillClearsTheDCCoefficients(int restartInterval)
    {
        // A difference of 1 in the first block, and of 0 in the others, gives every block a DC coefficient of 1.
        byte[] ones = Concat(ScanHeader(ScanKind.FirstDC, 0), Concat(new byte[] { 0b1010_0000 }, new byte[FrameBlocks / 8]));

        // The second scan without tables is there because the decoder handles the last scan of a file in its own way.
        byte[] withoutTables = ScanHeader(ScanKind.FirstDC, UndefinedTable);

        AssertDC(BuildFrame(true, 0, false, ones), expectZero: false);
        AssertDC(BuildFrame(true, restartInterval, false, Concat(ones, Concat(withoutTables, withoutTables))), expectZero: true);
    }

    private static void AssertDC(byte[] jpeg, bool expectZero)
        => Parse(jpeg, (_, component) =>
        {
            for (int row = 0; row < component.HeightInBlocks; row++)
            {
                foreach (Block8x8 block in component.SpectralBlocks.DangerousGetRowSpan(row).Slice(0, component.WidthInBlocks))
                {
                    Assert.Equal(expectZero, block[0] == 0);
                }
            }
        });

    private static void AssertFirstCoefficient(byte[] jpeg, Func<int, int> expected)
        => Parse(jpeg, (_, component) =>
        {
            for (int i = 0; i < FrameBlocks; i++)
            {
                Block8x8 block = component.SpectralBlocks.DangerousGetRowSpan(i / component.WidthInBlocks)[i % component.WidthInBlocks];
                for (int k = 1; k < Block8x8.Size; k++)
                {
                    int actual = block[ZigZag.TransposingOrder[k]];
                    if (actual != (k == 1 ? expected(i) : 0))
                    {
                        Assert.Fail($"Coefficient {k} of block {i} is {actual}.");
                    }
                }
            }
        });

    private static long CountVisits(byte[] jpeg)
    {
        long visits = 0;
        Parse(jpeg, (scanDecoder, _) => visits = scanDecoder.BlockVisits);
        return visits;
    }

    private static void Parse(byte[] jpeg, Action<HuffmanScanDecoder, JpegComponent> verify)
    {
        using var decoder = new JpegDecoderCore(Configuration.Default, new JpegDecoder());
        using var stream = new BufferedReadStream(Configuration.Default, new MemoryStream(jpeg));
        using var converter = new SpectralConverter<L8>(Configuration.Default);
        var scanDecoder = new HuffmanScanDecoder(stream, converter, TestContext.Current.CancellationToken);
        decoder.ParseStream(stream, scanDecoder, TestContext.Current.CancellationToken);
        verify(scanDecoder, decoder.Components[0]);
    }

    private static byte[] BuildJpeg(bool progressive, int restartInterval, bool firstCoefficient, byte[] repeatedScan)
        => BuildFrame(progressive, restartInterval, firstCoefficient, Enumerable.Repeat(repeatedScan, RepeatedScans).SelectMany(scan => scan).ToArray());

    /// <summary>
    /// Writes a frame whose first scan sets the DC coefficient of every block, and then the given scans. A sequential
    /// frame has more components, because the decoder skips later scans when the first one has all of them.
    /// </summary>
    private static byte[] BuildFrame(bool progressive, int restartInterval, bool firstCoefficient, byte[] scans)
    {
        // The DC codes are 0 for a difference of 0 and 10 for one of 1 bit. The AC codes are 0 for the end of the
        // block, 10 for a run of at least 16384 blocks, and 110 for a value of 1 bit.
        var jpeg = new List<byte> { 0xFF, JpegConstants.Markers.SOI };
        AddSegment(jpeg, JpegConstants.Markers.DQT, new byte[] { 0 }.Concat(Enumerable.Repeat((byte)1, 64)).ToArray());
        AddSegment(jpeg, JpegConstants.Markers.DHT, new byte[] { 0x00, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1 });
        AddSegment(jpeg, JpegConstants.Markers.DHT, new byte[] { 0x10, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x00, 0xE0, 0x01 });

        byte[] size = { 8, Side >> 8, Side & 0xFF, Side >> 8, Side & 0xFF };
        AddSegment(
            jpeg,
            progressive ? JpegConstants.Markers.SOF2 : JpegConstants.Markers.SOF0,
            Concat(size, progressive ? new byte[] { 1, 1, 0x11, 0 } : new byte[] { 3, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0 }));

        if (progressive)
        {
            jpeg.AddRange(ScanHeader(ScanKind.FirstDC, 0));
            jpeg.AddRange(new byte[(FrameBlocks / 8) + 1]);
        }

        if (firstCoefficient)
        {
            // Coefficient 1 alone is the band, so every block takes the 4 bits 1101.
            jpeg.AddRange(new byte[] { 0xFF, JpegConstants.Markers.SOS, 0, 8, 1, 1, 0, 1, 1, 0 });
            jpeg.AddRange(Enumerable.Repeat((byte)0xDD, FrameBlocks / 2));
        }

        if (restartInterval > 0)
        {
            AddSegment(jpeg, JpegConstants.Markers.DRI, new byte[] { (byte)(restartInterval >> 8), (byte)restartInterval });
        }

        jpeg.AddRange(scans);
        jpeg.AddRange(new byte[] { 0xFF, JpegConstants.Markers.EOI });
        return jpeg.ToArray();
    }

    private static byte[] ScanHeader(ScanKind kind, byte table)
    {
        (byte start, byte end, byte approximation) = kind switch
        {
            ScanKind.FirstDC => ((byte)0, (byte)0, (byte)0x00),
            ScanKind.FirstAC => ((byte)1, (byte)63, (byte)0x00),
            ScanKind.RefinedDC => ((byte)0, (byte)0, (byte)0x10),
            ScanKind.RefinedAC => ((byte)1, (byte)63, (byte)0x10),
            ScanKind.RefinedLastAC => ((byte)63, (byte)63, (byte)0x10),
            _ => ((byte)0, (byte)63, (byte)0x00),
        };

        return new byte[] { 0xFF, JpegConstants.Markers.SOS, 0, 8, 1, 1, (byte)((table << 4) | table), start, end, approximation };
    }

    // End-of-band runs up to the last block, and coefficient 1 in that block.
    private static byte[] LastBlockCoefficient()
    {
        const int firstRun = 32766;
        const int secondRun = FrameBlocks - 1 - firstRun;
        string bits = "10" + ToBits(firstRun) + "10" + ToBits(secondRun) + "110" + "1" + "0";
        return Enumerable.Range(0, (bits.Length + 7) / 8)
            .Select(i => Convert.ToByte(bits.Substring(i * 8, Math.Min(8, bits.Length - (i * 8))).PadRight(8, '1'), 2))
            .ToArray();

        static string ToBits(int run) => Convert.ToString(run - 16384, 2).PadLeft(14, '0');
    }

    // Each run is the code 10 and 14 bits, for 16384 + 16382 blocks.
    private static byte[] EndOfBandRuns(int blocks)
        => Enumerable.Repeat(new byte[] { 0xBF, 0xFE }, (blocks / 32766) + 1).SelectMany(run => run).ToArray();

    private static void AddSegment(List<byte> jpeg, byte marker, byte[] payload)
    {
        int length = payload.Length + 2;
        jpeg.AddRange(new byte[] { 0xFF, marker, (byte)(length >> 8), (byte)length });
        jpeg.AddRange(payload);
    }

    private static byte[] Concat(byte[] first, byte[] second) => first.Concat(second).ToArray();
}
