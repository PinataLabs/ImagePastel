// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.ColorConverters;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

[Trait("Format", "Jpg")]
public class JpegRawDecoderTests
{
    public static TheoryData<string> GrayFiles { get; } = new()
    {
        TestImages.Jpeg.Baseline.Jpeg400,
        TestImages.Jpeg.Baseline.Floorplan,
        "Jpg/baseline/grayscale_sampling22.jpg",
    };

    public static TheoryData<string> RgbFiles { get; } = new()
    {
        TestImages.Jpeg.Baseline.Calliphora,
        TestImages.Jpeg.Baseline.Jpeg420Exif,
        TestImages.Jpeg.Baseline.Jpeg444,
        TestImages.Jpeg.Baseline.Jpeg410,
        TestImages.Jpeg.Baseline.Jpeg411,
        TestImages.Jpeg.Baseline.Jpeg422,
        TestImages.Jpeg.Baseline.Hiyamugi,
        TestImages.Jpeg.Baseline.Lake,
        TestImages.Jpeg.Baseline.JpegRgb,
        TestImages.Jpeg.Progressive.Fb,
        TestImages.Jpeg.Progressive.Festzug,
        TestImages.Jpeg.Progressive.Progress,
        "Jpg/progressive/winter420_noninterleaved.jpg",
        TestImages.Jpeg.Issues.BadRstProgressive518,
    };

    public static TheoryData<string> CmykFiles { get; } = new()
    {
        TestImages.Jpeg.Baseline.Cmyk,
        TestImages.Jpeg.Baseline.YcckSubsample1222,
        TestImages.Jpeg.Baseline.Ycck,
        TestImages.Jpeg.Baseline.MultiScanBaselineCMYK,
    };

    // File, whether it has an Adobe APP14 segment, its transform byte.
    public static TheoryData<string, bool, byte> AdobeFiles { get; } = new()
    {
        { TestImages.Jpeg.Baseline.Calliphora, false, 0 },
        { TestImages.Jpeg.Baseline.Jpeg400, false, 0 },
        { TestImages.Jpeg.Baseline.Lake, true, 1 },
        { TestImages.Jpeg.Baseline.JpegRgb, true, 0 },
        { TestImages.Jpeg.Baseline.Cmyk, true, 0 },
        { TestImages.Jpeg.Baseline.YcckSubsample1222, true, 0 },
        { TestImages.Jpeg.Baseline.Ycck, true, 2 },
        { TestImages.Jpeg.Baseline.MultiScanBaselineCMYK, true, 2 },
    };

    [Theory]
    [MemberData(nameof(GrayFiles))]
    public void Decode_Grayscale_MatchesNormalDecode(string file)
    {
        byte[] bytes = TestFile.Create(file).Bytes;

        JpegRawImage raw = JpegRawDecoder.Decode(bytes, null, TestContext.Current.CancellationToken);
        using Image<Rgb24> normal = Image.Load<Rgb24>(bytes);

        Assert.Equal(1, raw.ComponentCount);
        AssertSizeMatches(raw, normal);
        ReadOnlySpan<byte> samples = raw.Samples.Span;
        for (int y = 0; y < normal.Height; y++)
        {
            Span<Rgb24> row = normal.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(y);
            for (int x = 0; x < normal.Width; x++)
            {
                Assert.Equal(row[x].R, samples[(y * raw.Width) + x]);
                Assert.Equal(row[x].G, row[x].R);
            }
        }
    }

    [Theory]
    [MemberData(nameof(RgbFiles))]
    public void Decode_ThreeComponents_MatchesNormalDecode(string file)
    {
        byte[] bytes = TestFile.Create(file).Bytes;

        JpegRawImage raw = JpegRawDecoder.Decode(bytes, null, TestContext.Current.CancellationToken);
        using Image<Rgb24> normal = Image.Load<Rgb24>(bytes);

        Assert.Equal(3, raw.ComponentCount);
        AssertSizeMatches(raw, normal);
        for (int y = 0; y < normal.Height; y++)
        {
            Span<Rgb24> row = normal.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(y);
            ReadOnlySpan<byte> samples = raw.Samples.Span.Slice(y * raw.Width * 3, raw.Width * 3);
            for (int x = 0; x < normal.Width; x++)
            {
                Assert.Equal(row[x], new Rgb24(samples[x * 3], samples[(x * 3) + 1], samples[(x * 3) + 2]));
            }
        }
    }

    [Theory]
    [MemberData(nameof(CmykFiles))]
    public void Decode_FourComponents_ConvertsToTheNormalDecodesRgb(string file)
    {
        byte[] bytes = TestFile.Create(file).Bytes;

        JpegRawImage raw = JpegRawDecoder.Decode(bytes, null, TestContext.Current.CancellationToken);
        using Image<Rgb24> normal = Image.Load<Rgb24>(bytes);

        Assert.Equal(4, raw.ComponentCount);
        AssertSizeMatches(raw, normal);

        // The library's own CMYK to RGB rule, applied to the stored samples. The planes are padded to a whole
        // vector, as the decoder's row buffers are.
        JpegColorConverterBase converter = JpegColorConverterBase.GetConverter(JpegColorSpace.Cmyk, 8);
        int width = raw.Width;
        int padded = (width + 7) / 8 * 8;
        float[][] planes = { new float[padded], new float[padded], new float[padded], new float[padded] };
        byte[][] rgb = { new byte[padded], new byte[padded], new byte[padded] };
        for (int y = 0; y < normal.Height; y++)
        {
            ReadOnlySpan<byte> samples = raw.Samples.Span.Slice(y * width * 4, width * 4);
            for (int x = 0; x < width; x++)
            {
                for (int k = 0; k < 4; k++)
                {
                    planes[k][x] = samples[(x * 4) + k];
                }
            }

            var values = new JpegColorConverterBase.ComponentValues(4, planes[0], planes[1], planes[2], planes[3]);
            converter.ConvertToRgbInplace(values);
            for (int k = 0; k < 3; k++)
            {
                SimdUtils.NormalizedFloatToByteSaturate(planes[k], rgb[k]);
            }

            Span<Rgb24> row = normal.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(y);
            for (int x = 0; x < width; x++)
            {
                var fromRaw = new Rgb24(rgb[0][x], rgb[1][x], rgb[2][x]);
                Assert.True(row[x] == fromRaw, $"{file} ({x},{y}): normal {row[x]}, from raw {fromRaw}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(AdobeFiles))]
    public void Decode_ReportsTheAdobeMarker(string file, bool hasAdobe, byte transform)
    {
        JpegRawImage raw = JpegRawDecoder.Decode(TestFile.Create(file).Bytes, null, TestContext.Current.CancellationToken);

        Assert.Equal(hasAdobe, raw.HasAdobeMarker);
        Assert.Equal(transform, raw.AdobeTransform);
    }

    [Fact]
    public void Decode_Cmyk_ReturnsTheStoredSamples()
    {
        // cmyk.jpg is Adobe CMYK, transform 0: the samples are the file's own, which are inverted, so 255 is no ink.
        JpegRawImage raw = JpegRawDecoder.Decode(TestFile.Create(TestImages.Jpeg.Baseline.Cmyk).Bytes, null, TestContext.Current.CancellationToken);

        Assert.Equal(4, raw.ComponentCount);
        Assert.True(raw.HasAdobeMarker);
        Assert.Equal(0, raw.AdobeTransform);
        Assert.Equal(414 * 900 * 4, raw.Samples.Length);
    }

    [Fact]
    public void Decode_Stream_MatchesSpan()
    {
        byte[] bytes = TestFile.Create(TestImages.Jpeg.Baseline.Ycck).Bytes;

        JpegRawImage fromSpan = JpegRawDecoder.Decode(bytes, null, TestContext.Current.CancellationToken);
        using var stream = new MemoryStream(bytes);
        JpegRawImage fromStream = JpegRawDecoder.Decode(stream, null, TestContext.Current.CancellationToken);

        Assert.True(fromSpan.Samples.Span.SequenceEqual(fromStream.Samples.Span));
        Assert.Equal(fromSpan.AdobeTransform, fromStream.AdobeTransform);
    }

    [Fact]
    public void Decode_TwelveBit_ThrowsNotSupported()
        => Assert.Throws<NotSupportedException>(() => JpegRawDecoder.Decode(TestFile.Create(TestImages.Jpeg.Baseline.Testorig12bit).Bytes, null, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData("Jpg/baseline/lossless.jpg")]
    [InlineData("Jpg/baseline/arithmetic_coding.jpg")]
    [InlineData("Jpg/progressive/arithmetic_progressive.jpg")]
    public void Decode_LosslessAndArithmetic_ThrowNotSupported(string file)
        => Assert.Throws<NotSupportedException>(() => JpegRawDecoder.Decode(TestFile.Create(file).Bytes, null, TestContext.Current.CancellationToken));

    [Fact]
    public void Decode_MoreSamplesThanMaxSamples_ThrowsInvalidMemoryOperation()
    {
        byte[] bytes = TestFile.Create(TestImages.Jpeg.Baseline.YcckSubsample1222).Bytes;

        Assert.Throws<PinataLabs.ImagePastel.Memory.InvalidMemoryOperationException>(
            () => JpegRawDecoder.Decode(bytes, new JpegRawDecoderOptions { MaxSamples = (400 * 290 * 4) - 1 }, TestContext.Current.CancellationToken));
        Assert.Equal(4, JpegRawDecoder.Decode(bytes, new JpegRawDecoderOptions { MaxSamples = 400 * 290 * 4 }, TestContext.Current.CancellationToken).ComponentCount);
    }

    [Fact]
    public void Decode_CancelledToken_ThrowsOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        byte[] bytes = TestFile.Create(TestImages.Jpeg.Baseline.Calliphora).Bytes;

        Assert.Throws<OperationCanceledException>(() => JpegRawDecoder.Decode(bytes, null, cts.Token));
    }

    [Fact]
    public void Decode_NotAJpeg_ThrowsInvalidImageContent()
        => Assert.Throws<InvalidImageContentException>(() => JpegRawDecoder.Decode(new byte[] { 1, 2, 3, 4, 5, 6 }, null, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData(TestImages.Jpeg.Baseline.Jpeg420Small)]
    [InlineData(TestImages.Jpeg.Baseline.YcckSubsample1222)]
    [InlineData(TestImages.Jpeg.Baseline.JpegRgb)]
    [InlineData(TestImages.Jpeg.Progressive.Fb)]
    [InlineData(TestImages.Jpeg.Baseline.Jpeg400)]
    public void Decode_MutatedFile_OnlyThrowsAllowedExceptions(string file)
    {
        byte[] original = TestFile.Create(file).Bytes;
        var random = new Random(442);

        for (int i = 0; i < 400; i++)
        {
            byte[] mutated = (byte[])original.Clone();
            int edits = 1 + random.Next(4);
            for (int e = 0; e < edits; e++)
            {
                // Bias half of the edits toward the headers, where the frame and tables live.
                int position = random.Next(2) == 0 ? random.Next(Math.Min(mutated.Length, 700)) : random.Next(mutated.Length);
                mutated[position] = (byte)random.Next(256);
            }

            if (i % 5 == 0)
            {
                Array.Resize(ref mutated, random.Next(mutated.Length));
            }

            Exception exception = Record.Exception(() => JpegRawDecoder.Decode(mutated, new JpegRawDecoderOptions { MaxSamples = 1 << 24 }, TestContext.Current.CancellationToken));

            // A mutation can make the frame a valid feature this decoder does not read, such as 12-bit or two components.
            Assert.True(
                exception is null or InvalidImageContentException or PinataLabs.ImagePastel.Memory.InvalidMemoryOperationException or NotSupportedException,
                $"{file} mutation {i}: {exception}");
        }
    }

    // Calliphora's baseline working buffers fit in 1 MB and only its 2.9 MB of samples do not. Festzug is progressive,
    // so its coefficient buffers pass the limit first. Both must throw the same exception.
    [Theory]
    [InlineData(TestImages.Jpeg.Baseline.Calliphora)]
    [InlineData(TestImages.Jpeg.Progressive.Festzug)]
    public void Decode_SamplesAboveTheAllocationLimit_ThrowInvalidMemoryOperation(string file)
    {
        Configuration configuration = Configuration.Default.Clone();
        configuration.MemoryAllocator = PinataLabs.ImagePastel.Memory.MemoryAllocator.Create(new PinataLabs.ImagePastel.Memory.MemoryAllocatorOptions { AllocationLimitMegabytes = 1 });
        var options = new JpegRawDecoderOptions { Configuration = configuration };

        Assert.Throws<PinataLabs.ImagePastel.Memory.InvalidMemoryOperationException>(() => JpegRawDecoder.Decode(TestFile.Create(file).Bytes, options, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(TestImages.Jpeg.Baseline.Calliphora, 1)]
    [InlineData(TestImages.Jpeg.Baseline.Jpeg400, 0)]
    [InlineData(TestImages.Jpeg.Baseline.Lake, 1)]
    [InlineData(TestImages.Jpeg.Baseline.JpegRgb, 0)]
    [InlineData(TestImages.Jpeg.Baseline.Cmyk, 0)]
    [InlineData(TestImages.Jpeg.Baseline.Ycck, 2)]
    public void Decode_ReportsTheAppliedColorTransform(string file, byte colorTransform)
        => Assert.Equal(colorTransform, JpegRawDecoder.Decode(TestFile.Create(file).Bytes, null, TestContext.Current.CancellationToken).ColorTransform);

    [Fact]
    public void Decode_AllZeroAdobeSegment_IsReportedAbsentAndConverted()
    {
        byte[] jfif = TestFile.Create(TestImages.Jpeg.Baseline.Calliphora).Bytes;
        JpegRawImage plain = JpegRawDecoder.Decode(jfif, null, TestContext.Current.CancellationToken);

        JpegRawImage allZero = JpegRawDecoder.Decode(WithApp14(jfif, AdobeSegment(version: 0, transform: 0)), null, TestContext.Current.CancellationToken);
        JpegRawImage transformZero = JpegRawDecoder.Decode(WithApp14(jfif, AdobeSegment(version: 100, transform: 0)), null, TestContext.Current.CancellationToken);

        Assert.False(allZero.HasAdobeMarker);
        Assert.Equal(1, allZero.ColorTransform);
        Assert.True(allZero.Samples.Span.SequenceEqual(plain.Samples.Span));

        Assert.True(transformZero.HasAdobeMarker);
        Assert.Equal(0, transformZero.AdobeTransform);
        Assert.Equal(0, transformZero.ColorTransform);
        Assert.False(transformZero.Samples.Span.SequenceEqual(plain.Samples.Span));
    }

    // APP14 segments with other data. Two are long enough to hold an Adobe segment, and one is too short.
    [Theory]
    [InlineData(TestImages.Jpeg.Baseline.Ycck, "Other-data-14.")]
    [InlineData(TestImages.Jpeg.Baseline.Ycck, "NotAdobe-012")]
    [InlineData(TestImages.Jpeg.Baseline.Ycck, "Adob")]
    [InlineData(TestImages.Jpeg.Baseline.JpegRgb, "Other-data-14.")]
    [InlineData(TestImages.Jpeg.Baseline.JpegRgb, "NotAdobe-012")]
    [InlineData(TestImages.Jpeg.Baseline.JpegRgb, "Adob")]
    public void OtherApp14AfterAdobe_LeavesTheAdobeSegmentInEffect(string file, string otherData)
    {
        byte[] original = TestFile.Create(file).Bytes;
        int frame = FindFrameHeader(original);
        byte[] other = [0xFF, 0xEE, 0x00, (byte)(otherData.Length + 2), .. Encoding.ASCII.GetBytes(otherData)];
        byte[] changed = [.. original.AsSpan(0, frame), .. other, .. original.AsSpan(frame)];

        JpegRawImage expected = JpegRawDecoder.Decode(original, null, TestContext.Current.CancellationToken);
        JpegRawImage actual = JpegRawDecoder.Decode(changed, null, TestContext.Current.CancellationToken);

        Assert.True(expected.HasAdobeMarker);
        Assert.True(actual.HasAdobeMarker);
        Assert.Equal(expected.AdobeTransform, actual.AdobeTransform);
        Assert.Equal(expected.ColorTransform, actual.ColorTransform);
        Assert.True(actual.Samples.Span.SequenceEqual(expected.Samples.Span), "The samples differ.");

        using Image<Rgb24> expectedImage = Image.Load<Rgb24>(original);
        using Image<Rgb24> actualImage = Image.Load<Rgb24>(changed);
        ImageComparer.Exact.VerifySimilarity(expectedImage, actualImage);
    }

    [Fact]
    public void Decode_TwoAdobeSegments_UsesTheLastOne()
    {
        byte[] jfif = TestFile.Create(TestImages.Jpeg.Baseline.Calliphora).Bytes;

        JpegRawImage raw = JpegRawDecoder.Decode(WithApp14(jfif, AdobeSegment(100, 0), AdobeSegment(100, 1)), null, TestContext.Current.CancellationToken);

        Assert.True(raw.HasAdobeMarker);
        Assert.Equal(1, raw.AdobeTransform);
        Assert.Equal(1, raw.ColorTransform);
    }

    [Fact]
    public void Decode_NonSeekableStream_MatchesSpanAndIsReadToItsEnd()
    {
        byte[] bytes = TestFile.Create(TestImages.Jpeg.Progressive.Fb).Bytes;
        JpegRawImage fromSpan = JpegRawDecoder.Decode(bytes, null, TestContext.Current.CancellationToken);

        using var inner = new MemoryStream(bytes);
        JpegRawImage fromStream = JpegRawDecoder.Decode(new NonSeekableStream(inner), null, TestContext.Current.CancellationToken);

        Assert.True(fromSpan.Samples.Span.SequenceEqual(fromStream.Samples.Span));
        Assert.Equal(bytes.Length, inner.Position);
    }

    // A wide frame whose working buffers pass a 1 MB limit: disposing the half-built converter must not hide the
    // InvalidMemoryOperationException. Image.Load wraps it, as it does for every decoder.
    [Theory]
    [InlineData(40000, 8, true)]
    [InlineData(40000, 8, false)]
    [InlineData(61681, 16, true)]
    public void Decode_WorkingBufferAboveTheAllocationLimit_ThrowsInvalidMemoryOperation(int width, int height, bool grey)
    {
        using var encoded = new MemoryStream();
        using (var image = new Image<Rgb24>(width, height))
        {
            image.SaveAsJpeg(encoded, new JpegEncoder { ColorType = grey ? JpegColorType.Luminance : JpegColorType.YCbCrRatio444 });
        }

        byte[] bytes = encoded.ToArray();
        Configuration configuration = Configuration.Default.Clone();
        configuration.MemoryAllocator = PinataLabs.ImagePastel.Memory.MemoryAllocator.Create(new PinataLabs.ImagePastel.Memory.MemoryAllocatorOptions { AllocationLimitMegabytes = 1 });

        Assert.Throws<PinataLabs.ImagePastel.Memory.InvalidMemoryOperationException>(
            () => JpegRawDecoder.Decode(bytes, new JpegRawDecoderOptions { Configuration = configuration }, TestContext.Current.CancellationToken));
        InvalidImageContentException wrapped = Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgb24>(configuration, bytes));
        Assert.IsType<PinataLabs.ImagePastel.Memory.InvalidMemoryOperationException>(wrapped.InnerException);
    }

    [Fact]
    public void Decode_SeekableStream_ReadsFromItsPositionAndStopsAfterTheEndOfImageMarker()
    {
        byte[] jpeg = TestFile.Create(TestImages.Jpeg.Baseline.Calliphora).Bytes;
        byte[] padded = new byte[7 + jpeg.Length + 9];
        jpeg.CopyTo(padded, 7);

        using var stream = new MemoryStream(padded) { Position = 7 };
        JpegRawImage raw = JpegRawDecoder.Decode(stream, null, TestContext.Current.CancellationToken);

        Assert.Equal(raw.Width * raw.Height * 3, raw.Samples.Length);
        Assert.Equal(7 + jpeg.Length, stream.Position);
    }

    private static byte[] AdobeSegment(short version, byte transform)
        => new byte[] { 0xFF, 0xEE, 0x00, 0x0E, (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', (byte)(version >> 8), (byte)version, 0, 0, 0, 0, transform };

    // Steps over whole segments, because an Exif thumbnail has markers of its own.
    private static int FindFrameHeader(byte[] jpeg)
    {
        int position = 2;
        while (jpeg[position + 1] is not (0xC0 or 0xC1 or 0xC2))
        {
            position += 2 + ((jpeg[position + 2] << 8) | jpeg[position + 3]);
        }

        return position;
    }

    // Inserts the segments right after SOI.
    private static byte[] WithApp14(byte[] jpeg, params byte[][] segments)
    {
        using var result = new MemoryStream();
        result.Write(jpeg, 0, 2);
        foreach (byte[] segment in segments)
        {
            result.Write(segment, 0, segment.Length);
        }

        result.Write(jpeg, 2, jpeg.Length - 2);
        return result.ToArray();
    }

    private static void AssertSizeMatches(JpegRawImage raw, Image<Rgb24> normal)
    {
        Assert.Equal(normal.Width, raw.Width);
        Assert.Equal(normal.Height, raw.Height);
        Assert.Equal(raw.Width * raw.Height * raw.ComponentCount, raw.Samples.Length);
    }
}
