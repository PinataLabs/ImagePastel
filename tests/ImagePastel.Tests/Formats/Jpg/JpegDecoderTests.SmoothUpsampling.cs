// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Memory;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

// ReSharper disable InconsistentNaming
namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// Tests for <see cref="JpegDecoder.SmoothUpsampling"/> (#464).
/// </summary>
[Trait("Format", "Jpg")]
public partial class JpegDecoderTests
{
    public enum SubsampledColour
    {
        YCbCr,
        Rgb,
        Cmyk,
        Ycck,
    }

    public enum SubsampledScans
    {
        /// <summary>One baseline scan, which the decoder converts one MCU row at a time.</summary>
        OneScan,

        /// <summary>One baseline scan for each component, which the decoder converts after the last scan.</summary>
        ScanPerComponent,

        Progressive,
    }

    // The H and V sampling factors of each component. The decoder stores a component at 1/2 of the image on an axis
    // when the largest factor on that axis is twice its own. The last entry halves a different axis in each component.
    private static readonly string[] HalvedSamplings = { "22 11 11 11", "21 11 11 11", "12 11 11 11", "22 12 21 11" };

    // One to four pixels cover one or two stored samples. 16, 32 and 64 are whole MCU rows, and the other sizes are not.
    private static readonly (int Width, int Height)[] SubsampledSizes =
    {
        (1, 1), (2, 2), (3, 3), (4, 2), (2, 4), (16, 16), (17, 17), (16, 32), (32, 33), (37, 45), (33, 64), (131, 18),
    };

    public static TheoryData<string, int, int, SubsampledScans> TriangleFilterData { get; } = BuildTriangleFilterData();

    public static TheoryData<SubsampledColour, string, int, int> ScanLayoutData { get; } = BuildScanLayoutData();

    [Theory]
    [MemberData(nameof(TriangleFilterData))]
    public void Decode_SmoothUpsampling_InterpolatesWithATriangleFilter(string sampling, int width, int height, SubsampledScans scans)
        => AssertTriangleFilter(sampling, width, height, scans);

    [Fact]
    public void Decode_SmoothUpsampling_WithoutHardwareIntrinsics_InterpolatesWithATriangleFilter()
    {
        static void RunTest()
        {
            AssertTriangleFilter("22 12 21 11", 37, 45, SubsampledScans.OneScan);
            AssertTriangleFilter("22 12 21 11", 131, 18, SubsampledScans.ScanPerComponent);
        }

        FeatureTestRunner.RunWithHwIntrinsicsFeature(RunTest, HwIntrinsics.DisableHWIntrinsic);
    }

    [Fact]
    public void Decode_SmoothUpsampling_BlendsNeighbouringSamplesThreeToOne()
    {
        // K is stored as 2 x 2 samples of flat 8 x 8 blocks, so each stored block covers 16 x 16 pixels:
        //    76 | 113
        //   ----+----
        //   135 | 172
        byte[] data = BuildSubsampledJpeg(SubsampledColour.Cmyk, "22 11 11 11", 32, 32, acCount: 0);
        byte[] replicated = DecodeRawSamples(data);
        byte[] smooth = DecodeRawSamples(data, smooth: true);

        static int K(byte[] samples, int x, int y) => samples[(((y * 32) + x) * 4) + 3];

        Assert.Equal(new[] { 76, 113, 135, 172 }, new[] { K(replicated, 15, 15), K(replicated, 16, 15), K(replicated, 15, 16), K(replicated, 16, 16) });

        // Inside a flat block nothing changes.
        Assert.Equal(76, K(smooth, 0, 0));
        Assert.Equal(76, K(smooth, 14, 14));

        // The top row has no row above, so only its left and right samples blend: (3 * 76 + 113) / 4 = 85.25 and (3 * 113 + 76) / 4 = 103.75.
        Assert.Equal(85, K(smooth, 15, 0));
        Assert.Equal(104, K(smooth, 16, 0));

        // The left column blends only up and down: (3 * 76 + 135) / 4 = 90.75 and (3 * 135 + 76) / 4 = 120.25.
        Assert.Equal(91, K(smooth, 0, 15));
        Assert.Equal(120, K(smooth, 0, 16));

        // Where four blocks meet: (9 * 76 + 3 * 113 + 3 * 135 + 172) / 16 = 100 and (9 * 172 + 3 * 135 + 3 * 113 + 76) / 16 = 148.
        Assert.Equal(100, K(smooth, 15, 15));
        Assert.Equal(148, K(smooth, 16, 16));

        // C has the largest sampling factors, so it is stored at full size and stays as it is.
        for (int i = 0; i < smooth.Length; i += 4)
        {
            Assert.Equal(replicated[i], smooth[i]);
        }
    }

    [Theory]
    [MemberData(nameof(ScanLayoutData))]
    public void Decode_SmoothUpsampling_GivesTheSamePixelsForEveryScanLayout(SubsampledColour colour, string sampling, int width, int height)
    {
        byte[] oneScan = BuildSubsampledJpeg(colour, sampling, width, height);
        var decoder = new JpegDecoder { SmoothUpsampling = true };

        foreach (SubsampledScans scans in new[] { SubsampledScans.ScanPerComponent, SubsampledScans.Progressive })
        {
            byte[] other = BuildSubsampledJpeg(colour, sampling, width, height, scans);

            using Image<Rgba32> expected = Image.Load<Rgba32>(oneScan, decoder);
            using Image<Rgba32> actual = Image.Load<Rgba32>(other, decoder);
            ImageComparer.Exact.VerifySimilarity(expected, actual);

            using Image<Rgba64> expected64 = Image.Load<Rgba64>(oneScan, decoder);
            using Image<Rgba64> actual64 = Image.Load<Rgba64>(other, decoder);
            ImageComparer.Exact.VerifySimilarity(expected64, actual64);

            Assert.True(DecodeRawSamples(oneScan, smooth: true).AsSpan().SequenceEqual(DecodeRawSamples(other, smooth: true)), "The raw samples differ.");
        }
    }

    [Fact]
    public void Decode_SmoothUpsampling_CmykThroughItsProfile_GivesTheSamePixelsForEveryScanLayout()
    {
        byte[] source = TestFile.Create(TestImages.Jpeg.Baseline.Cmyk).Bytes;
        using var profile = new MemoryStream();
        for (int offset = 2; source[offset + 1] != JpegConstants.Markers.SOS; offset = SegmentEnd(source, offset))
        {
            if (source[offset + 1] == JpegConstants.Markers.APP2)
            {
                profile.Write(source, offset, SegmentEnd(source, offset) - offset);
            }
        }

        byte[] WithProfile(SubsampledScans scans)
            => Insert(BuildSubsampledJpeg(SubsampledColour.Cmyk, "22 11 11 11", 37, 45, scans), 2, profile.ToArray());

        var decoder = new JpegDecoder { SmoothUpsampling = true, ColorProfileConversion = ColorProfileConversion.ToSrgb };
        byte[] oneScan = WithProfile(SubsampledScans.OneScan);
        using Image<Rgba32> expected = Image.Load<Rgba32>(oneScan, decoder);

        foreach (SubsampledScans scans in new[] { SubsampledScans.ScanPerComponent, SubsampledScans.Progressive })
        {
            using Image<Rgba32> actual = Image.Load<Rgba32>(WithProfile(scans), decoder);
            ImageComparer.Exact.VerifySimilarity(expected, actual);
        }

        // Both the profile and the filter take part.
        using Image<Rgba32> byFormula = Image.Load<Rgba32>(oneScan, new JpegDecoder { SmoothUpsampling = true });
        using Image<Rgba32> replicated = Image.Load<Rgba32>(oneScan, new JpegDecoder { ColorProfileConversion = ColorProfileConversion.ToSrgb });
        Assert.NotEqual(byFormula[20, 20], expected[20, 20]);
        Assert.Contains(Enumerable.Range(0, 37 * 45), i => replicated[i % 37, i / 37] != expected[i % 37, i / 37]);
    }

    [Theory]
    [InlineData(SubsampledScans.OneScan)]
    [InlineData(SubsampledScans.ScanPerComponent)]
    [InlineData(SubsampledScans.Progressive)]
    public void Decode_SmoothUpsampling_PixelsAreTheFilteredSamples(SubsampledScans scans)
    {
        // The pixels of an RGB frame are its stored samples, so the filter applies to them as it stands.
        const int width = 37;
        const int height = 45;
        const string sampling = "22 11 11";
        byte[] data = BuildSubsampledJpeg(SubsampledColour.Rgb, sampling, width, height, scans);

        using Image<Rgb24> replicated = Image.Load<Rgb24>(data);
        using Image<Rgb24> smooth = Image.Load<Rgb24>(data, new JpegDecoder { SmoothUpsampling = true });

        byte[] stored = new byte[width * height * 3];
        byte[] actual = new byte[width * height * 3];
        replicated.CopyPixelDataTo(stored);
        smooth.CopyPixelDataTo(actual);

        // The colour converter rounds an exact half either way.
        int[] expected = TriangleFilterInSixteenths(stored.Select(b => (int)b).ToArray(), width, height, ParseSampling(sampling));
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.InRange((actual[i] * 16) - expected[i], -8, 8);
        }

        Assert.NotEqual(stored, actual);
    }

    [Theory]
    [InlineData(SubsampledScans.OneScan)]
    [InlineData(SubsampledScans.ScanPerComponent)]
    public void Decode_SmoothUpsampling_12BitFrame_PixelsAreTheFilteredSamples(SubsampledScans scans)
    {
        // Flat blocks with a quantization step of 128 hold the samples 2048 + 16 * DC, one 8-bit level apart.
        const int width = 37;
        const int height = 45;
        const string sampling = "22 11 11";
        (int H, int V)[] factors = ParseSampling(sampling);
        byte[] data = BuildSubsampledJpeg(SubsampledColour.Rgb, sampling, width, height, scans, precision: 12, acCount: 0, quantization: 128);

        using Image<Rgb24> smooth = Image.Load<Rgb24>(data, new JpegDecoder { SmoothUpsampling = true });
        byte[] actual = new byte[width * height * 3];
        smooth.CopyPixelDataTo(actual);

        using Image<Rgb48> smooth48 = Image.Load<Rgb48>(data, new JpegDecoder { SmoothUpsampling = true });
        ushort[] actual48 = new ushort[actual.Length];
        smooth48.CopyPixelDataTo(MemoryMarshal.Cast<ushort, Rgb48>(actual48.AsSpan()));

        int[] stored = new int[actual.Length];
        for (int i = 0; i < stored.Length; i++)
        {
            int c = i % 3;
            int x = (i / 3) % width;
            int y = (i / 3) / width;
            stored[i] = Math.Clamp(2048 + (16 * BlockDc(c, x * factors[c].H / 16, y * factors[c].V / 16)), 0, 4095);
        }

        Assert.Contains(stored, sample => sample > 3000);

        int[] expected = TriangleFilterInSixteenths(stored, width, height, factors);
        Assert.Contains(expected.Zip(stored), pair => pair.First != 16 * pair.Second);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.InRange(actual[i] - ((expected[i] / 16D) * 255 / 4095), -0.51, 0.51);
            Assert.InRange(actual48[i] - ((expected[i] / 16D) * 65535 / 4095), -0.51, 0.51);
        }
    }

    [Theory]
    [InlineData("11 11 11 11")]
    [InlineData("41 11 11 11")]
    [InlineData("42 11 11 11")]
    [InlineData("14 11 11 11")]
    public void Decode_SmoothUpsampling_OtherRatios_RepeatsEachSample(string sampling)
    {
        foreach (SubsampledScans scans in Enum.GetValues<SubsampledScans>())
        {
            byte[] data = BuildSubsampledJpeg(SubsampledColour.Cmyk, sampling, 37, 45, scans);

            Assert.Equal(DecodeRawSamples(data), DecodeRawSamples(data, smooth: true));

            using Image<Rgba32> expected = Image.Load<Rgba32>(data);
            using Image<Rgba32> actual = Image.Load<Rgba32>(data, new JpegDecoder { SmoothUpsampling = true });
            ImageComparer.Exact.VerifySimilarity(expected, actual);
        }
    }

    [Fact]
    public void Decode_SmoothUpsampling_OutOfMemoryAtAnyAllocation_ReturnsEachBufferOnce()
    {
        byte[] jpeg = BuildSubsampledJpeg(SubsampledColour.YCbCr, "22 11 11", 37, 45);
        bool completed = false;
        for (int allowed = 0; !completed; allowed++)
        {
            var allocator = new FailingAllocator { AllocationsBeforeFailure = allowed };
            allocator.EnableNonThreadSafeLogging();
            var configuration = new Configuration(new JpegConfigurationModule()) { MemoryAllocator = allocator };
            try
            {
                using Image<Rgba32> image = Image.Load<Rgba32>(configuration, jpeg, new JpegDecoder { SmoothUpsampling = true });
                completed = true;
            }
            catch (OutOfMemoryException)
            {
            }

            Assert.Equal(
                allocator.AllocationLog.Select(x => x.HashCodeOfBuffer).OrderBy(x => x),
                allocator.ReturnLog.Select(x => x.HashCodeOfBuffer).OrderBy(x => x));
        }
    }

    [Fact]
    public void Decode_SmoothUpsampling_IsOffByDefault_AndRepeatsEachSample()
    {
        Assert.False(new JpegDecoder().SmoothUpsampling);
        Assert.False(new JpegRawDecoderOptions().SmoothUpsampling);

        const int width = 37;
        const int height = 45;
        byte[] samples = DecodeRawSamples(BuildSubsampledJpeg(SubsampledColour.Cmyk, "22 11 11 11", width, height));

        bool varies = false;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                for (int c = 1; c < 4; c++)
                {
                    int sample = samples[(((y * width) + x) * 4) + c];
                    Assert.Equal(samples[(((y / 2 * 2 * width) + (x / 2 * 2)) * 4) + c], sample);
                    varies |= sample != samples[c];
                }
            }
        }

        Assert.True(varies);
    }

    [Fact]
    public void Decode_SmoothUpsampling_TruncatedScan_KeepsTheRowsItDecoded()
    {
        byte[] complete = BuildSubsampledJpeg(SubsampledColour.YCbCr, "22 11 11", 37, 45);
        int scanStart = SegmentEnd(complete, FindSegment(complete, JpegConstants.Markers.SOS));
        byte[] truncated = complete[..(scanStart + ((complete.Length - scanStart) / 2))];
        var decoder = new JpegDecoder { SmoothUpsampling = true };

        using Image<Rgba32> expected = Image.Load<Rgba32>(complete, decoder);
        using Image<Rgba32> actual = Image.Load<Rgba32>(truncated, decoder);
        using Image<Rgba32> replicated = Image.Load<Rgba32>(truncated);

        static int ConvertedRows(Image<Rgba32> image)
        {
            int rows = 0;
            for (int y = 0; y < image.Height; y++)
            {
                rows += image[0, y].A == 255 ? 1 : 0;
            }

            return rows;
        }

        // The cut is inside the second of three MCU rows. The last row of an MCU row takes a quarter of its chroma
        // from the next MCU row, so it is converted late, and it must not be lost when the next MCU row never comes.
        Assert.Equal(32, ConvertedRows(replicated));
        Assert.Equal(32, ConvertedRows(actual));

        for (int y = 0; y < 15; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                Assert.Equal(expected[x, y], actual[x, y]);
            }
        }
    }

    private static void AssertTriangleFilter(string sampling, int width, int height, SubsampledScans scans)
    {
        // The raw samples of a CMYK frame are its stored components.
        byte[] data = BuildSubsampledJpeg(SubsampledColour.Cmyk, sampling, width, height, scans);
        byte[] replicated = DecodeRawSamples(data);
        byte[] smooth = DecodeRawSamples(data, smooth: true);

        int[] expected = TriangleFilterInSixteenths(replicated.Select(b => (int)b).ToArray(), width, height, ParseSampling(sampling));
        Assert.Equal(expected.Select(sum => (sum + 8) / 16), smooth.Select(b => (int)b));
    }

    /// <summary>
    /// Filters interleaved samples that were upsampled by repetition. On each halved axis a sample takes 3/4 of its
    /// stored sample and 1/4 of the stored sample next to it on the side it lies on, and the edge sample stands in
    /// for a neighbour outside the component. The results are sums of 16 parts, so they are exact.
    /// </summary>
    private static int[] TriangleFilterInSixteenths(int[] replicated, int width, int height, (int H, int V)[] sampling)
    {
        int count = sampling.Length;
        int maxH = sampling.Max(s => s.H);
        int maxV = sampling.Max(s => s.V);
        int[] result = new int[replicated.Length];

        for (int c = 0; c < count; c++)
        {
            int stepX = maxH / sampling[c].H;
            int stepY = maxV / sampling[c].V;
            bool filtered = (stepX, stepY) is (2, 1) or (1, 2) or (2, 2);
            int storedWidth = DivideCeil(width, stepX);
            int storedHeight = DivideCeil(height, stepY);

            int Stored(int column, int row) => replicated[(((row * stepY * width) + (column * stepX)) * count) + c];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int column = x / stepX;
                    int row = y / stepY;
                    int nextColumn = column;
                    int nextRow = row;
                    if (filtered && stepX == 2)
                    {
                        nextColumn = Math.Clamp(column + (x % 2 == 0 ? -1 : 1), 0, storedWidth - 1);
                    }

                    if (filtered && stepY == 2)
                    {
                        nextRow = Math.Clamp(row + (y % 2 == 0 ? -1 : 1), 0, storedHeight - 1);
                    }

                    result[(((y * width) + x) * count) + c] =
                        (9 * Stored(column, row)) + (3 * Stored(nextColumn, row)) + (3 * Stored(column, nextRow)) + Stored(nextColumn, nextRow);
                }
            }
        }

        return result;
    }

    private static byte[] DecodeRawSamples(byte[] data, bool smooth)
        => JpegRawDecoder.Decode(data, new JpegRawDecoderOptions { SmoothUpsampling = smooth }, TestContext.Current.CancellationToken).Samples.ToArray();

    private static (int H, int V)[] ParseSampling(string sampling)
        => sampling.Split(' ').Select(s => (s[0] - '0', s[1] - '0')).ToArray();

    private static TheoryData<string, int, int, SubsampledScans> BuildTriangleFilterData()
    {
        TheoryData<string, int, int, SubsampledScans> data = new();
        foreach (string sampling in HalvedSamplings)
        {
            foreach ((int width, int height) in SubsampledSizes)
            {
                foreach (SubsampledScans scans in Enum.GetValues<SubsampledScans>())
                {
                    data.Add(sampling, width, height, scans);
                }
            }
        }

        return data;
    }

    private static TheoryData<SubsampledColour, string, int, int> BuildScanLayoutData()
    {
        TheoryData<SubsampledColour, string, int, int> data = new();
        foreach ((int width, int height) in SubsampledSizes)
        {
            data.Add(SubsampledColour.YCbCr, "22 11 11", width, height);
            data.Add(SubsampledColour.YCbCr, "21 11 11", width, height);
            data.Add(SubsampledColour.YCbCr, "12 11 11", width, height);
            data.Add(SubsampledColour.Cmyk, "22 11 11 11", width, height);
            data.Add(SubsampledColour.Ycck, "22 11 11 22", width, height);
        }

        return data;
    }

    /// <summary>
    /// Writes a JPEG whose blocks hold a DC and <paramref name="acCount"/> AC coefficients that depend only on the
    /// component and the block position, so files that differ only in <paramref name="scans"/> hold the same image.
    /// </summary>
    private static byte[] BuildSubsampledJpeg(
        SubsampledColour colour,
        string sampling,
        int width,
        int height,
        SubsampledScans scans = SubsampledScans.OneScan,
        int precision = 8,
        int acCount = 2,
        int quantization = 8)
    {
        (int H, int V)[] factors = ParseSampling(sampling);
        int count = factors.Length;
        string every = "0123"[..count];

        using var ms = new MemoryStream();
        ms.Write(new byte[] { 0xFF, JpegConstants.Markers.SOI });
        if (colour != SubsampledColour.YCbCr)
        {
            byte transform = colour == SubsampledColour.Ycck ? JpegConstants.Adobe.ColorTransformYcck : JpegConstants.Adobe.ColorTransformUnknown;
            WriteSegment(ms, JpegConstants.Markers.APP14, new byte[] { (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', 0, 100, 0, 0, 0, 0, transform });
        }

        WriteSegment(ms, JpegConstants.Markers.DQT, Enumerable.Repeat((byte)quantization, 65).Select((b, i) => i == 0 ? (byte)0 : b).ToArray());

        byte[] sof = { (byte)precision, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, (byte)count };
        for (int c = 0; c < count; c++)
        {
            sof = Concat(sof, new byte[] { (byte)(c + 1), (byte)((factors[c].H << 4) | factors[c].V), 0 });
        }

        byte frameMarker = scans == SubsampledScans.Progressive
            ? JpegConstants.Markers.SOF2
            : precision == 8 ? JpegConstants.Markers.SOF0 : JpegConstants.Markers.SOF1;
        WriteSegment(ms, frameMarker, sof);

        // Each table has the symbols 0 to 8 as 4-bit codes of the same value.
        foreach (byte tableId in new byte[] { 0x00, 0x10 })
        {
            WriteSegment(ms, JpegConstants.Markers.DHT, new byte[] { tableId, 0, 0, 0, 9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 });
        }

        switch (scans)
        {
            case SubsampledScans.OneScan:
                WriteScan(ms, every, factors, width, height, 0, dc: true, ac: true, acCount);
                break;

            case SubsampledScans.ScanPerComponent:
                foreach (char c in every)
                {
                    WriteScan(ms, c.ToString(), factors, width, height, 0, dc: true, ac: true, acCount);
                }

                break;

            default:
                WriteScan(ms, every, factors, width, height, 0, dc: true, ac: false);
                foreach (char c in every)
                {
                    WriteScan(ms, c.ToString(), factors, width, height, 0, dc: false, ac: true, acCount);
                }

                break;
        }

        ms.Write(new byte[] { 0xFF, JpegConstants.Markers.EOI });
        return ms.ToArray();
    }

    // Throws OutOfMemoryException once AllocationsBeforeFailure more allocations have been made.
    private sealed class FailingAllocator : TestMemoryAllocator
    {
        public int AllocationsBeforeFailure { get; set; }

        public override IMemoryOwner<T> Allocate<T>(int length, AllocationOptions options = AllocationOptions.None)
        {
            if (this.AllocationsBeforeFailure-- == 0)
            {
                throw new OutOfMemoryException();
            }

            return base.Allocate<T>(length, options);
        }
    }
}
