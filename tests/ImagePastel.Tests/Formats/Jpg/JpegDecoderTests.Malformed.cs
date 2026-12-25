// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;
using PinataLabs.ImagePastel.Metadata.Profiles.Iptc;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Memory;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

// ReSharper disable InconsistentNaming
namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// Tests for streams written by imperfect producers, which libjpeg-based viewers still decode.
/// </summary>
[Trait("Format", "Jpg")]
public partial class JpegDecoderTests
{
    public static TheoryData<string, byte[]> ExtraneousBytesBeforeRestartData { get; } = new()
    {
        { TestImages.Jpeg.Issues.ExifGetString750Load, new byte[] { 0x00, 0x00 } },
        { TestImages.Jpeg.Issues.ExifGetString750Load, new byte[] { 0xFF, 0x00 } },
        { TestImages.Jpeg.Issues.ExifGetString750Load, new byte[] { 0x12 } },
        { TestImages.Jpeg.Issues.ExifGetString750Load, new byte[] { 0x12, 0x34 } },

        // FF xx pairs with a reserved marker code (below SOF0) look like a marker but cannot end the scan.
        { TestImages.Jpeg.Issues.ExifGetString750Load, new byte[] { 0xFF, 0x12 } },
        { TestImages.Jpeg.Issues.ExifGetString750Load, new byte[] { 0xFF, 0x01 } },
        { TestImages.Jpeg.Issues.ExifGetString750Load, new byte[] { 0xFF, 0xBF } },
        { TestImages.Jpeg.Issues.ExifGetString750Load, new byte[] { 0xFF, 0x12, 0xFF, 0x34 } },
        { TestImages.Jpeg.Baseline.Jpeg400, new byte[] { 0x00, 0x00 } },
        { TestImages.Jpeg.Baseline.Jpeg400, new byte[] { 0xFF, 0x12 } },

        // Progressive scans count down the same restart interval.
        { TestImages.Jpeg.Issues.BadRstProgressive518, new byte[] { 0x00, 0x00 } },
        { TestImages.Jpeg.Issues.BadRstProgressive518, new byte[] { 0xFF, 0x12 } },
    };

    [Theory]
    [MemberData(nameof(ExtraneousBytesBeforeRestartData))]
    public void Decode_ExtraneousBytesBeforeRestartMarkers_AreSkipped(string file, byte[] junk)
    {
        byte[] original = TestFile.Create(file).Bytes;
        byte[] corrupt = InsertBeforeRestartMarkers(original, junk, entropyCodedDataOnly: true);

        using Image<Rgba32> expected = Image.Load<Rgba32>(original);
        using Image<Rgba32> actual = Image.Load<Rgba32>(corrupt);
        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Decode_AnyExtraneousBytesBeforeRestartMarkers_OnlyThrowsInvalidImageContent(bool entropyCodedDataOnly)
    {
        // This image also has RST-like byte pairs inside its APP segments. Inserting junk there corrupts the
        // segment lengths, so the marker parser can miss SOF and SOS, which must be reported as invalid content.
        byte[] original = TestFile.Create(TestImages.Jpeg.Baseline.App13WithEmptyIptc).Bytes;

        for (int b = 0; b <= 0xFF; b++)
        {
            foreach (byte[] junk in new[] { new[] { (byte)b }, new[] { (byte)b, (byte)0 }, new[] { (byte)0xFF, (byte)b } })
            {
                byte[] corrupt = InsertBeforeRestartMarkers(original, junk, entropyCodedDataOnly);
                try
                {
                    using Image<Rgba32> image = Image.Load<Rgba32>(corrupt);
                }
                catch (InvalidImageContentException)
                {
                    // Unrecoverable streams may be rejected, but only with the documented exception.
                }
            }
        }
    }

    public static TheoryData<string, byte[]> ReservedMarkerBeforeEndOfImageData { get; } = new()
    {
        { TestImages.Jpeg.Issues.ExifGetString750Load, new byte[] { 0xFF, 0x12 } },
        { TestImages.Jpeg.Issues.ExifGetString750Load, new byte[] { 0xFF, 0x01 } },
        { TestImages.Jpeg.Issues.ExifGetString750Load, new byte[] { 0xFF, 0xBF } },
        { TestImages.Jpeg.Issues.ExifGetString750Load, new byte[] { 0xFF, 0x12, 0xFF, 0x34 } },
        { TestImages.Jpeg.Baseline.Jpeg400, new byte[] { 0xFF, 0x12 } },
        { TestImages.Jpeg.Baseline.Calliphora, new byte[] { 0xFF, 0x12 } },
        { TestImages.Jpeg.Progressive.Progress, new byte[] { 0xFF, 0x12 } },
        { TestImages.Jpeg.Issues.BadRstProgressive518, new byte[] { 0xFF, 0x12 } },
    };

    [Theory]
    [MemberData(nameof(ReservedMarkerBeforeEndOfImageData))]
    public void Decode_ReservedMarkerBeforeEndOfImage_IsSkipped(string file, byte[] junk)
    {
        byte[] original = TestFile.Create(file).Bytes;
        Assert.Equal(JpegConstants.Markers.EOI, original[^1]);
        byte[] corrupt = Insert(original, original.Length - 2, junk);

        using Image<Rgba32> expected = Image.Load<Rgba32>(original);
        using Image<Rgba32> actual = Image.Load<Rgba32>(corrupt);
        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    // Inserts the junk bytes before every RSTn marker, either in the entropy-coded data following the first SOS only,
    // or before every RST-like byte pair in the file.
    private static byte[] InsertBeforeRestartMarkers(byte[] data, byte[] junk, bool entropyCodedDataOnly)
    {
        int start = entropyCodedDataOnly ? SegmentEnd(data, FindSegment(data, JpegConstants.Markers.SOS)) : 2;
        using var ms = new MemoryStream();
        ms.Write(data, 0, start);
        int count = 0;
        for (int i = start; i < data.Length; i++)
        {
            if (data[i] == JpegConstants.Markers.XFF && i + 1 < data.Length && data[i + 1] >= JpegConstants.Markers.RST0 && data[i + 1] <= JpegConstants.Markers.RST7)
            {
                ms.Write(junk, 0, junk.Length);
                count++;
            }

            ms.WriteByte(data[i]);
        }

        Assert.True(count > 0, "The test image has no restart markers.");
        return ms.ToArray();
    }

    [Theory]
    [InlineData(JpegConstants.Markers.RST0)]
    [InlineData(JpegConstants.Markers.RST7)]
    [InlineData(JpegConstants.Markers.TEM)]
    public void Decode_StandaloneMarkerBetweenHeaderSegments_IsSkipped(byte marker)
    {
        byte[] original = EncodeTestJpeg(JpegColorType.YCbCrRatio420);

        // RSTn and TEM have no length field (ITU T.81 B.1.1.4), insert one straight after APP0.
        int app0End = SegmentEnd(original, 2);
        byte[] corrupt = Insert(original, app0End, JpegConstants.Markers.XFF, marker);

        IImageInfo info = Image.Identify(corrupt);
        Assert.Equal(new Size(32, 24), new Size(info.Width, info.Height));

        using Image<Rgba32> expected = Image.Load<Rgba32>(original);
        using Image<Rgba32> actual = Image.Load<Rgba32>(corrupt);
        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Theory]
    [InlineData(new byte[] { 0x00 })]
    [InlineData(new byte[] { 0x00, 0x00 })]
    [InlineData(new byte[] { 0x00, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x12, 0xFF, 0x00 })]
    public void Decode_JunkBytesBetweenHeaderSegments_AreSkipped(byte[] junk)
    {
        byte[] original = EncodeTestJpeg(JpegColorType.YCbCrRatio420);

        // Insert the junk after SOI, after APP0 and before SOS, so it is skipped both on an even and an odd offset.
        int app0End = SegmentEnd(original, 2);
        int sos = FindSegment(original, JpegConstants.Markers.SOS);
        byte[] corrupt = Insert(original, sos, junk);
        corrupt = Insert(corrupt, app0End, junk);
        corrupt = Insert(corrupt, 2, junk);

        IImageInfo info = Image.Identify(corrupt);
        Assert.Equal(new Size(32, 24), new Size(info.Width, info.Height));

        using Image<Rgba32> expected = Image.Load<Rgba32>(original);
        using Image<Rgba32> actual = Image.Load<Rgba32>(corrupt);
        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Fact]
    public void Identify_CancelledWhileSkippingJunkBytes_StopsReading()
    {
        const int junkLength = 16 * 1024 * 1024;
        const int cancelAfter = 1024 * 1024;
        byte[] original = EncodeTestJpeg(JpegColorType.YCbCrRatio420);
        byte[] corrupt = Insert(original, SegmentEnd(original, 2), new byte[junkLength]);

        using var cts = new CancellationTokenSource();
        using var stream = new CancellingStream(corrupt, cancelAfter, cts);

        Assert.ThrowsAny<OperationCanceledException>(() => JpegDecoder.Identify(Configuration.Default, stream, cts.Token));

        // The search for the next marker must notice the cancellation instead of reading the rest of the junk.
        Assert.True(stream.Position < cancelAfter * 2, $"Read {stream.Position} bytes after cancelling at {cancelAfter}.");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Decode_FrameWithoutStartOfScan_ThrowsInvalidImageContent(bool progressive, bool appendEoi)
    {
        byte[] source = progressive
            ? TestFile.Create(TestImages.Jpeg.Progressive.Progress).Bytes
            : EncodeTestJpeg(JpegColorType.YCbCrRatio420);

        // Keep SOI, the tables and SOF, drop everything from the first SOS on.
        int sos = FindSegment(source, JpegConstants.Markers.SOS);
        byte[] truncated = source.AsSpan(0, sos).ToArray();
        if (appendEoi)
        {
            truncated = Insert(truncated, truncated.Length, JpegConstants.Markers.XFF, JpegConstants.Markers.EOI);
        }

        Assert.Throws<InvalidImageContentException>(() =>
        {
            using Image<Rgba32> image = Image.Load<Rgba32>(truncated);
        });
    }

    public enum LaterScan
    {
        Duplicate,
        DuplicateTwice,
        Empty,
        Junk,
        ShortLuma,
        FullLuma,
    }

    public static TheoryData<JpegColorType, LaterScan> LaterScanData { get; } = BuildLaterScanData();

    [Theory]
    [MemberData(nameof(LaterScanData))]
    public void Decode_ScanAfterTheScanOfEveryComponent_IsSkipped(JpegColorType colorType, LaterScan laterScan)
    {
        // A sequential frame codes each component in exactly one scan. A later scan is skipped, as djpeg does (#451).
        byte[] original = EncodeTestJpeg(colorType);
        int sos = FindSegment(original, JpegConstants.Markers.SOS);
        int scanData = SegmentEnd(original, sos);
        int eoi = original.Length - 2;
        Assert.Equal(JpegConstants.Markers.EOI, original[eoi + 1]);

        byte[] firstScan = original.AsSpan(sos, eoi - sos).ToArray();
        byte[] entropyCodedData = original.AsSpan(scanData, eoi - scanData).ToArray();
        byte[] lumaHeader = { JpegConstants.Markers.XFF, JpegConstants.Markers.SOS, 0, 8, 1, original[sos + 5], original[sos + 6], 0, 63, 0 };

        // Ns 4 in a segment too short for it, an unknown component id and table selectors above 3.
        byte[] junk = { JpegConstants.Markers.XFF, JpegConstants.Markers.SOS, 0, 10, 4, 7, 0x99, 1, 0x77, 0, 63, 0, 0x12, 0x34, 0x56, 0x78 };

        byte[] later = laterScan switch
        {
            LaterScan.Duplicate => firstScan,
            LaterScan.DuplicateTwice => Concat(firstScan, firstScan),
            LaterScan.Empty => original.AsSpan(sos, scanData - sos).ToArray(),
            LaterScan.Junk => junk,
            LaterScan.ShortLuma => Concat(lumaHeader, entropyCodedData.AsSpan(0, 4).ToArray()),
            _ => Concat(lumaHeader, entropyCodedData),
        };

        byte[] data = Insert(original, eoi, later);

        IImageInfo info = Image.Identify(data);
        Assert.Equal(new Size(32, 24), new Size(info.Width, info.Height));
        AssertSamePixels<Rgba32>(original, data);
        AssertSamePixels<Rgba64>(original, data);
    }

    [Fact]
    public void Decode_ProgressiveScansUnderSequentialFrame_DecodesTheFirstScan()
    {
        // One bit turns SOF2 into SOF0. The first scan codes every component, so the later scans are skipped and the
        // image is the one the first scan alone gives (#451).
        byte[] data = (byte[])TestFile.Create(TestImages.Jpeg.Progressive.Progress).Bytes.Clone();
        int sof = FindSegment(data, JpegConstants.Markers.SOF2);
        data[sof + 1] = JpegConstants.Markers.SOF0;

        int firstScanEnd = NextMarker(data, SegmentEnd(data, FindSegment(data, JpegConstants.Markers.SOS)));
        Assert.NotEqual(-1, firstScanEnd);
        byte[] firstScanOnly = Insert(data.AsSpan(0, firstScanEnd).ToArray(), firstScanEnd, JpegConstants.Markers.XFF, JpegConstants.Markers.EOI);

        AssertSamePixels<Rgba32>(firstScanOnly, data);
        AssertSamePixels<Rgba64>(firstScanOnly, data);
    }

    private static TheoryData<JpegColorType, LaterScan> BuildLaterScanData()
    {
        TheoryData<JpegColorType, LaterScan> data = new();
        foreach (JpegColorType colorType in new[] { JpegColorType.YCbCrRatio420, JpegColorType.YCbCrRatio444, JpegColorType.Luminance })
        {
            foreach (LaterScan laterScan in Enum.GetValues<LaterScan>())
            {
                data.Add(colorType, laterScan);
            }
        }

        return data;
    }

    private static void AssertSamePixels<TPixel>(byte[] expectedData, byte[] actualData)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> expected = Image.Load<TPixel>(expectedData);
        using Image<TPixel> actual = Image.Load<TPixel>(actualData);
        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    // Returns the offset of the next FF xx marker from the given offset, stepping over stuffed bytes and RSTn.
    private static int NextMarker(byte[] data, int offset)
    {
        for (int i = offset; i + 1 < data.Length; i++)
        {
            byte next = data[i + 1];
            if (data[i] == JpegConstants.Markers.XFF && next != 0 && next != JpegConstants.Markers.XFF
                && (next < JpegConstants.Markers.RST0 || next > JpegConstants.Markers.RST7))
            {
                return i;
            }
        }

        return -1;
    }

    private static byte[] Concat(byte[] first, byte[] second)
    {
        byte[] result = new byte[first.Length + second.Length];
        first.CopyTo(result, 0);
        second.CopyTo(result, first.Length);
        return result;
    }

    [Fact]
    public void Decode_FractionalSamplingFactors_ThrowsNotSupported()
    {
        // Luma samples 2x2 and Cb 1x3: the largest vertical factor, 3, is not a multiple of luma's 2.
        byte[] data = EncodeTestJpeg(JpegColorType.YCbCrRatio420);
        int sof = FindSegment(data, JpegConstants.Markers.SOF0);
        Assert.Equal(0x22, data[sof + 11]);
        data[sof + 14] = 0x13;

        Assert.Throws<NotSupportedException>(() =>
        {
            using Image<Rgba32> image = Image.Load<Rgba32>(data);
        });
    }

    [Fact]
    public void Decode_ScanEndingInTheFirstStride_LeavesTheLaterRowsBlack()
    {
        // 4:2:0 converts 16 rows a stride. The scan keeps a few bytes of the first MCU, so rows 16 on are never
        // converted. Packing row 15 must not write into the start of row 16 (#430).
        using var source = new Image<Rgb24>(40, 32, new Rgb24(200, 100, 50));
        using var ms = new MemoryStream();
        source.SaveAsJpeg(ms, new JpegEncoder { ColorType = JpegColorType.YCbCrRatio420 });
        byte[] encoded = ms.ToArray();
        int scanStart = SegmentEnd(encoded, FindSegment(encoded, JpegConstants.Markers.SOS));
        byte[] truncated = Insert(encoded.AsSpan(0, scanStart + 6).ToArray(), scanStart + 6, JpegConstants.Markers.XFF, JpegConstants.Markers.EOI);

        using Image<Rgb24> image = Image.Load<Rgb24>(truncated);

        Assert.NotEqual(default, image[0, 15]);
        for (int x = 0; x < image.Width; x++)
        {
            Assert.Equal(default, image[x, 16]);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Decode_NarrowScanEndingEarly_DoesNotShowOldBufferContent(int width)
    {
        // 4:4:4 converts 8 rows a stride. The three pixels of padding after the last converted row reach past the row
        // below it in an image this narrow.
        using var source = new Image<Rgb24>(width, 64, new Rgb24(200, 100, 50));
        using var ms = new MemoryStream();
        source.SaveAsJpeg(ms, new JpegEncoder { ColorType = JpegColorType.YCbCrRatio444 });
        byte[] encoded = ms.ToArray();
        int scanStart = SegmentEnd(encoded, FindSegment(encoded, JpegConstants.Markers.SOS));
        byte[] truncated = Insert(encoded.AsSpan(0, scanStart + 2).ToArray(), scanStart + 2, JpegConstants.Markers.XFF, JpegConstants.Markers.EOI);

        AssertSamePixels<Rgb24>(truncated);
        AssertSamePixels<Rgba32>(truncated);

        static void AssertSamePixels<TPixel>(byte[] data)
            where TPixel : unmanaged, IPixel<TPixel>
        {
            using Image<TPixel> expected = Decode<TPixel>(data, 0);
            using Image<TPixel> actual = Decode<TPixel>(data, 0xA7);

            // The scan ends before the last rows, so the decoder never converts them.
            Assert.Equal(default, expected[0, expected.Height - 1]);
            ImageComparer.Exact.VerifySimilarity(expected, actual);
        }

        static Image<TPixel> Decode<TPixel>(byte[] data, byte dirtyValue)
            where TPixel : unmanaged, IPixel<TPixel>
        {
            Configuration configuration = Configuration.CreateDefaultInstance();
            configuration.MemoryAllocator = new TestMemoryAllocator(dirtyValue);
            return Image.Load<TPixel>(configuration, data);
        }
    }

    [Fact]
    public void Decode_MarkerlessThreeComponentsWithUnknownIds_AssumesYCbCr()
    {
        // No JFIF or Adobe marker and component ids 0,1,2: libjpeg assumes YCbCr.
        byte[] data = EncodeTwoToneJpeg(JpegColorType.YCbCrRatio444);
        data = RemoveSegment(data, JpegConstants.Markers.APP0);
        data = RenumberComponents(data, 0, 1, 2);

        using Image<Rgba32> image = Image.Load<Rgba32>(data);
        AssertTwoTone(image);
    }

    [Fact]
    public void Decode_MarkerlessThreeComponentsWithRgbIds_DecodesAsRgb()
    {
        // The encoder marks RGB with both the 'R','G','B' ids and an Adobe marker. Keep only the ids.
        byte[] data = EncodeTwoToneJpeg(JpegColorType.Rgb);
        data = RemoveSegment(data, JpegConstants.Markers.APP14);

        using Image<Rgba32> image = Image.Load<Rgba32>(data);
        AssertTwoTone(image);
    }

    [Fact]
    public void Decode_AdobeTransformZeroWithUnknownIds_DecodesAsRgb()
    {
        // Keep only the Adobe marker (transform 0, RGB).
        byte[] data = EncodeTwoToneJpeg(JpegColorType.Rgb);
        data = RenumberComponents(data, 0, 1, 2);

        using Image<Rgba32> image = Image.Load<Rgba32>(data);
        AssertTwoTone(image);
    }

    private static byte[] EncodeTwoToneJpeg(JpegColorType colorType)
    {
        using var image = new Image<Rgba32>(16, 16, Color.White.ToPixel<Rgba32>());
        for (int y = 8; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                image[x, y] = new Rgba32(200, 30, 30);
            }
        }

        using var ms = new MemoryStream();
        image.SaveAsJpeg(ms, new JpegEncoder { ColorType = colorType, Quality = 100 });
        return ms.ToArray();
    }

    private static void AssertTwoTone(Image<Rgba32> image)
    {
        static void AssertClose(Rgba32 expected, Rgba32 actual)
        {
            const int tolerance = 8;
            Assert.True(
                Math.Abs(expected.R - actual.R) <= tolerance
                && Math.Abs(expected.G - actual.G) <= tolerance
                && Math.Abs(expected.B - actual.B) <= tolerance,
                $"Expected {expected}, got {actual}.");
        }

        AssertClose(new Rgba32(255, 255, 255), image[0, 0]);
        AssertClose(new Rgba32(255, 255, 255), image[15, 7]);
        AssertClose(new Rgba32(200, 30, 30), image[0, 8]);
        AssertClose(new Rgba32(200, 30, 30), image[15, 15]);
    }

    // Walks the marker segments up to the first SOS. Returns the offset of the first segment with the given marker, or -1.
    private static int FindSegment(byte[] data, byte marker)
    {
        int offset = 2;
        while (data[offset + 1] != marker)
        {
            if (data[offset + 1] == JpegConstants.Markers.SOS)
            {
                return -1;
            }

            offset = SegmentEnd(data, offset);
        }

        return offset;
    }

    private static byte[] RemoveSegment(byte[] data, byte marker)
    {
        int start = FindSegment(data, marker);
        Assert.NotEqual(-1, start);
        int end = SegmentEnd(data, start);
        byte[] result = new byte[data.Length - (end - start)];
        Buffer.BlockCopy(data, 0, result, 0, start);
        Buffer.BlockCopy(data, end, result, start, data.Length - end);
        return result;
    }

    // Rewrites the component ids in SOF0 and the single SOS of a baseline interleaved jpeg.
    private static byte[] RenumberComponents(byte[] data, params byte[] ids)
    {
        byte[] result = (byte[])data.Clone();
        int sof = FindSegment(result, JpegConstants.Markers.SOF0);
        int sos = FindSegment(result, JpegConstants.Markers.SOS);
        Assert.Equal(ids.Length, result[sof + 9]);
        Assert.Equal(ids.Length, result[sos + 4]);
        for (int i = 0; i < ids.Length; i++)
        {
            result[sof + 10 + (3 * i)] = ids[i];
            result[sos + 5 + (2 * i)] = ids[i];
        }

        return result;
    }

    private static byte[] EncodeTestJpeg(JpegColorType colorType)
    {
        using var image = new Image<Rgba32>(32, 24);
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                image[x, y] = new Rgba32((byte)(x * 8), (byte)(y * 10), (byte)((x + y) * 4));
            }
        }

        using var ms = new MemoryStream();
        image.SaveAsJpeg(ms, new JpegEncoder { ColorType = colorType, Quality = 90 });
        return ms.ToArray();
    }

    // The IPTC data set 2:80 (Byline) with the value "abc".
    private static readonly byte[] BylineDataSet = { 0x1C, 0x02, 0x50, 0x00, 0x03, (byte)'a', (byte)'b', (byte)'c' };

    public static TheoryData<string, byte[]> BlockBeforeIptcData { get; } = new()
    {
        { "no block", Array.Empty<byte>() },
        { "even data", ImageResourceBlock(0x03ED, 0, new byte[] { 1, 2 }) },
        { "odd data", ImageResourceBlock(0x03ED, 0, new byte[] { 1, 2, 3 }) },
        { "odd data without its pad byte", ImageResourceBlock(0x03ED, 0, new byte[] { 1, 2, 3 }).AsSpan(0, 15).ToArray() },
        { "no data", ImageResourceBlock(0x03ED, 0, Array.Empty<byte>()) },
        { "odd name", ImageResourceBlock(0x03ED, 3, new byte[] { 1, 2 }) },
        { "even name", ImageResourceBlock(0x03ED, 4, new byte[] { 1, 2 }) },
        { "longest name", ImageResourceBlock(0x03ED, 255, new byte[] { 1 }) },
        { "empty IPTC", ImageResourceBlock(0x0404, 0, Array.Empty<byte>()) },
    };

    // The name with its length byte, and the data, are each padded to an even size.
    [Theory]
    [MemberData(nameof(BlockBeforeIptcData))]
    public void App13_IptcAfterAnotherResourceBlock_IsRead(string description, byte[] block)
    {
        Assert.NotNull(description);
        byte[] file = InsertApp13(EncodeSmallJpeg(), Photoshop(block, ImageResourceBlock(0x0404, 0, BylineDataSet)));

        using Image<Rgba32> image = Image.Load<Rgba32>(file);

        Assert.Equal("abc", Assert.Single(image.Metadata.IptcProfile.GetValues(IptcTag.Byline)).Value);
        Assert.Equal("abc", Assert.Single(Image.Identify(file).Metadata.IptcProfile.GetValues(IptcTag.Byline)).Value);
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(-12)]
    [InlineData(-1)]
    [InlineData(9)]
    [InlineData(int.MaxValue - 5)]
    [InlineData(int.MaxValue)]
    public async Task App13_ResourceDataLengthOutsideSegment_DropsTheIptcProfile(int length)
    {
        byte[] jpeg = EncodeSmallJpeg();
        foreach (int id in new[] { 0x0404, 0x03ED })
        {
            byte[] block = ImageResourceBlock(id, 0, BylineDataSet);
            BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(8), length);

            Assert.False(await DecodesWithIptc(jpeg, Photoshop(block)));
        }
    }

    // Corrupt or cut Photoshop resources cost the image its IPTC profile at most (#463).
    [Fact]
    public async Task App13_AnyCorruptByteOrTruncation_StillDecodes()
    {
        byte[] jpeg = EncodeSmallJpeg();
        byte[] beforeIptc = ImageResourceBlock(0x03ED, 2, new byte[] { 1, 2, 3 });
        byte[] iptc = ImageResourceBlock(0x0404, 3, BylineDataSet);

        // The last block holds an EOI marker. A decoder that leaves the stream inside the segment ends the image there.
        byte[] segment = Photoshop(beforeIptc, iptc, ImageResourceBlock(0x03EE, 0, new byte[] { 0xFF, JpegConstants.Markers.EOI }));
        int iptcEnd = Photoshop(beforeIptc, iptc).Length;

        for (int length = 0; length <= segment.Length; length++)
        {
            Assert.Equal(length >= iptcEnd, await DecodesWithIptc(jpeg, segment.AsSpan(0, length).ToArray()));
        }

        for (int i = 0; i < segment.Length; i++)
        {
            foreach (byte value in new byte[] { 0x00, 0x7F, 0x80, 0xFF })
            {
                byte[] corrupt = (byte[])segment.Clone();
                corrupt[i] = value;
                await DecodesWithIptc(jpeg, corrupt);
            }
        }
    }

    // A Photoshop resource that does not fit in one segment continues in the next one, right after its identifier (#467).
    [Fact]
    public async Task App13_ResourceBlocksSplitAtAnyByte_AreJoined()
    {
        byte[] jpeg = EncodeSmallJpeg();
        byte[] blocks = Photoshop(
            ImageResourceBlock(0x03ED, 2, new byte[] { 1, 2, 3 }),
            ImageResourceBlock(0x0404, 3, BylineDataSet),
            ImageResourceBlock(0x03EE, 0, new byte[] { 4, 5 })).AsSpan(Photoshop().Length).ToArray();

        for (int first = 4; first < blocks.Length; first++)
        {
            Assert.True(await DecodesWithIptc(jpeg, SplitPhotoshop(blocks, first)));
            Assert.True(await DecodesWithIptc(jpeg, SplitPhotoshop(blocks, first, first + 1, first + 1)));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public async Task App13_IptcOverSeveralFullSegments_IsRead(int segmentCount)
    {
        const int SegmentData = 65535 - 2 - 14;
        var iptc = new IptcProfile();
        for (int i = 0; i < segmentCount * 5; i++)
        {
            iptc.SetValue(IptcTag.Keywords, new string((char)('a' + i), 12000), strict: false);
        }

        iptc.UpdateData();
        byte[] block = LargeIptcBlock(iptc.Data);
        Assert.InRange(block.Length, ((segmentCount - 1) * SegmentData) + 1, segmentCount * SegmentData);
        int[] splits = new int[segmentCount - 1];
        for (int i = 0; i < splits.Length; i++)
        {
            splits[i] = (i + 1) * SegmentData;
        }

        // Another marker between the parts does not end the profile, as for an EXIF or ICC profile.
        byte[][] segments = SplitPhotoshop(block, splits);
        var withOthers = new List<byte[]>();
        foreach (byte[] segment in segments)
        {
            withOthers.Add(segment);
            withOthers.Add(new byte[] { (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', (byte)'_', (byte)'C', (byte)'M', 0 });
        }

        foreach (byte[][] content in new[] { segments, withOthers.ToArray() })
        {
            byte[] file = InsertApp13(EncodeSmallJpeg(), content);
            using Image<Rgba32> image = Image.Load<Rgba32>(file);
            using Image<Rgba32> nonSeekable = await Image.LoadAsync<Rgba32>(
                new NonSeekableStream(new MemoryStream(file)),
                TestContext.Current.CancellationToken);

            Assert.Equal(iptc.Data, image.Metadata.IptcProfile.Data);
            Assert.Equal(iptc.Values, image.Metadata.IptcProfile.Values);
            Assert.Equal(iptc.Data, nonSeekable.Metadata.IptcProfile.Data);
            Assert.Equal(iptc.Data, Image.Identify(file).Metadata.IptcProfile.Data);
        }
    }

    public static TheoryData<string, byte[][], string> SeparateApp13Segments { get; } = BuildSeparateApp13Segments();

    // A segment that starts with a resource block does not continue the one before it.
    [Theory]
    [MemberData(nameof(SeparateApp13Segments))]
    public async Task App13_SegmentsThatStartWithAResourceBlock_AreReadOnTheirOwn(string description, byte[][] segments, string byline)
    {
        Assert.NotNull(description);
        byte[] jpeg = EncodeSmallJpeg();

        Assert.Equal(byline is not null, await DecodesWithIptc(jpeg, segments));
        using Image<Rgba32> image = Image.Load<Rgba32>(InsertApp13(jpeg, segments));
        Assert.Equal(byline, image.Metadata.IptcProfile is { } iptc ? Assert.Single(iptc.Values).Value : null);
    }

    [Fact]
    public void App13_SplitIptc_IgnoreMetadata_IsNotRead()
    {
        byte[] file = InsertApp13(EncodeSmallJpeg(), SplitPhotoshop(ImageResourceBlock(0x0404, 0, BylineDataSet), 15));

        using Image image = Image.Load(Configuration.Default, file, new JpegDecoder { IgnoreMetadata = true });

        Assert.Null(image.Metadata.IptcProfile);
    }

    private static TheoryData<string, byte[][], string> BuildSeparateApp13Segments()
    {
        byte[] abc = Photoshop(ImageResourceBlock(0x0404, 0, BylineDataSet));
        byte[] xyz = Photoshop(ImageResourceBlock(0x0404, 0, new byte[] { 0x1C, 0x02, 0x50, 0x00, 0x03, (byte)'x', (byte)'y', (byte)'z' }));
        byte[] other = Photoshop(ImageResourceBlock(0x03ED, 0, new byte[] { 1, 2 }));
        byte[] garbage = Photoshop(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 });
        byte[] oversized = (byte[])abc.Clone();
        BinaryPrimitives.WriteInt32BigEndian(oversized.AsSpan(Photoshop().Length + 8), 40);
        byte[] cut = abc.AsSpan(0, abc.Length - 3).ToArray();

        return new()
        {
            { "two profiles: the last one", new[] { abc, xyz }, "xyz" },
            { "two profiles in one segment: the first one", new[] { Photoshop(abc.AsSpan(14).ToArray(), xyz.AsSpan(14).ToArray()) }, "abc" },
            { "profile, other block", new[] { abc, other }, "abc" },
            { "other block, profile", new[] { other, abc }, "abc" },
            { "size too large, then a profile", new[] { oversized, xyz }, "xyz" },
            { "profile, then a size too large", new[] { abc, oversized }, "abc" },
            { "cut, then a profile", new[] { cut, xyz }, "xyz" },
            { "garbage, then a profile", new[] { garbage, xyz }, "xyz" },
            { "profile, then garbage", new[] { abc, garbage }, "abc" },
            { "size too large, then too little", new[] { oversized, Photoshop(new byte[] { 0 }) }, null },
        };
    }

    private static byte[][] SplitPhotoshop(byte[] blocks, params int[] offsets)
    {
        var segments = new List<byte[]>();
        int start = 0;
        foreach (int offset in offsets)
        {
            int end = Math.Min(offset, blocks.Length);
            segments.Add(Photoshop(blocks.AsSpan(start, end - start).ToArray()));
            start = end;
        }

        segments.Add(Photoshop(blocks.AsSpan(start).ToArray()));
        return segments.ToArray();
    }

    // Unlike ImageResourceBlock, the data may be larger than 65535 bytes.
    private static byte[] LargeIptcBlock(byte[] data)
    {
        byte[] block = new byte[12 + data.Length + (data.Length & 1)];
        ImageResourceBlock(0x0404, 0, Array.Empty<byte>()).CopyTo(block, 0);
        BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(8), data.Length);
        data.CopyTo(block, 12);
        return block;
    }

    // Asserts that the segments do not change the pixels, and returns whether an IPTC profile was read.
    private static async Task<bool> DecodesWithIptc(byte[] jpeg, params byte[][] app13)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] file = InsertApp13(jpeg, app13);

        using Image<Rgba32> expected = Image.Load<Rgba32>(jpeg);
        using Image<Rgba32> image = Image.Load<Rgba32>(file);
        using Image<Rgba32> asyncImage = await Image.LoadAsync<Rgba32>(new MemoryStream(file), cancellationToken);
        IImageInfo info = Image.Identify(file);
        IImageInfo asyncInfo = await Image.IdentifyAsync(new MemoryStream(file), cancellationToken);

        ImageComparer.Exact.VerifySimilarity(expected, image);
        ImageComparer.Exact.VerifySimilarity(expected, asyncImage);
        Assert.Equal(expected.Size(), info.Size());
        Assert.Equal(expected.Size(), asyncInfo.Size());

        bool hasIptc = image.Metadata.IptcProfile is not null;
        Assert.Equal(hasIptc, asyncImage.Metadata.IptcProfile is not null);
        Assert.Equal(hasIptc, info.Metadata.IptcProfile is not null);
        Assert.Equal(hasIptc, asyncInfo.Metadata.IptcProfile is not null);
        return hasIptc;
    }

    private static byte[] EncodeSmallJpeg()
    {
        using var image = new Image<Rgba32>(8, 8, new Rgba32(200, 100, 50));
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return stream.ToArray();
    }

    private static byte[] InsertApp13(byte[] jpeg, params byte[][] contents)
    {
        var segments = new List<byte>();
        foreach (byte[] content in contents)
        {
            int length = content.Length + 2;
            segments.AddRange(new byte[] { JpegConstants.Markers.XFF, JpegConstants.Markers.APP13, (byte)(length >> 8), (byte)length });
            segments.AddRange(content);
        }

        return Insert(jpeg, 2, segments.ToArray());
    }

    private static byte[] Photoshop(params byte[][] blocks)
    {
        var content = new List<byte>(ProfileResolver.AdobePhotoshopApp13Marker.ToArray());
        foreach (byte[] block in blocks)
        {
            content.AddRange(block);
        }

        return content.ToArray();
    }

    private static byte[] ImageResourceBlock(int id, byte nameLength, byte[] data)
    {
        var block = new List<byte> { (byte)'8', (byte)'B', (byte)'I', (byte)'M', (byte)(id >> 8), (byte)id, nameLength };
        block.AddRange(new byte[nameLength]);
        if (block.Count % 2 != 0)
        {
            block.Add(0);
        }

        block.AddRange(new byte[] { 0, 0, (byte)(data.Length >> 8), (byte)data.Length });
        block.AddRange(data);
        if (block.Count % 2 != 0)
        {
            block.Add(0);
        }

        return block.ToArray();
    }

    // Returns the offset just past the marker segment (FF xx + length) starting at the given offset.
    private static int SegmentEnd(byte[] data, int offset)
    {
        Assert.Equal(JpegConstants.Markers.XFF, data[offset]);
        return offset + 2 + ((data[offset + 2] << 8) | data[offset + 3]);
    }

    private static byte[] Insert(byte[] data, int offset, params byte[] bytes)
    {
        byte[] result = new byte[data.Length + bytes.Length];
        Buffer.BlockCopy(data, 0, result, 0, offset);
        Buffer.BlockCopy(bytes, 0, result, offset, bytes.Length);
        Buffer.BlockCopy(data, offset, result, offset + bytes.Length, data.Length - offset);
        return result;
    }

    // Cancels the token once the given number of bytes has been read.
    private sealed class CancellingStream : MemoryStream
    {
        private readonly long cancelAfter;
        private readonly CancellationTokenSource cts;

        public CancellingStream(byte[] data, long cancelAfter, CancellationTokenSource cts)
            : base(data)
        {
            this.cancelAfter = cancelAfter;
            this.cts = cts;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = base.Read(buffer, offset, count);
            this.CancelIfPast();
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            int read = base.Read(buffer);
            this.CancelIfPast();
            return read;
        }

        public override int ReadByte()
        {
            int read = base.ReadByte();
            this.CancelIfPast();
            return read;
        }

        private void CancelIfPast()
        {
            if (this.Position >= this.cancelAfter)
            {
                this.cts.Cancel();
            }
        }
    }
}
