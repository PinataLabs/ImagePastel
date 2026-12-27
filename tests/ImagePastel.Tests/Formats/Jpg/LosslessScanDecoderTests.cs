// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;
using PinataLabs.ImagePastel.IO;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// Decodes the images of tests/Images/Input/Jpg/lossless and compares them with the sources they were
/// encoded from. The README in that directory lists how each file was made.
/// </summary>
[Trait("Format", "Jpg")]
public partial class LosslessScanDecoderTests
{
    private const string Directory = "Jpg/lossless/";

    /// <summary>
    /// Files written by cjpeg: every component has sampling factors of 1x1. The name gives the source, the
    /// predictor, the point transform and the restart interval.
    /// </summary>
    private static readonly string[] CjpegImageNames =
    {
        "gray8-psv1", "gray8-psv2", "gray8-psv3", "gray8-psv4", "gray8-psv5", "gray8-psv6", "gray8-psv7",
        "gray16-psv1", "gray16-psv2", "gray16-psv3", "gray16-psv4", "gray16-psv5", "gray16-psv6", "gray16-psv7",
        "rgb8-psv1", "rgb8-psv2", "rgb8-psv3", "rgb8-psv4", "rgb8-psv5", "rgb8-psv6", "rgb8-psv7",
        "gray2-psv1", "gray2-psv4", "gray12-psv2", "gray12-psv5", "gray12-psv7", "rgb16-psv4", "rgb16-psv6",
        "gray2-psv7-pt1", "gray8-psv1-pt2", "gray8-psv4-pt3", "gray12-psv6-pt5", "gray16-psv5-pt4", "gray16-psv7-pt15",
        "rgb8-psv3-pt1", "rgb16-psv2-pt7",
        "gray8-psv4-restart1", "gray16-psv6-pt2-restart3", "rgb8-psv5-restart2", "rgb8-psv7-restart70b",
        "rgb8-noninterleaved", "rgb8-partial", "rgb8-noninterleaved-restart1",
    };

    /// <summary>
    /// Files with subsampled components, and each component's sampling factors as HxV.
    /// </summary>
    private static readonly (string Name, string[] SamplingFactors)[] SubsampledImageNames =
    {
        ("h2v1-psv4", new[] { "2x1", "1x1", "1x1" }),
        ("h2v2-psv6-restart1", new[] { "2x2", "1x1", "1x1" }),
        ("h1v2-h2v1-h1v1-psv7", new[] { "1x2", "2x1", "1x1" }),
    };

    public static TheoryData<string> CjpegImages => new(CjpegImageNames);

    public static TheoryData<string, string[]> SubsampledImages => new(SubsampledImageNames);

    [Theory]
    [MemberData(nameof(CjpegImages))]
    public void DecodeFrame_MatchesSource(string name)
    {
        string sourceName = name.Split('-')[0];
        Pnm source = Pnm.Read(sourceName + (sourceName.StartsWith("gray") ? ".pgm" : ".ppm"));
        string pointTransformPart = name.Split('-').FirstOrDefault(p => p.StartsWith("pt"));
        int pointTransform = pointTransformPart is null ? 0 : int.Parse(pointTransformPart.AsSpan(2));

        using LosslessJpegFrame frame = Decode(ReadImage(name), TestContext.Current.CancellationToken);

        Assert.Equal(source.Width, frame.Width);
        Assert.Equal(source.Height, frame.Height);
        Assert.Equal(source.Precision, frame.Precision);
        Assert.Equal(source.Channels, frame.Components.Length);
        Assert.All(frame.Components, c => Assert.Equal((1, 1), (c.HorizontalSamplingFactor, c.VerticalSamplingFactor)));

        Assert.Equal(source.Width * source.Channels, frame.Samples.Width);
        Assert.Equal(source.Height, frame.Samples.Height);
        for (int y = 0; y < source.Height; y++)
        {
            // ITU T.81 A.4: the encoder divides by 2^Pt and the decoder multiplies by 2^Pt.
            ushort[] expected = source.Samples
                .AsSpan(y * source.Width * source.Channels, source.Width * source.Channels)
                .ToArray()
                .Select(v => (ushort)((v >> pointTransform) << pointTransform))
                .ToArray();

            Assert.Equal(expected, frame.Samples.DangerousGetRowSpan(y).ToArray());
        }
    }

    [Theory]
    [MemberData(nameof(SubsampledImages))]
    public void DecodeFrame_Subsampled_MatchesComponentSources(string name, string[] samplingFactors)
    {
        using LosslessJpegFrame frame = Decode(ReadImage(name), TestContext.Current.CancellationToken);

        Assert.Equal(samplingFactors, frame.Components.Select(c => $"{c.HorizontalSamplingFactor}x{c.VerticalSamplingFactor}"));
        Assert.Equal(frame.McusPerLine * frame.SamplesPerMcu, frame.Samples.Width);
        Assert.Equal(frame.McusPerColumn, frame.Samples.Height);

        for (int i = 0; i < frame.Components.Length; i++)
        {
            Pnm source = Pnm.Read($"{name}-c{i}.pgm");
            LosslessJpegComponent component = frame.Components[i];
            Assert.Equal((source.Width, source.Height), (component.Width, component.Height));

            ushort[] actual = new ushort[component.Width];
            for (int y = 0; y < component.Height; y++)
            {
                frame.CopyComponentRow(i, y, actual);
                Assert.Equal(source.Samples.AsSpan(y * source.Width, source.Width).ToArray(), actual);
            }
        }
    }

    // A 4x4 frame of 8 bits with 2x2 luma, so two MCUs of six samples a row. Every luma sample is one more than
    // its prediction and every chroma sample equals it. The predictor is 1, and the first prediction is 128.
    [Fact]
    public void DecodeFrame_CodedOrder_PredictsTheSecondLineOfAnMcuFromTheEndOfItsFirst()
    {
        byte[] jpeg = new byte[] { 0xFF, JpegConstants.Markers.SOI }
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.SOF3, 0, 17, 8, 0, 4, 0, 4, 3, 1, 0x22, 0, 2, 0x11, 0, 3, 0x11, 0 })
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.DHT, 0, 21, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1 })
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.SOS, 0, 12, 3, 1, 0, 2, 0, 3, 0, 1, 0, 0 })

            // An MCU is 011 four times, a difference of one, then 00 twice, a difference of zero.
            .Concat(Enumerable.Repeat(new byte[] { 0x6D, 0xB0 }, 4).SelectMany(mcu => mcu))
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.EOI })
            .ToArray();

        using LosslessJpegFrame coded = Decode(jpeg, TestContext.Current.CancellationToken, LosslessPrediction.CodedOrder);
        using LosslessJpegFrame lines = Decode(jpeg, TestContext.Current.CancellationToken, LosslessPrediction.ComponentLines);

        Assert.Equal(new ushort[] { 129, 130, 131, 132, 128, 128, 133, 134, 135, 136, 128, 128 }, coded.Samples.DangerousGetRowSpan(0).ToArray());
        Assert.Equal(new ushort[] { 130, 131, 132, 133, 128, 128, 134, 135, 136, 137, 128, 128 }, coded.Samples.DangerousGetRowSpan(1).ToArray());
        Assert.Equal(new ushort[] { 129, 130, 130, 131, 128, 128, 131, 132, 132, 133, 128, 128 }, lines.Samples.DangerousGetRowSpan(0).ToArray());
        Assert.Equal(new ushort[] { 131, 132, 132, 133, 128, 128, 133, 134, 134, 135, 128, 128 }, lines.Samples.DangerousGetRowSpan(1).ToArray());
        Assert.True(coded.IsComplete);
    }

    [Fact]
    public void EveryCommittedImageIsTested()
    {
        string path = Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, Directory);
        string[] committed = System.IO.Directory.GetFiles(path, "*.jpg").Select(Path.GetFileNameWithoutExtension).Order().ToArray();
        string[] tested = CjpegImageNames.Concat(SubsampledImageNames.Select(image => image.Name)).Order().ToArray();

        Assert.Equal(committed, tested);
    }

    private static byte[] ReadImage(string name) => TestFile.Create(Directory + name + ".jpg").Bytes;

    private static LosslessJpegFrame Decode(byte[] jpeg, CancellationToken cancellationToken, LosslessPrediction prediction = LosslessPrediction.ComponentLines)
    {
        using var memoryStream = new MemoryStream(jpeg);
        using var stream = new BufferedReadStream(Configuration.Default, memoryStream);
        return LosslessScanDecoder.DecodeFrame(Configuration.Default, stream, cancellationToken, prediction: prediction);
    }

    /// <summary>
    /// A binary PGM or PPM file, read without the scaling an image decoder applies.
    /// </summary>
    private sealed class Pnm
    {
        public int Width { get; private init; }

        public int Height { get; private init; }

        public int Channels { get; private init; }

        public int Precision { get; private init; }

        public ushort[] Samples { get; private init; }

        public static Pnm Read(string fileName)
        {
            byte[] data = TestFile.Create(Directory + fileName).Bytes;
            int position = 0;
            string[] header = new string[4];
            for (int i = 0; i < header.Length; i++)
            {
                int start = position;
                while (!char.IsWhiteSpace((char)data[position]))
                {
                    position++;
                }

                header[i] = System.Text.Encoding.ASCII.GetString(data, start, position - start);
                position++;
            }

            int maxValue = int.Parse(header[3]);
            int count = data.Length - position;
            ushort[] samples = new ushort[maxValue > 255 ? count / 2 : count];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = maxValue > 255
                    ? BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(position + (i * 2)))
                    : data[position + i];
            }

            return new Pnm
            {
                Width = int.Parse(header[1]),
                Height = int.Parse(header[2]),
                Channels = header[0] == "P5" ? 1 : 3,
                Precision = int.Log2(maxValue + 1),
                Samples = samples,
            };
        }
    }
}
