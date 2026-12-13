// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Raw;

/// <summary>
/// Seeded synthetic scenes that probe <see cref="RawWhiteLevel"/> where the CR2 corpus cannot: no unclipped
/// sample has photosites in the top quarter of its range. Each scene is drawn <see cref="Trials"/> times.
/// A scene that does not clip must report <see cref="Max"/>; a scene that clips must report its clip value.
/// </summary>
[Trait("Format", "Cr2")]
public class RawWhiteLevelSyntheticTests
{
    private const int Trials = 100;

    private const int Max = 16383;

    private const float Black = 2048;

    private const int Width = 1024;

    private const int Height = 1024;

    // The top quarter of the range above black starts here.
    private const int Quarter = 12800;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(nameof(NoisyBrightArea), 1)]
    [InlineData(nameof(ShotNoiseSkyGradient), 2)]
    [InlineData(nameof(HotPixelsOnOnePlace), 3)]
    [InlineData(nameof(QuantisationComb), 4)]
    public void Detect_UnclippedScene_IsTheBitDepthLimit(string scenario, int seed)
    {
        int wrong = 0;
        for (int trial = 0; trial < Trials; trial++)
        {
            var random = new Random((seed * Trials) + trial);
            using Buffer2D<ushort> samples = Allocate();
            Unclipped(scenario)(random, samples);
            if (Detect(samples) != Max)
            {
                wrong++;
            }
        }

        Assert.True(wrong == 0, $"{scenario}: {wrong} of {Trials} trials reported a white level.");
    }

    [Theory]
    [InlineData(nameof(ClippedBrightArea), 5)]
    [InlineData(nameof(ClipSpreadOverAdjacentValues), 6)]
    [InlineData(nameof(StrayValuesAboveTheClip), 7)]
    [InlineData(nameof(SmallClippedHighlight), 8)]
    public void Detect_ClippedScene_IsTheClipValue(string scenario, int seed)
    {
        int wrong = 0;
        for (int trial = 0; trial < Trials; trial++)
        {
            var random = new Random((seed * Trials) + trial);
            using Buffer2D<ushort> samples = Allocate();
            int clip = Clipped(scenario)(random, samples);
            if (Detect(samples) != clip)
            {
                wrong++;
            }
        }

        Assert.True(wrong == 0, $"{scenario}: {wrong} of {Trials} trials missed the clip.");
    }

    private static Action<Random, Buffer2D<ushort>> Unclipped(string scenario) => scenario switch
    {
        nameof(NoisyBrightArea) => NoisyBrightArea,
        nameof(ShotNoiseSkyGradient) => ShotNoiseSkyGradient,
        nameof(HotPixelsOnOnePlace) => HotPixelsOnOnePlace,
        nameof(QuantisationComb) => QuantisationComb,
        _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
    };

    private static Func<Random, Buffer2D<ushort>, int> Clipped(string scenario) => scenario switch
    {
        nameof(ClippedBrightArea) => ClippedBrightArea,
        nameof(ClipSpreadOverAdjacentValues) => ClipSpreadOverAdjacentValues,
        nameof(StrayValuesAboveTheClip) => StrayValuesAboveTheClip,
        nameof(SmallClippedHighlight) => SmallClippedHighlight,
        _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
    };

    // A midtone scene with a bright area of 60k to 600k photosites in the top quarter, its noise σ 30 to 130,
    // whose mean is at least 6σ below the maximum so that it never clips.
    private static void NoisyBrightArea(Random random, Buffer2D<ushort> samples)
        => FillBrightArea(random, samples, quantum: 1);

    // A sky from midtones at the bottom to the top quarter at the top, with shot noise σ = sqrt(k (v - black)).
    private static void ShotNoiseSkyGradient(Random random, Buffer2D<ushort> samples)
    {
        double bottom = Uniform(random, 6000, 9000);
        double top = Uniform(random, 14000, 15300);
        double k = Uniform(random, 0.3, 1.2);
        for (int y = 0; y < Height; y++)
        {
            double mean = top + ((bottom - top) * y / (Height - 1));
            double sigma = Math.Sqrt(k * (mean - Black));
            Span<ushort> row = samples.DangerousGetRowSpan(y);
            for (int x = 0; x < Width; x++)
            {
                row[x] = Sample(mean + (sigma * Gaussian(random)));
            }
        }
    }

    // A noisy bright area plus 8 to 64 hot photosites that all read one value in the top quarter, at one place
    // of the CFA block.
    private static void HotPixelsOnOnePlace(Random random, Buffer2D<ushort> samples)
    {
        FillBrightArea(random, samples, quantum: 1);
        int place = random.Next(CfaPosition.Count);
        ushort value = (ushort)random.Next(Quarter, Max);
        int count = random.Next(8, 65);
        for (int i = 0; i < count; i++)
        {
            int y = (random.Next(Height / 2) * 2) + (place >> 1);
            int x = (random.Next(Width / 2) * 2) + (place & 1);
            samples.DangerousGetRowSpan(y)[x] = value;
        }
    }

    // A noisy bright area whose values above black are multiples of 6 to 16, as digital gain leaves them.
    private static void QuantisationComb(Random random, Buffer2D<ushort> samples)
        => FillBrightArea(random, samples, quantum: random.Next(6, 17));

    // A noisy bright area whose upper half clips at one value.
    private static int ClippedBrightArea(Random random, Buffer2D<ushort> samples)
    {
        int clip = random.Next(13000, Max);
        FillClippedArea(random, samples, clip, spread: 1);
        return clip;
    }

    // A clipped area whose photosites saturate at any of 3 or 4 adjacent values: the lowest is the white level.
    private static int ClipSpreadOverAdjacentValues(Random random, Buffer2D<ushort> samples)
    {
        int clip = random.Next(13000, Max - 4);
        FillClippedArea(random, samples, clip, spread: random.Next(3, 5));
        return clip;
    }

    // A clipped area, with 8 to 64 stray photosites at one value above the clip at every place.
    private static int StrayValuesAboveTheClip(Random random, Buffer2D<ushort> samples)
    {
        int clip = random.Next(13000, Max - 100);
        FillClippedArea(random, samples, clip, spread: 1);
        for (int place = 0; place < CfaPosition.Count; place++)
        {
            ushort value = (ushort)random.Next(clip + 1, Max + 1);
            int count = random.Next(8, 65);
            for (int i = 0; i < count; i++)
            {
                int y = (random.Next(Height / 2) * 2) + (place >> 1);
                int x = (random.Next(Width / 2) * 2) + (place & 1);
                samples.DangerousGetRowSpan(y)[x] = value;
            }
        }

        return clip;
    }

    // A midtone scene with one clipped specular highlight of 13 to 40 photosites at each place, its rim falling
    // steeply to the scene.
    private static int SmallClippedHighlight(Random random, Buffer2D<ushort> samples)
    {
        FillMidtones(random, samples, 0, Height);
        int clip = random.Next(13000, Max);
        int cy = random.Next(64, Height - 64);
        int cx = random.Next(64, Width - 64);
        double radius = Uniform(random, 5.5, 9.5);
        for (int y = cy - 16; y <= cy + 16; y++)
        {
            Span<ushort> row = samples.DangerousGetRowSpan(y);
            for (int x = cx - 16; x <= cx + 16; x++)
            {
                double r = Math.Sqrt(((y - cy) * (y - cy)) + ((x - cx) * (x - cx)));
                double level = clip * 1.4 * Math.Exp(-Math.Pow(r / radius, 4));
                row[x] = (ushort)Math.Min(clip, Math.Max(row[x], level + (40 * Gaussian(random))));
            }
        }

        return clip;
    }

    private static void FillBrightArea(Random random, Buffer2D<ushort> samples, int quantum)
    {
        double sigma = Uniform(random, 30, 130);
        int rows = random.Next(60_000, 600_001) / Width;
        double mean = Uniform(random, Quarter + 200, Max - (6 * sigma));
        for (int y = 0; y < rows; y++)
        {
            Span<ushort> row = samples.DangerousGetRowSpan(y);
            for (int x = 0; x < Width; x++)
            {
                double value = mean + (sigma * Gaussian(random));
                row[x] = Sample(Black + (Math.Round((value - Black) / quantum) * quantum));
            }
        }

        FillMidtones(random, samples, rows, Height);
    }

    // The scene's photosites above the clip read clip + 0 to spread - 1.
    private static void FillClippedArea(Random random, Buffer2D<ushort> samples, int clip, int spread)
    {
        double sigma = Uniform(random, 30, 130);
        int rows = random.Next(60_000, 600_001) / Width;
        for (int y = 0; y < rows; y++)
        {
            Span<ushort> row = samples.DangerousGetRowSpan(y);

            // Brightness rises across the area, so that its right half clips.
            for (int x = 0; x < Width; x++)
            {
                double value = clip - (4 * sigma) + (8 * sigma * x / Width) + (sigma * Gaussian(random));
                row[x] = value >= clip ? (ushort)(clip + random.Next(spread)) : Sample(value);
            }
        }

        FillMidtones(random, samples, rows, Height);
    }

    private static void FillMidtones(Random random, Buffer2D<ushort> samples, int from, int to)
    {
        for (int y = from; y < to; y++)
        {
            Span<ushort> row = samples.DangerousGetRowSpan(y);
            for (int x = 0; x < Width; x++)
            {
                row[x] = Sample(5000 + (1500 * Gaussian(random)));
            }
        }
    }

    private static ushort Sample(double value) => (ushort)Math.Clamp(Math.Round(value), 0, Max);

    private static double Uniform(Random random, double low, double high) => low + ((high - low) * random.NextDouble());

    private static double Gaussian(Random random)
        => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    private static Buffer2D<ushort> Allocate() => Configuration.Default.MemoryAllocator.Allocate2D<ushort>(Width, Height);

    private static int Detect(Buffer2D<ushort> samples)
        => RawWhiteLevel.Detect(samples, new Rectangle(0, 0, Width, Height), new CfaBlackLevel(Black, Black, Black, Black), Max, Configuration.Default.MemoryAllocator, Token);
}
