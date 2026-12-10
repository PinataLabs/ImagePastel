// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading;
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

        // With 1x1 sampling, a row of the buffer is one image line with the components interleaved.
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

    [Fact]
    public void EveryCommittedImageIsTested()
    {
        string path = Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, Directory);
        string[] committed = System.IO.Directory.GetFiles(path, "*.jpg").Select(Path.GetFileNameWithoutExtension).Order().ToArray();
        string[] tested = CjpegImageNames.Concat(SubsampledImageNames.Select(image => image.Name)).Order().ToArray();

        Assert.Equal(committed, tested);
    }

    private static byte[] ReadImage(string name) => TestFile.Create(Directory + name + ".jpg").Bytes;

    private static LosslessJpegFrame Decode(byte[] jpeg, CancellationToken cancellationToken)
    {
        using var memoryStream = new MemoryStream(jpeg);
        using var stream = new BufferedReadStream(Configuration.Default, memoryStream);
        return LosslessScanDecoder.DecodeFrame(Configuration.Default, stream, cancellationToken);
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
