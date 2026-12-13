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
    private const int Trials = 40;

    private const int Max = 16383;

    private const float Black = 2048;

    private const double Range = Max - Black;

    private const int Width = 1024;

    private const int Height = 768;

    // The top quarter of the range above black starts here.
    private const int Quarter = 12800;

    // The colour of each place of the block: red, green, green, blue.
    private static readonly int[] Colours = [0, 1, 1, 2];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(nameof(NoisyBrightArea), 1)]
    [InlineData(nameof(ShotNoiseSkyGradient), 2)]
    public void Detect_UnclippedScene_IsTheBitDepthLimit(string scenario, int seed)
        => Assert.Equal(0, FalseDetections(scenario, seed));

    // Accepted limits, bounded at twice the rates measured: 17 and 7 of 40. Many hot photosites that read
    // exactly one value on one place look like a small clip; real hot photosites spread over many values. A
    // comb whose period exceeds NeighbourWidth leaves its top teeth clear of the values below them. A wider
    // window would catch it, but would also miss sparse real clips, and a miss costs more.
    [Theory]
    [InlineData(nameof(HotPixelsOnOnePlace), 3, 34)]
    [InlineData(nameof(QuantisationComb), 4, 14)]
    public void Detect_AcceptedLimit_FalselyDetectsAtABoundedRate(string scenario, int seed, int bound)
        => Assert.InRange(FalseDetections(scenario, seed), 0, bound);

    [Theory]
    [InlineData(nameof(ClippedBrightArea), 5)]
    [InlineData(nameof(ClipSpreadOverAdjacentValues), 6)]
    [InlineData(nameof(StrayValuesAboveTheClip), 7)]
    [InlineData(nameof(SmallClippedHighlight), 8)]
    [InlineData(nameof(ThinDiagonalLine), 9)]
    [InlineData(nameof(OnlyGreensClip), 10)]
    [InlineData(nameof(RedClipsFirstAndSparsely), 11)]
    [InlineData(nameof(ClipWithHighGainAndVignetting), 12)]
    [InlineData(nameof(SmallClipWithStraysAtTheMaximum), 13)]
    public void Detect_ClippedScene_IsTheClipValue(string scenario, int seed)
    {
        int counted = 0;
        int wrong = 0;
        for (int trial = 0; trial < Trials; trial++)
        {
            var random = new Random((seed * Trials) + trial);
            using Buffer2D<ushort> samples = Allocate();
            int clip = Clipped(scenario)(random, samples);

            // An exposure in which no place holds MinimumCount saturated photosites shows no clip to find.
            if (clip == Max)
            {
                continue;
            }

            counted++;
            if (Detect(samples) != clip)
            {
                wrong++;
            }
        }

        Assert.True(counted >= Trials / 2, $"{scenario}: only {counted} of {Trials} trials clipped.");
        Assert.True(wrong == 0, $"{scenario}: {wrong} of {counted} trials missed the clip.");
    }

    private static int FalseDetections(string scenario, int seed)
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

        return wrong;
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
        nameof(ThinDiagonalLine) => ThinDiagonalLine,
        nameof(OnlyGreensClip) => OnlyGreensClip,
        nameof(RedClipsFirstAndSparsely) => RedClipsFirstAndSparsely,
        nameof(ClipWithHighGainAndVignetting) => ClipWithHighGainAndVignetting,
        nameof(SmallClipWithStraysAtTheMaximum) => SmallClipWithStraysAtTheMaximum,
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

    // A diagonal line 1 to 3 photosites wide, at 20 to 70 degrees, that clips along its length: its clipped
    // photosites touch others of their place only diagonally.
    private static int ThinDiagonalLine(Random random, Buffer2D<ushort> samples)
    {
        var shot = new Exposure(random);
        double[] radiance = Midtones(random);
        double angle = Uniform(random, 20, 70) * Math.PI / 180 * (random.Next(2) == 0 ? 1 : -1);
        Line(radiance, Uniform(random, 310, Width - 310), Uniform(random, 310, Height - 310), angle, Uniform(random, 40, 300), Uniform(random, 1, 3), shot.Fraction * Uniform(random, 1.2, 3), Uniform(random, 0.3, 0.8));
        return shot.Render(random, samples, radiance);
    }

    // A sky gradient whose greens just reach saturation while red and blue stay below it.
    private static int OnlyGreensClip(Random random, Buffer2D<ushort> samples)
    {
        var shot = new Exposure(random);
        double peak = Uniform(random, 1.05, 1.4);
        shot.Tint[0] = Uniform(random, 0.4, 0.9 / peak);
        shot.Tint[2] = Uniform(random, 0.4, 0.9 / peak);
        return shot.Render(random, samples, Gradient(shot.Fraction * peak, Uniform(random, 0.2, 0.5)));
    }

    // Red and blue saturate up to 3% away from green, so red can clip first, at few photosites.
    private static int RedClipsFirstAndSparsely(Random random, Buffer2D<ushort> samples)
    {
        var shot = new Exposure(random, 0.97);
        double level = shot.Fraction * Range;
        shot.Saturation[0] = (int)Math.Round(Black + (level * Uniform(random, 0.97, 1.03)));
        shot.Saturation[2] = (int)Math.Round(Black + (level * Uniform(random, 0.97, 1.03)));
        shot.Tint[0] = Uniform(random, 0.6, 1);
        shot.Tint[2] = Uniform(random, 0.6, 1);
        return shot.Render(random, samples, Gradient(shot.Fraction * Uniform(random, 1.5, 3), Uniform(random, 0.2, 0.5)));
    }

    // A clipped sky at high gain, 1 to 4 counts per electron, with 30% to 60% vignetting: the clip is reached
    // sparsely, through the noise, near the frame's centre.
    private static int ClipWithHighGainAndVignetting(Random random, Buffer2D<ushort> samples)
    {
        var shot = new Exposure(random)
        {
            Gain = Uniform(random, 1, 4),
            Vignette = Uniform(random, 0.3, 0.6),
            Prnu = 0.015,
        };
        shot.Tint[0] = Uniform(random, 0.6, 1);
        shot.Tint[2] = Uniform(random, 0.6, 1);
        return shot.Render(random, samples, Gradient(shot.Fraction * Uniform(random, 1.05, 2), Uniform(random, 0.2, 0.5)));
    }

    // A clipped disc of radius 3.5 to 6.5, and 2 to 8 photosites stuck at the maximum at each place.
    private static int SmallClipWithStraysAtTheMaximum(Random random, Buffer2D<ushort> samples)
    {
        var shot = new Exposure(random);
        double[] radiance = Midtones(random);
        Disc(radiance, Uniform(random, 20, Width - 20), Uniform(random, 20, Height - 20), Uniform(random, 3.5, 6.5), shot.Fraction * Uniform(random, 1.5, 3), Uniform(random, 0.5, 1));
        int clip = shot.Render(random, samples, radiance);
        for (int place = 0; place < CfaPosition.Count; place++)
        {
            int count = random.Next(2, 9);
            for (int i = 0; i < count; i++)
            {
                int y = (random.Next(Height / 2) * 2) + (place >> 1);
                int x = (random.Next(Width / 2) * 2) + (place & 1);
                samples.DangerousGetRowSpan(y)[x] = Max;
            }
        }

        return clip;
    }

    // A smooth midtone field, from 3% to at most 55% of the range.
    private static double[] Midtones(Random random)
    {
        double low = Uniform(random, 0.03, 0.15);
        double high = low + Uniform(random, 0.15, 0.4);
        double fx = Uniform(random, 0.002, 0.02);
        double fy = Uniform(random, 0.002, 0.02);
        double phase = Uniform(random, 0, Math.PI);
        var radiance = new double[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                radiance[(y * Width) + x] = low + ((high - low) * 0.5 * (1 + (Math.Sin((x * fx) + phase) * Math.Cos(y * fy))));
            }
        }

        return radiance;
    }

    private static double[] Gradient(double top, double bottom)
    {
        var radiance = new double[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            Array.Fill(radiance, top + ((bottom - top) * y / (Height - 1)), y * Width, Width);
        }

        return radiance;
    }

    // A disc with an edge blurred by a Gaussian of the given σ, over the radiance.
    private static void Disc(double[] radiance, double cx, double cy, double radius, double peak, double blur)
    {
        int reach = (int)Math.Ceiling(radius + (4 * blur) + 2);
        for (int y = Math.Max(0, (int)cy - reach); y <= Math.Min(Height - 1, (int)cy + reach); y++)
        {
            for (int x = Math.Max(0, (int)cx - reach); x <= Math.Min(Width - 1, (int)cx + reach); x++)
            {
                double distance = Math.Sqrt(((x - cx) * (x - cx)) + ((y - cy) * (y - cy))) - radius;
                Brighten(radiance, x, y, peak * Edge(distance, blur));
            }
        }
    }

    // A segment of the given full width with an edge blurred by a Gaussian of the given σ, over the radiance.
    private static void Line(double[] radiance, double x0, double y0, double angle, double length, double width, double peak, double blur)
    {
        double dx = Math.Cos(angle);
        double dy = Math.Sin(angle);
        double x1 = x0 + (dx * length);
        double y1 = y0 + (dy * length);
        int reach = (int)Math.Ceiling(width + (4 * blur) + 2);
        for (int y = Math.Max(0, (int)Math.Min(y0, y1) - reach); y <= Math.Min(Height - 1, (int)Math.Max(y0, y1) + reach); y++)
        {
            for (int x = Math.Max(0, (int)Math.Min(x0, x1) - reach); x <= Math.Min(Width - 1, (int)Math.Max(x0, x1) + reach); x++)
            {
                double t = Math.Clamp(((x - x0) * dx) + ((y - y0) * dy), 0, length);
                double px = x0 + (t * dx) - x;
                double py = y0 + (t * dy) - y;
                Brighten(radiance, x, y, peak * Edge(Math.Sqrt((px * px) + (py * py)) - (width / 2), blur));
            }
        }
    }

    private static void Brighten(double[] radiance, int x, int y, double value)
    {
        int i = (y * Width) + x;
        radiance[i] = Math.Max(radiance[i], value);
    }

    // The share of a blurred edge's light at a signed distance outside it: 0.5 erfc(d / (σ √2)).
    private static double Edge(double distance, double blur)
    {
        double z = Math.Abs(distance / (blur * Math.Sqrt(2)));
        double t = 1 / (1 + (0.5 * z));
        double[] c = [0.17087277, -0.82215223, 1.48851587, -1.13520398, 0.27886807, -0.18628806, 0.09678418, 0.37409196, 1.00002368, -1.26551223];
        double polynomial = 0;
        foreach (double k in c)
        {
            polynomial = (polynomial * t) + k;
        }

        double erfc = t * Math.Exp((-z * z) + polynomial);
        return 0.5 * (distance >= 0 ? erfc : 2 - erfc);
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

    /// <summary>
    /// A sensor's exposure of a radiance field, in fractions of the range above black: shot noise of
    /// <see cref="Gain"/> counts per electron, read noise, photo-response non-uniformity, vignetting, and a
    /// saturation per colour, at <see cref="Fraction"/> of the range unless a scene moves it.
    /// </summary>
    private sealed class Exposure
    {
        public Exposure(Random random, double scale = 1)
        {
            this.Fraction = Uniform(random, 0.80, 0.97) * scale;
            int saturation = (int)Math.Round(Black + (this.Fraction * Range));
            this.Saturation = [saturation, saturation, saturation];
            this.Gain = Math.Exp(Uniform(random, Math.Log(0.05), Math.Log(4)));
            this.Read = Uniform(random, 1.5, 12) * Math.Max(1, Math.Sqrt(this.Gain));
            this.Prnu = Uniform(random, 0.003, 0.012);
            this.Vignette = Uniform(random, 0, 0.35);
        }

        public double Fraction { get; }

        public int[] Saturation { get; }

        public double[] Tint { get; } = [1, 1, 1];

        public double Gain { get; set; }

        public double Read { get; set; }

        public double Prnu { get; set; }

        public double Vignette { get; set; }

        /// <summary>
        /// Renders the exposure.
        /// </summary>
        /// <returns>The lowest saturation among the places that hold at least <see cref="RawWhiteLevel.MinimumCount"/>
        /// saturated photosites, or <see cref="Max"/> when none does.</returns>
        public int Render(Random random, Buffer2D<ushort> samples, double[] radiance)
        {
            Span<int> saturated = stackalloc int[CfaPosition.Count];
            double cx = Width / 2.0;
            double cy = Height / 2.0;
            double corner = (cx * cx) + (cy * cy);
            for (int y = 0; y < Height; y++)
            {
                Span<ushort> row = samples.DangerousGetRowSpan(y);
                for (int x = 0; x < Width; x++)
                {
                    int place = CfaPosition.IndexOf(y, x);
                    int colour = Colours[place];
                    double falloff = 1 - (this.Vignette * (((x - cx) * (x - cx)) + ((y - cy) * (y - cy))) / corner);
                    double signal = Math.Max(0, radiance[(y * Width) + x] * this.Tint[colour] * falloff * (1 + (this.Prnu * Gaussian(random))) * Range);
                    double value = Black + signal + (Math.Sqrt((this.Gain * signal) + (this.Read * this.Read)) * Gaussian(random));
                    if (value >= this.Saturation[colour])
                    {
                        value = this.Saturation[colour];
                        saturated[place]++;
                    }

                    row[x] = Sample(value);
                }
            }

            int clip = Max;
            for (int place = 0; place < CfaPosition.Count; place++)
            {
                if (saturated[place] >= RawWhiteLevel.MinimumCount)
                {
                    clip = Math.Min(clip, this.Saturation[Colours[place]]);
                }
            }

            return clip;
        }
    }

    private static int Detect(Buffer2D<ushort> samples)
        => RawWhiteLevel.Detect(samples, new Rectangle(0, 0, Width, Height), new CfaBlackLevel(Black, Black, Black, Black), Max, Configuration.Default.MemoryAllocator, Token);
}
