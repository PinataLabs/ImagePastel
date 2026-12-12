// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// Loads the same images through the public <see cref="JpegDecoder"/>: Image.Load, Identify and the metadata.
/// </summary>
public partial class LosslessScanDecoderTests
{
    public static TheoryData<string> AllImages
        => new(CjpegImageNames.Concat(SubsampledImageNames.Select(image => image.Name)));

    [Theory]
    [MemberData(nameof(AllImages))]
    public void ImageLoad_MatchesSourceAfterScaling(string name)
    {
        Expected expected = Expected.For(name);

        using Image image = Image.Load(ReadImage(name));

        Assert.Equal(expected.PixelType, image.GetType().GetGenericArguments()[0]);
        Assert.Equal(expected.Width, image.Width);
        Assert.Equal(expected.Height, image.Height);
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                Assert.True(
                    expected.Pixel(x, y).SequenceEqual(GetChannels(image, x, y)),
                    $"{name} ({x}, {y}): expected {string.Join(",", expected.Pixel(x, y))} but was {string.Join(",", GetChannels(image, x, y))}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(AllImages))]
    public void Identify_ReportsSizeAndPixelType(string name)
    {
        Expected expected = Expected.For(name);

        IImageInfo info = Image.Identify(ReadImage(name));

        Assert.Equal(expected.Width, info.Width);
        Assert.Equal(expected.Height, info.Height);
        Assert.Equal(expected.Channels * (expected.Precision > 8 ? 16 : 8), info.PixelType.BitsPerPixel);
    }

    [Theory]
    [MemberData(nameof(AllImages))]
    public void Metadata_ReportsLosslessPrecisionAndPredictor(string name)
    {
        Expected expected = Expected.For(name);

        using Image image = Image.Load(ReadImage(name));
        JpegMetadata decoded = image.Metadata.GetJpegMetadata();
        JpegMetadata identified = Image.Identify(ReadImage(name)).Metadata.GetJpegMetadata();

        foreach (JpegMetadata metadata in new[] { decoded, identified })
        {
            Assert.True(metadata.Lossless);
            Assert.Equal(expected.Precision, metadata.Precision);
            Assert.Equal(expected.Predictor, metadata.Predictor);
            Assert.Equal(expected.Channels == 1 ? JpegColorType.Luminance : JpegColorType.Rgb, metadata.ColorType);
        }
    }

    [Fact]
    public void Metadata_BaselineJpegIsNotLossless()
    {
        using Image image = Image.Load(TestFile.Create(TestImages.Jpeg.Baseline.Jpeg400).Bytes);
        JpegMetadata metadata = image.Metadata.GetJpegMetadata();

        Assert.False(metadata.Lossless);
        Assert.Equal(8, metadata.Precision);
        Assert.Null(metadata.Predictor);
    }

    [Fact]
    public void Metadata_DeepCloneKeepsTheLosslessProperties()
    {
        using Image image = Image.Load(ReadImage("gray16-psv5"));

        var clone = (JpegMetadata)image.Metadata.GetJpegMetadata().DeepClone();

        Assert.True(clone.Lossless);
        Assert.Equal(16, clone.Precision);
        Assert.Equal(5, clone.Predictor);
    }

    [Fact]
    public void ImageLoad_TheOlderLosslessFixtureLoadsAsSixteenBitGray()
    {
        // A 512x512, 16-bit, predictor 1 file that the decoder rejected before lossless support.
        using Image image = Image.Load(TestFile.Create(TestImages.Jpeg.Baseline.Lossless).Bytes);

        Assert.IsType<Image<L16>>(image);
        Assert.Equal((512, 512), (image.Width, image.Height));
        Assert.Equal(1, image.Metadata.GetJpegMetadata().Predictor);
    }

    [Fact]
    public void ImageLoad_ConvertsToAnotherPixelType()
    {
        Pnm source = Pnm.Read("gray8.pgm");

        using Image<Rgba32> image = Image.Load<Rgba32>(ReadImage("gray8-psv1"));

        Assert.Equal(new Rgba32((byte)source.Samples[0], (byte)source.Samples[0], (byte)source.Samples[0], 255), image[0, 0]);
        Assert.Equal(source.Samples[(5 * source.Width) + 3], image[3, 5].R);
    }

    [Fact]
    public void ImageLoad_TruncatedScan_ZeroPadsTheRest()
    {
        byte[] jpeg = ReadImage("gray8-psv1");
        Pnm source = Pnm.Read("gray8.pgm");
        int scanData = FindSegment(jpeg, JpegConstants.Markers.SOS) + 10;
        byte[] truncated = jpeg.AsSpan(0, scanData + ((jpeg.Length - scanData) / 2)).ToArray();

        using Image<L8> image = Image.Load<L8>(truncated);

        for (int x = 0; x < source.Width; x++)
        {
            Assert.Equal(source.Samples[x], image[x, 0].PackedValue);
            Assert.Equal(0, image[x, source.Height - 1].PackedValue);
        }
    }

    [Fact]
    public void ImageLoad_TruncatedColorScan_ZeroPadsEveryChannel()
    {
        byte[] jpeg = ReadImage("rgb16-psv4");
        int scanData = FindSegment(jpeg, JpegConstants.Markers.SOS) + 14;
        byte[] truncated = jpeg.AsSpan(0, scanData + ((jpeg.Length - scanData) / 2)).ToArray();

        using Image<Rgb48> image = Image.Load<Rgb48>(truncated);

        Assert.Equal(default, image[image.Width - 1, image.Height - 1]);
        Assert.NotEqual(default, image[image.Width - 1, 0]);
    }

    [Theory]
    [InlineData(RestartImage)]
    [InlineData("rgb8-partial")]
    [InlineData("gray16-psv7-pt15")]
    [InlineData("h2v2-psv6-restart1")]
    public void ImageLoad_TruncatedAtAnyLength_ThrowsOnlyTheAllowedExceptions(string name)
    {
        byte[] jpeg = ReadImage(name);
        for (int length = 0; length < jpeg.Length; length++)
        {
            byte[] truncated = jpeg.AsSpan(0, length).ToArray();

            Exception exception = Record.Exception(() => Image.Load(truncated).Dispose());
            Exception identify = Record.Exception(() => Image.Identify(truncated));

            Assert.True(IsAllowed(exception, length), $"Load, length {length}: {exception}");
            Assert.True(IsAllowed(identify, length), $"Identify, length {length}: {identify}");
        }
    }

    [Theory]
    [InlineData(RestartImage)]
    [InlineData("rgb8-partial")]
    [InlineData("gray16-psv7-pt15")]
    [InlineData("h2v2-psv6-restart1")]
    public void ImageLoad_AnyCorruptedByte_ThrowsOnlyTheAllowedExceptions(string name)
    {
        byte[] jpeg = ReadImage(name);
        foreach (byte mask in new byte[] { 0xFF, 0x01, 0x80 })
        {
            for (int i = 0; i < jpeg.Length; i++)
            {
                byte[] corrupted = Patch(jpeg, i, (byte)(jpeg[i] ^ mask));

                Exception exception = Record.Exception(() => Image.Load(corrupted).Dispose());
                Exception identify = Record.Exception(() => Image.Identify(corrupted));

                Assert.True(IsAllowed(exception, i), $"Load, byte {i} xor {mask:X2}: {exception}");
                Assert.True(IsAllowed(identify, i), $"Identify, byte {i} xor {mask:X2}: {identify}");
            }
        }
    }

    [Theory]
    [InlineData(JpegConstants.Markers.SOF7)]
    [InlineData(JpegConstants.Markers.SOF11)]
    public void ImageLoad_DifferentialAndArithmeticLosslessFrames_ThrowNotSupported(byte frameMarker)
    {
        byte[] jpeg = Patch(ReadImage(RestartImage), FindSegment(ReadImage(RestartImage), JpegConstants.Markers.SOF3) + 1, frameMarker);

        Assert.Throws<NotSupportedException>(() => Image.Load(jpeg));
        Assert.Throws<NotSupportedException>(() => Image.Identify(jpeg));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ImageLoad_TwoOrFourComponents_ThrowNotSupported(int componentCount)
    {
        byte[] jpeg = ReadImage("rgb8-psv1");
        int sof = FindSegment(jpeg, JpegConstants.Markers.SOF3);
        int length = 8 + (componentCount * 3);
        byte[] header = new byte[length + 2];
        Array.Copy(jpeg, sof, header, 0, 11);
        header[2] = 0;
        header[3] = (byte)length;
        header[9] = (byte)componentCount;
        for (int i = 0; i < componentCount; i++)
        {
            header[10 + (i * 3)] = (byte)(i + 1);
            header[11 + (i * 3)] = 0x11;
        }

        byte[] patched = jpeg.AsSpan(0, sof).ToArray()
            .Concat(header)
            .Concat(jpeg.AsSpan(sof + 2 + ((jpeg[sof + 2] << 8) | jpeg[sof + 3])).ToArray())
            .ToArray();

        Assert.Throws<NotSupportedException>(() => Image.Load(patched));
    }

    [Fact]
    public void ImageLoad_CancelledToken_ThrowsOperationCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var stream = new MemoryStream(ReadImage("rgb8-psv1"));

        Assert.Throws<OperationCanceledException>(() => new JpegDecoder().Decode<Rgb24>(Configuration.Default, stream, cancellation.Token));
    }

    [Theory]
    [InlineData("none", false)]
    [InlineData("jfif", true)]
    [InlineData("adobe1", true)]
    [InlineData("adobe0", false)]
    [InlineData("jfif+adobe0", false)]
    [InlineData("jfif+adobe1", true)]
    public void ImageLoad_YCbCrMarkerRoutesThroughTheColorConverter(string markers, bool yCbCr)
    {
        byte[] jpeg = InsertAfterSoi(WithoutAdobeSegment(ReadImage("rgb8-psv1")), markers.Split('+').Where(m => m != "none").Select(MarkerSegment).ToArray());
        Pnm source = Pnm.Read("rgb8.ppm");

        using Image<Rgb24> image = Image.Load<Rgb24>(jpeg);

        JpegMetadata metadata = image.Metadata.GetJpegMetadata();
        Assert.True(metadata.Lossless);
        Assert.Equal(yCbCr ? JpegColorType.YCbCrRatio444 : JpegColorType.Rgb, metadata.ColorType);
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                int i = ((y * source.Width) + x) * 3;
                Rgb24 expected = yCbCr
                    ? YCbCrToRgb(source.Samples[i], source.Samples[i + 1], source.Samples[i + 2])
                    : new Rgb24((byte)source.Samples[i], (byte)source.Samples[i + 1], (byte)source.Samples[i + 2]);
                Rgb24 actual = image[x, y];
                Assert.True(
                    Math.Abs(expected.R - actual.R) <= 1 && Math.Abs(expected.G - actual.G) <= 1 && Math.Abs(expected.B - actual.B) <= 1,
                    $"{markers} ({x}, {y}): expected {expected} but was {actual}");
            }
        }
    }

    [Fact]
    public void ImageLoad_YCbCrAtSixteenBits()
    {
        byte[] jpeg = InsertAfterSoi(WithoutAdobeSegment(ReadImage("rgb16-psv4")), MarkerSegment("adobe1"));
        Pnm source = Pnm.Read("rgb16.ppm");

        using Image<Rgb48> image = Image.Load<Rgb48>(jpeg);

        double y0 = source.Samples[0];
        double cb = source.Samples[1] - 32768D;
        double cr = source.Samples[2] - 32768D;
        Assert.InRange(image[0, 0].R, Clamp16(y0 + (1.402 * cr)) - 2, Clamp16(y0 + (1.402 * cr)) + 2);
        Assert.InRange(image[0, 0].B, Clamp16(y0 + (1.772 * cb)) - 2, Clamp16(y0 + (1.772 * cb)) + 2);
    }

    // Image.Load picks the decoder from the first bytes. A file cut or damaged there never reaches the JPEG decoder.
    private const int FormatDetectionBytes = 16;

    private static bool IsAllowed(Exception exception, int position)
        => exception is null
            or InvalidImageContentException
            or InvalidMemoryOperationException
            or NotSupportedException
            or OperationCanceledException
        || (position < FormatDetectionBytes && exception is UnknownImageFormatException);

    private static ushort Clamp16(double value) => (ushort)Math.Clamp(Math.Round(value), 0, 65535);

    private static Rgb24 YCbCrToRgb(int y, int cb, int cr)
        => new(
            (byte)Math.Clamp(Math.Round(y + (1.402 * (cr - 128))), 0, 255),
            (byte)Math.Clamp(Math.Round(y - (0.344136 * (cb - 128)) - (0.714136 * (cr - 128))), 0, 255),
            (byte)Math.Clamp(Math.Round(y + (1.772 * (cb - 128))), 0, 255));

    private static byte[] MarkerSegment(string kind)
        => kind switch
        {
            // JFIF 1.01, no units, 1:1 density (APP0), and an Adobe segment (APP14) with the transform in the last byte.
            "jfif" => new byte[] { 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0 },
            "adobe0" => AdobeSegment(0),
            _ => AdobeSegment(1),
        };

    private static byte[] AdobeSegment(byte transform)
        => new byte[] { 0xFF, 0xEE, 0, 14, (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', 0, 100, 0, 0, 0, 0, transform };

    // cjpeg writes an Adobe segment with transform 0 in front of the frame header of its RGB files.
    private static byte[] WithoutAdobeSegment(byte[] jpeg)
    {
        int segment = FindSegment(jpeg, JpegConstants.Markers.APP14);
        int length = (jpeg[segment + 2] << 8) | jpeg[segment + 3];
        return jpeg.AsSpan(0, segment).ToArray().Concat(jpeg.AsSpan(segment + 2 + length).ToArray()).ToArray();
    }

    private static byte[] InsertAfterSoi(byte[] jpeg, params byte[][] segments)
        => jpeg.AsSpan(0, 2).ToArray().Concat(segments.SelectMany(s => s)).Concat(jpeg.AsSpan(2).ToArray()).ToArray();

    private static ushort[] GetChannels(Image image, int x, int y)
        => image switch
        {
            Image<L8> l8 => new ushort[] { l8[x, y].PackedValue },
            Image<L16> l16 => new ushort[] { l16[x, y].PackedValue },
            Image<Rgb24> rgb24 => new ushort[] { rgb24[x, y].R, rgb24[x, y].G, rgb24[x, y].B },
            Image<Rgb48> rgb48 => new ushort[] { rgb48[x, y].R, rgb48[x, y].G, rgb48[x, y].B },
            _ => throw new NotSupportedException(image.GetType().ToString()),
        };

    /// <summary>
    /// What a file must decode to: the source samples with the point transform applied, then scaled to the
    /// full range of the pixel type by rounding value * max / (2^precision - 1) to the nearest integer.
    /// </summary>
    private sealed class Expected
    {
        private Pnm[] sources;

        private int[] horizontalFactors;

        private int[] verticalFactors;

        private int pointTransform;

        public Type PixelType { get; private init; }

        public int Width { get; private init; }

        public int Height { get; private init; }

        public int Channels { get; private init; }

        public int Precision { get; private init; }

        public int Predictor { get; private init; }

        public static Expected For(string name)
        {
            string[] parts = name.Split('-');
            string pointTransformPart = parts.FirstOrDefault(p => p.StartsWith("pt"));
            int predictor = name.Contains("noninterleaved") ? 1
                : name.Contains("partial") ? 5
                : int.Parse(Regex.Match(name, @"psv(\d)").Groups[1].Value);

            (string Name, string[] SamplingFactors) subsampled = SubsampledImageNames.FirstOrDefault(image => image.Name == name);
            Pnm[] sources;
            int[] horizontal;
            int[] vertical;
            if (subsampled.Name is null)
            {
                Pnm source = Pnm.Read(parts[0] + (parts[0].StartsWith("gray") ? ".pgm" : ".ppm"));
                sources = new[] { source };
                horizontal = new[] { 1 };
                vertical = new[] { 1 };
            }
            else
            {
                sources = Enumerable.Range(0, 3).Select(i => Pnm.Read($"{name}-c{i}.pgm")).ToArray();
                horizontal = subsampled.SamplingFactors.Select(f => int.Parse(f.Split('x')[0])).ToArray();
                vertical = subsampled.SamplingFactors.Select(f => int.Parse(f.Split('x')[1])).ToArray();
            }

            int channels = subsampled.Name is null ? sources[0].Channels : 3;
            int precision = sources[0].Precision;
            Type pixelType = (channels, precision > 8) switch
            {
                (1, false) => typeof(L8),
                (1, true) => typeof(L16),
                (_, false) => typeof(Rgb24),
                _ => typeof(Rgb48),
            };

            // The subsampled files are 37x29, the size the README gives for the frame.
            return new Expected
            {
                sources = sources,
                horizontalFactors = horizontal,
                verticalFactors = vertical,
                pointTransform = pointTransformPart is null ? 0 : int.Parse(pointTransformPart.AsSpan(2)),
                PixelType = pixelType,
                Width = subsampled.Name is null ? sources[0].Width : 37,
                Height = subsampled.Name is null ? sources[0].Height : 29,
                Channels = channels,
                Precision = precision,
                Predictor = predictor,
            };
        }

        public ushort[] Pixel(int x, int y)
        {
            int maxSample = (1 << this.Precision) - 1;
            int outputMax = this.Precision > 8 ? 65535 : 255;
            ushort[] pixel = new ushort[this.Channels];
            for (int c = 0; c < this.Channels; c++)
            {
                int sample;
                if (this.sources.Length == 1)
                {
                    Pnm source = this.sources[0];
                    sample = source.Samples[(((y * source.Width) + x) * source.Channels) + c];
                }
                else
                {
                    // Subsampled components are repeated over the pixels they cover.
                    int maxH = this.horizontalFactors.Max();
                    int maxV = this.verticalFactors.Max();
                    Pnm source = this.sources[c];
                    sample = source.Samples[((y * this.verticalFactors[c] / maxV) * source.Width) + (x * this.horizontalFactors[c] / maxH)];
                }

                sample = (sample >> this.pointTransform) << this.pointTransform;
                pixel[c] = (ushort)Math.Round(sample * (double)outputMax / maxSample, MidpointRounding.AwayFromZero);
            }

            return pixel;
        }
    }
}
