// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Tests.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

public partial class LosslessScanDecoderTests
{
    private const string RestartImage = "gray8-psv4-restart1";

    public static readonly TheoryData<string, byte[]> BrokenHuffmanTables = new()
    {
        // Each payload is a whole DHT segment for table 0: sixteen code counts, then the symbols.
        { "three codes of one bit", HuffmanTable(new byte[] { 3 }, 0, 1, 2) },
        { "more 16-bit codes than fit", HuffmanTable(new byte[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 3 }, Enumerable.Range(0, 18).Select(i => (byte)(i % 17)).ToArray()) },
        { "difference category 17", HuffmanTable(new byte[] { 1, 1 }, 0, 17) },
        { "no codes", HuffmanTable(Array.Empty<byte>()) },
        { "scan uses a code the table lacks", HuffmanTable(new byte[] { 1 }, 0) },
    };

    [Theory]
    [MemberData(nameof(BrokenHuffmanTables))]
    public void BrokenHuffmanTable_ThrowsInvalidImageContent(string reason, byte[] table)
    {
        byte[] jpeg = ReplaceSegment(ReadImage(RestartImage), JpegConstants.Markers.DHT, table);

        Exception exception = Record.Exception(() => DecodeAndDispose(jpeg));

        Assert.True(exception is InvalidImageContentException, $"{reason}: {exception}");
    }

    [Fact]
    public void UndefinedHuffmanTable_ThrowsInvalidImageContent()
    {
        // The last three scan header bytes are Ss, Se and Ah/Al. The byte before them selects the table.
        byte[] jpeg = ReadImage(RestartImage);
        int scanHeader = FindSegment(jpeg, JpegConstants.Markers.SOS);
        jpeg = Patch(jpeg, scanHeader + 6, 0x10);

        Assert.Throws<InvalidImageContentException>(() => DecodeAndDispose(jpeg));
    }

    [Theory]
    [InlineData(1, JpegConstants.Markers.RST0 + 2)]
    [InlineData(1, JpegConstants.Markers.RST0)]
    [InlineData(0, JpegConstants.Markers.RST0 + 1)]
    [InlineData(8, JpegConstants.Markers.RST0 + 1)]
    [InlineData(3, JpegConstants.Markers.EOI)]
    public void RestartMarkerOutOfSequence_ThrowsInvalidImageContent(int restartIndex, byte replacement)
    {
        byte[] jpeg = ReadImage(RestartImage);
        int[] restarts = FindRestartMarkers(jpeg);
        Assert.Equal(28, restarts.Length);
        jpeg = Patch(jpeg, restarts[restartIndex] + 1, replacement);

        Assert.Throws<InvalidImageContentException>(() => DecodeAndDispose(jpeg));
    }

    [Fact]
    public void RestartIntervalOfPartRows_ThrowsInvalidImageContent()
    {
        // ITU T.81 H.1.1: the interval must be a whole number of MCU rows. The image is 37 samples wide.
        byte[] jpeg = ReadImage(RestartImage);
        jpeg = Patch(jpeg, FindSegment(jpeg, JpegConstants.Markers.DRI) + 4, 0, 5);

        Assert.Throws<InvalidImageContentException>(() => DecodeAndDispose(jpeg));
    }

    [Theory]
    [InlineData(65535, 65535)]
    [InlineData(16385, 16384)]
    public void OversizeFrame_ThrowsInvalidMemoryOperation_BeforeAllocatingSamples(int width, int height)
    {
        byte[] jpeg = ReadImage(RestartImage);
        jpeg = Patch(jpeg, FindSegment(jpeg, JpegConstants.Markers.SOF3) + 5, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width);

        var allocator = new TestMemoryAllocator();
        allocator.EnableNonThreadSafeLogging();
        var configuration = new Configuration { MemoryAllocator = allocator };

        Assert.Throws<InvalidMemoryOperationException>(() => DecodeAndDispose(jpeg, configuration));
        Assert.DoesNotContain(allocator.AllocationLog, request => request.ElementType == typeof(ushort));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(17)]
    public void PrecisionOutOfRange_ThrowsInvalidImageContent(byte precision)
    {
        byte[] jpeg = ReadImage(RestartImage);
        jpeg = Patch(jpeg, FindSegment(jpeg, JpegConstants.Markers.SOF3) + 4, precision);

        Assert.Throws<InvalidImageContentException>(() => DecodeAndDispose(jpeg));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(8, 0)]
    [InlineData(4, 8)]
    public void PredictorOrPointTransformOutOfRange_ThrowsInvalidImageContent(byte predictor, byte pointTransform)
    {
        byte[] jpeg = ReadImage(RestartImage);
        int scanHeader = FindSegment(jpeg, JpegConstants.Markers.SOS);
        jpeg = Patch(jpeg, scanHeader + 7, predictor, 0, pointTransform);

        Assert.Throws<InvalidImageContentException>(() => DecodeAndDispose(jpeg));
    }

    [Fact]
    public void DctFrame_ThrowsInvalidImageContent()
    {
        byte[] jpeg = TestFile.Create(TestImages.Jpeg.Baseline.Jpeg400).Bytes;

        Assert.Throws<InvalidImageContentException>(() => DecodeAndDispose(jpeg));
    }

    [Theory]
    [InlineData(JpegConstants.Markers.SOF7)]
    [InlineData(JpegConstants.Markers.SOF11)]
    [InlineData(JpegConstants.Markers.SOF15)]
    public void DifferentialAndArithmeticLosslessFrames_ThrowNotSupported(byte frameMarker)
    {
        byte[] jpeg = ReadImage(RestartImage);
        jpeg = Patch(jpeg, FindSegment(jpeg, JpegConstants.Markers.SOF3) + 1, frameMarker);

        Assert.Throws<NotSupportedException>(() => DecodeAndDispose(jpeg));
    }

    [Fact]
    public void CancelledToken_ThrowsOperationCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => Decode(ReadImage(RestartImage), cancellation.Token));
    }

    [Fact]
    public void TruncatedScan_LeavesTheRemainingSamplesZero()
    {
        byte[] jpeg = ReadImage("gray8-psv1");
        Pnm source = Pnm.Read("gray8.pgm");
        int scanData = FindSegment(jpeg, JpegConstants.Markers.SOS) + 10;
        int half = scanData + ((jpeg.Length - scanData) / 2);

        using LosslessJpegFrame frame = Decode(jpeg.AsSpan(0, half).ToArray(), TestContext.Current.CancellationToken);

        Assert.Equal(source.Samples.AsSpan(0, source.Width).ToArray(), frame.Samples.DangerousGetRowSpan(0).ToArray());
        Assert.All(frame.Samples.DangerousGetRowSpan(source.Height - 1).ToArray(), sample => Assert.Equal(0, sample));
        Assert.False(frame.IsComplete);
    }

    [Theory]
    [MemberData(nameof(CjpegImages))]
    public void IsComplete_WholeFile_IsTrue(string name)
    {
        using LosslessJpegFrame frame = Decode(ReadImage(name), TestContext.Current.CancellationToken);

        Assert.True(frame.IsComplete);
    }

    // The file codes its three components in three scans. Ending it at the last scan's header leaves the
    // first two scans whole, so no scan is cut short. Entropy-coded data cannot hold FF DA.
    [Fact]
    public void IsComplete_ComponentWithNoScan_IsFalse()
    {
        byte[] jpeg = ReadImage("rgb8-noninterleaved");
        int lastScan = jpeg.AsSpan().LastIndexOf(new byte[] { JpegConstants.Markers.XFF, JpegConstants.Markers.SOS });

        using LosslessJpegFrame frame = Decode(jpeg.AsSpan(0, lastScan).ToArray(), TestContext.Current.CancellationToken);

        Assert.False(frame.IsComplete);
    }

    // The end-of-image marker is two bytes, so every shorter cut loses entropy-coded data or a whole scan.
    [Theory]
    [InlineData("gray8-psv1")]
    [InlineData(RestartImage)]
    [InlineData("gray16-psv7-pt15")]
    [InlineData("rgb8-noninterleaved")]
    [InlineData("h2v2-psv6-restart1")]
    public void IsComplete_FileCutAtAnyLength_IsFalseOrTheDecodeThrows(string name)
    {
        byte[] jpeg = ReadImage(name);
        for (int length = 0; length < jpeg.Length - 2; length++)
        {
            LosslessJpegFrame frame = null;
            byte[] cut = jpeg.AsSpan(0, length).ToArray();
            Exception exception = Record.Exception(() => frame = Decode(cut, TestContext.Current.CancellationToken));
            using (frame)
            {
                Assert.True(exception is InvalidImageContentException || frame is { IsComplete: false }, $"Length {length}: {exception}");
            }
        }
    }

    [Theory]
    [InlineData(RestartImage)]
    [InlineData("rgb8-partial")]
    [InlineData("gray16-psv7-pt15")]
    [InlineData("h2v2-psv6-restart1")]
    public void TruncatedAtAnyLength_ThrowsOnlyInvalidImageContent(string name)
    {
        byte[] jpeg = ReadImage(name);
        for (int length = 0; length < jpeg.Length; length++)
        {
            byte[] truncated = jpeg.AsSpan(0, length).ToArray();
            Exception exception = Record.Exception(() => DecodeAndDispose(truncated));

            Assert.True(exception is null or InvalidImageContentException, $"Length {length}: {exception}");
        }
    }

    [Theory]
    [InlineData(RestartImage)]
    [InlineData("rgb8-partial")]
    [InlineData("gray16-psv7-pt15")]
    [InlineData("h2v2-psv6-restart1")]
    public void AnyCorruptedByte_ThrowsOnlyTheAllowedExceptions(string name)
    {
        byte[] jpeg = ReadImage(name);
        foreach (byte mask in new byte[] { 0xFF, 0x01, 0x80 })
        {
            for (int i = 0; i < jpeg.Length; i++)
            {
                byte[] corrupted = Patch(jpeg, i, (byte)(jpeg[i] ^ mask));
                Exception exception = Record.Exception(() => DecodeAndDispose(corrupted));

                Assert.True(
                    exception is null or InvalidImageContentException or InvalidMemoryOperationException or NotSupportedException,
                    $"Byte {i} xor {mask:X2}: {exception}");
            }
        }
    }

    [Fact]
    public void ScanDataEndsAtAMarkerWithBytesAfterIt_LeavesTheRemainingSamplesZero()
    {
        byte[] jpeg = ReadImage("gray8-psv1");
        Pnm source = Pnm.Read("gray8.pgm");
        int scanData = FindSegment(jpeg, JpegConstants.Markers.SOS) + 10;
        int half = scanData + ((jpeg.Length - scanData) / 2);
        byte[] cut = jpeg.Take(half).Concat(new byte[] { 0xFF, JpegConstants.Markers.EOI }).Concat(new byte[64]).ToArray();

        using LosslessJpegFrame frame = Decode(cut, TestContext.Current.CancellationToken);

        Assert.Equal(source.Samples.AsSpan(0, source.Width).ToArray(), frame.Samples.DangerousGetRowSpan(0).ToArray());
        Assert.All(frame.Samples.DangerousGetRowSpan(source.Height - 1).ToArray(), sample => Assert.Equal(0, sample));
        Assert.False(frame.IsComplete);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(10)]
    public void RestartIntervalWithoutData_ResumesAtTheNextInterval(int keptBytes)
    {
        const int linesPerInterval = 3;
        const int emptyInterval = 2;
        byte[] jpeg = ReadImage("gray16-psv6-pt2-restart3");
        int[] restarts = FindRestartMarkers(jpeg);
        byte[] cut = jpeg.Take(restarts[emptyInterval - 1] + 2 + keptBytes).Concat(jpeg.Skip(restarts[emptyInterval])).ToArray();

        using LosslessJpegFrame expected = Decode(jpeg, TestContext.Current.CancellationToken);
        using LosslessJpegFrame actual = Decode(cut, TestContext.Current.CancellationToken);

        int lastEmptyLine = (emptyInterval * linesPerInterval) + linesPerInterval - 1;
        Assert.All(actual.Samples.DangerousGetRowSpan(lastEmptyLine).ToArray(), sample => Assert.Equal(0, sample));
        for (int y = 0; y < expected.Height; y++)
        {
            if (y / linesPerInterval != emptyInterval)
            {
                Assert.Equal(expected.Samples.DangerousGetRowSpan(y).ToArray(), actual.Samples.DangerousGetRowSpan(y).ToArray());
            }
        }

        Assert.False(actual.IsComplete);
    }

    [Fact]
    public void LaterScanOfACodedComponent_IsSkipped()
    {
        byte[] jpeg = ReadImage("gray8-psv1");
        int sos = FindSegment(jpeg, JpegConstants.Markers.SOS);
        byte[] emptyScan = jpeg.AsSpan(sos, 10).ToArray();
        byte[] repeated = jpeg.Take(jpeg.Length - 2).Concat(emptyScan).Concat(emptyScan).Concat(jpeg.TakeLast(2)).ToArray();

        using LosslessJpegFrame expected = Decode(jpeg, TestContext.Current.CancellationToken);
        using LosslessJpegFrame actual = Decode(repeated, TestContext.Current.CancellationToken);

        for (int y = 0; y < expected.Height; y++)
        {
            Assert.Equal(expected.Samples.DangerousGetRowSpan(y).ToArray(), actual.Samples.DangerousGetRowSpan(y).ToArray());
        }

        Assert.True(actual.IsComplete);
    }

    [Fact]
    public void WideLineWithoutData_IsNotDecodedToItsEnd()
    {
        // One component of 1000x2 samples with a restart interval of one line. The only code is 16 zero bits, so the
        // zero bits that stand in for missing data keep decoding.
        byte[] jpeg = new byte[] { 0xFF, JpegConstants.Markers.SOI }
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.SOF3, 0, 11, 8, 0, 2, 0x03, 0xE8, 1, 1, 0x11, 0 })
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.DHT, 0, 20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 15 })
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.DRI, 0, 4, 0x03, 0xE8 })
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.SOS, 0, 8, 1, 1, 0, 1, 0, 0 })
            .Concat(new byte[] { 0, 0, 0xFF, JpegConstants.Markers.RST0, 0, 0, 0xFF, JpegConstants.Markers.EOI })
            .ToArray();

        using LosslessJpegFrame frame = Decode(jpeg, TestContext.Current.CancellationToken);

        Assert.All(frame.Samples.DangerousGetRowSpan(0).Slice(500).ToArray(), sample => Assert.Equal(0, sample));
        Assert.All(frame.Samples.DangerousGetRowSpan(1).Slice(500).ToArray(), sample => Assert.Equal(0, sample));
        Assert.False(frame.IsComplete);
    }

    private static void DecodeAndDispose(byte[] jpeg, Configuration configuration = null)
    {
        configuration ??= Configuration.Default;
        using var memoryStream = new MemoryStream(jpeg);
        using var stream = new BufferedReadStream(configuration, memoryStream);
        LosslessScanDecoder.DecodeFrame(configuration, stream, TestContext.Current.CancellationToken).Dispose();
    }

    private static byte[] HuffmanTable(byte[] codeCounts, params byte[] symbols)
    {
        byte[] payload = new byte[17 + symbols.Length];
        codeCounts.CopyTo(payload, 1);
        symbols.CopyTo(payload, 17);
        return payload;
    }

    private static byte[] Patch(byte[] jpeg, int offset, params byte[] bytes)
    {
        byte[] patched = (byte[])jpeg.Clone();
        bytes.CopyTo(patched, offset);
        return patched;
    }

    /// <summary>
    /// Finds a marker segment among those before the first scan's data.
    /// </summary>
    /// <returns>The offset of the segment's 0xFF byte. Its payload starts four bytes later.</returns>
    private static int FindSegment(byte[] jpeg, byte marker)
    {
        int offset = 2;
        while (jpeg[offset + 1] != marker)
        {
            Assert.NotEqual(JpegConstants.Markers.SOS, jpeg[offset + 1]);
            offset += 2 + SegmentLength(jpeg, offset);
        }

        return offset;
    }

    private static int SegmentLength(byte[] jpeg, int offset) => (jpeg[offset + 2] << 8) | jpeg[offset + 3];

    private static byte[] ReplaceSegment(byte[] jpeg, byte marker, byte[] payload)
    {
        int offset = FindSegment(jpeg, marker);
        int end = offset + 2 + SegmentLength(jpeg, offset);
        int length = payload.Length + 2;
        return jpeg.Take(offset)
            .Concat(new byte[] { 0xFF, marker, (byte)(length >> 8), (byte)length })
            .Concat(payload)
            .Concat(jpeg.Skip(end))
            .ToArray();
    }

    private static int[] FindRestartMarkers(byte[] jpeg)
    {
        int scanData = FindSegment(jpeg, JpegConstants.Markers.SOS);
        return Enumerable.Range(scanData, jpeg.Length - scanData - 1)
            .Where(i => jpeg[i] == 0xFF && jpeg[i + 1] is >= JpegConstants.Markers.RST0 and <= JpegConstants.Markers.RST7)
            .ToArray();
    }
}
