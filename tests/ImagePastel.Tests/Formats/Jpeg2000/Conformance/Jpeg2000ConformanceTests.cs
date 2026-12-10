// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000.Conformance;

/// <summary>
/// The JPEG 2000 conformance set of ITU-T T.803 | ISO/IEC 15444-4, as openjpeg-data ships it. Class 0 compares the
/// first component at the reduced resolution T.803 names; class 1 compares every component it has a reference for.
/// Each component must be within the peak error and mean squared error T.803 allows for that file.
/// </summary>
[Trait("Format", "Jpeg2000")]
public class Jpeg2000ConformanceTests
{
    // T.803 Tables C.1 and C.4 (class 0), C.6 and C.7 (class 1), as uclouvain/openjpeg lists them in
    // tests/conformance/CMakeLists.txt at commit 8314119b067c0fc77834731168daaebd379fdb12, where the class 0 tests are
    // commented out. Its limits are the same as, or stricter than, T.803 (02/2024), except for p1_05 component 1: MSE
    // 9.816 there, 9.716 in T.803, which this table uses.
    private static readonly Dictionary<string, ConformanceCase> Codestreams = new ConformanceCase[]
    {
        Class0(0, 1, 0, 0, 0),
        Class0(0, 2, 0, 0, 0),
        Class0(0, 3, 0, 0, 0, "r0"),
        Class0(0, 3, 1, 0, 0, "r1"),
        Class0(0, 4, 3, 33, 55.8),
        Class0(0, 5, 3, 54, 68),
        Class0(0, 6, 3, 109, 743),
        Class0(0, 7, 0, 10, 0.34),
        Class0(0, 8, 5, 7, 6.72),
        Class0(0, 9, 2, 4, 1.47),
        Class0(0, 10, 0, 10, 2.84),
        Class0(0, 11, 0, 0, 0),
        Class0(0, 12, 0, 0, 0),
        Class0(0, 13, 0, 0, 0),
        Class0(0, 14, 2, 0, 0),
        Class0(0, 15, 0, 0, 0, "r0"),
        Class0(0, 15, 1, 0, 0, "r1"),
        Class0(0, 16, 0, 0, 0),
        Class0(1, 1, 0, 0, 0),
        Class0(1, 2, 3, 35, 74),
        Class0(1, 3, 3, 28, 18.8),
        Class0(1, 4, 0, 2, 0.55, "r0"),
        Class0(1, 4, 3, 2, 0.55, "r3"),
        Class0(1, 5, 4, 128, 16384),
        Class0(1, 6, 1, 128, 16384),
        Class0(1, 7, 0, 0, 0),
        Class1(0, 1, 0, [0], [0]),
        Class1(0, 2, 0, [0], [0]),
        Class1(0, 3, 0, [0], [0]),
        Class1(0, 4, 0, [5, 4, 6], [0.776, 0.626, 1.070]),
        Class1(0, 5, 0, [2, 2, 2, 0], [0.302, 0.307, 0.269, 0]),
        Class1(0, 6, 0, [635, 403, 378, 0], [11287, 6124, 3968, 0]),
        Class1(0, 7, 0, [0, 0, 0], [0, 0, 0]),
        Class1(0, 8, 1, [0, 0, 0], [0, 0, 0]),
        Class1(0, 9, 0, [0], [0]),
        Class1(0, 10, 0, [0, 0, 0], [0, 0, 0]),
        Class1(0, 11, 0, [0], [0]),
        Class1(0, 12, 0, [0], [0]),
        Class1(0, 13, 0, [0, 0, 0, 0], [0, 0, 0, 0]),
        Class1(0, 14, 0, [0, 0, 0], [0, 0, 0]),
        Class1(0, 15, 0, [0], [0]),
        Class1(0, 16, 0, [0], [0]),
        Class1(1, 1, 0, [0], [0]),
        Class1(1, 2, 0, [5, 4, 6], [0.765, 0.616, 1.051]),
        Class1(1, 3, 0, [2, 2, 1, 0], [0.3, 0.210, 0.200, 0]),
        Class1(1, 4, 0, [624], [3080]),
        Class1(1, 5, 0, [40, 40, 40], [8.458, 9.716, 10.154]),
        Class1(1, 6, 0, [2, 2, 2], [0.6, 0.6, 0.6]),
        Class1(1, 7, 0, [0, 0], [0, 0]),
    }.ToDictionary(c => c.Id);

    public static TheoryData<string> CodestreamCases => [.. Codestreams.Keys];

    public static TheoryData<int> Jp2Files => [.. Enumerable.Range(1, 9)];

    [Theory]
    [MemberData(nameof(CodestreamCases))]
    public async Task Codestream_IsWithinT803Limits(string id)
    {
        ConformanceCase test = Codestreams[id];
        byte[] codestream = await File.ReadAllBytesAsync(await Jpeg2000ConformanceData.GetInputAsync(test.Input, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);

        Jpeg2000RawImage image = Jpeg2000RawDecoder.DecodeCodestream(codestream, new Jpeg2000RawDecoderOptions { DiscardLevels = test.DiscardLevels }, TestContext.Current.CancellationToken);

        Assert.True(image.Components.Count >= test.Limits.Length, $"{image.Components.Count} components; the references have {test.Limits.Length}");
        List<string> failures = [];
        for (int c = 0; c < test.Limits.Length; c++)
        {
            ComponentLimit limit = test.Limits[c];
            Jpeg2000Fixtures.Pgx reference = Jpeg2000Fixtures.Pgx.Read(await Jpeg2000ConformanceData.GetBaselineAsync(limit.Reference, TestContext.Current.CancellationToken));
            Jpeg2000Component actual = image.Components[c];
            int[] samples = test.IsClass0 ? ToClass0Reference(image, codestream, reference) : actual.Samples.ToArray();
            if (!test.IsClass0)
            {
                Assert.Equal((reference.Width, reference.Height, reference.BitDepth, reference.IsSigned), (actual.Width, actual.Height, actual.BitDepth, actual.IsSigned));
            }

            (int peak, double mse) = Measure(reference.Samples, samples);
            string line = $"{id} component {c} vs {limit.Reference}: peak {peak} (limit {limit.Peak}), MSE {mse:0.####} (limit {limit.Mse})";
            TestContext.Current.TestOutputHelper?.WriteLine(line);
            if (peak > limit.Peak || mse > limit.Mse)
            {
                failures.Add(line);
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// The JP2 files of T.803 load through <c>Image.Load</c>. Each is compared as 8-bit sRGB with its TIFF reference,
    /// within T.803 Table G.1's peak error of 4, and the MSE of 1 that OpenJPEG's CMakeLists.txt adds.
    /// </summary>
    [Theory]
    [MemberData(nameof(Jp2Files))]
    public async Task Jp2File_LoadsAndMatchesReference(int number)
    {
        string input = await Jpeg2000ConformanceData.GetInputAsync($"file{number}.jp2", TestContext.Current.CancellationToken);
        string baseline = await Jpeg2000ConformanceData.GetBaselineAsync($"jp2_{number}.tif", TestContext.Current.CancellationToken);

        using (Image loaded = Image.Load(input, out IImageFormat format))
        {
            Assert.Same(Jpeg2000Format.Instance, format);
        }

        // T.803 G.3 converts from the file's colour space to sRGB before comparing.
        using Image<Rgb24> actual = Image.Load<Rgb24>(input, new Jpeg2000Decoder { ColorProfileConversion = ColorProfileConversion.ToSrgb });
        using Image<Rgb24> expected = await Image.LoadAsync<Rgb24>(baseline, TestContext.Current.CancellationToken);

        Assert.Equal(expected.Size(), actual.Size());
        int pixels = expected.Width * expected.Height;
        int[][] planes = [new int[pixels], new int[pixels], new int[pixels], new int[pixels], new int[pixels], new int[pixels]];
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                Rgb24 e = expected[x, y];
                Rgb24 a = actual[x, y];
                int i = (y * expected.Width) + x;
                (planes[0][i], planes[1][i], planes[2][i]) = (e.R, e.G, e.B);
                (planes[3][i], planes[4][i], planes[5][i]) = (a.R, a.G, a.B);
            }
        }

        List<string> failures = [];
        for (int c = 0; c < 3; c++)
        {
            (int peak, double mse) = Measure(planes[c], planes[c + 3]);
            string line = $"file{number}.jp2 channel {c} vs jp2_{number}.tif: peak {peak} (limit 4), MSE {mse:0.####} (limit 1)";
            TestContext.Current.TestOutputHelper?.WriteLine(line);
            if (peak > 4 || mse > 1)
            {
                failures.Add(line);
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// Converts the decoded image to what a class 0 reference holds, by T.803 B.2.3: the first codestream component,
    /// so a forward RCT or ICT undoes the decoder's inverse one; clipped to the component's range; shifted down to the
    /// reference's bit depth; cropped to the reference's size from the upper left corner.
    /// </summary>
    private static int[] ToClass0Reference(Jpeg2000RawImage image, byte[] codestream, Jpeg2000Fixtures.Pgx reference)
    {
        Jpeg2000Component first = image.Components[0];
        Assert.Equal(reference.IsSigned, first.IsSigned);
        Assert.True(first.Width >= reference.Width && first.Height >= reference.Height, $"decoded {first.Width}x{first.Height}, reference {reference.Width}x{reference.Height}");
        Assert.True(first.BitDepth >= reference.BitDepth, $"decoded {first.BitDepth} bits, reference {reference.BitDepth}");

        (bool transformed, bool reversible) = ReadComponentTransform(codestream);
        ReadOnlySpan<int> r = first.Samples.Span;
        ReadOnlySpan<int> g = transformed ? image.Components[1].Samples.Span : default;
        ReadOnlySpan<int> b = transformed ? image.Components[2].Samples.Span : default;
        int min = first.IsSigned ? -(1 << (first.BitDepth - 1)) : 0;
        int max = first.IsSigned ? (1 << (first.BitDepth - 1)) - 1 : (1 << first.BitDepth) - 1;
        int shift = first.BitDepth - reference.BitDepth;

        int[] samples = new int[reference.Width * reference.Height];
        for (int y = 0; y < reference.Height; y++)
        {
            for (int x = 0; x < reference.Width; x++)
            {
                int i = (y * first.Width) + x;
                int value = !transformed ? r[i]
                    : reversible ? (r[i] + (2 * g[i]) + b[i]) >> 2
                    : (int)Math.Round((0.299 * r[i]) + (0.587 * g[i]) + (0.114 * b[i]), MidpointRounding.AwayFromZero);
                samples[(y * reference.Width) + x] = Math.Clamp(value, min, max) >> shift;
            }
        }

        return samples;
    }

    /// <summary>Reads from the main header's COD whether a component transform is used, and whether component 0's wavelet is 5-3 reversible.</summary>
    private static (bool Transformed, bool Reversible) ReadComponentTransform(byte[] codestream)
    {
        int components = 0;
        bool transformed = false;
        bool reversible = false;
        int position = 2;
        while (position + 4 <= codestream.Length)
        {
            int marker = (codestream[position] << 8) | codestream[position + 1];
            int segment = position + 4;
            if (marker == 0xFF90)
            {
                break;
            }

            if (marker == 0xFF51)
            {
                components = (codestream[segment + 34] << 8) | codestream[segment + 35];
            }
            else if (marker == 0xFF52)
            {
                // Scod, then SGcod (progression, layers, transform), then SPcod (levels, code-block sizes, style, wavelet).
                transformed = codestream[segment + 4] != 0;
                reversible = codestream[segment + 9] == 1;
            }
            else if (marker == 0xFF53)
            {
                int index = components < 257 ? codestream[segment] : (codestream[segment] << 8) | codestream[segment + 1];
                int spcoc = segment + (components < 257 ? 2 : 3);
                if (index == 0)
                {
                    reversible = codestream[spcoc + 4] == 1;
                }
            }

            position += 2 + ((codestream[position + 2] << 8) | codestream[position + 3]);
        }

        return (transformed, reversible);
    }

    private static (int Peak, double Mse) Measure(ReadOnlySpan<int> expected, ReadOnlySpan<int> actual)
    {
        int peak = 0;
        double squares = 0;
        for (int i = 0; i < expected.Length; i++)
        {
            int difference = Math.Abs(expected[i] - actual[i]);
            peak = Math.Max(peak, difference);
            squares += (double)difference * difference;
        }

        return (peak, squares / expected.Length);
    }

    private static ConformanceCase Class0(int profile, int file, int discardLevels, int peak, double mse, string suffix = "")
    {
        string name = $"p{profile}_{file:00}";
        return new ConformanceCase($"c0{name}{suffix}", name + ".j2k", discardLevels, [new ComponentLimit($"c0p{profile}_{file:00}{suffix}.pgx", peak, mse)]);
    }

    private static ConformanceCase Class1(int profile, int file, int discardLevels, int[] peaks, double[] mses)
    {
        string name = $"p{profile}_{file:00}";
        ComponentLimit[] limits = peaks.Select((peak, c) => new ComponentLimit($"c1{name}_{c}.pgx", peak, mses[c])).ToArray();
        return new ConformanceCase($"c1{name}", name + ".j2k", discardLevels, limits);
    }

    private sealed record ComponentLimit(string Reference, int Peak, double Mse);

    private sealed record ConformanceCase(string Id, string Input, int DiscardLevels, ComponentLimit[] Limits)
    {
        public bool IsClass0 => this.Id.StartsWith("c0", StringComparison.Ordinal);
    }
}
