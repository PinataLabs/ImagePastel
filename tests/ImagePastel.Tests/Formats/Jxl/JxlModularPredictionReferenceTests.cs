// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.
// ReferenceWeightedPredictor follows the text form of libjxl (https://github.com/libjxl/libjxl) at commit ef67fde2:
// lib/jxl/modular/encoding/context_predict.h (namespace weighted: State).
// Copyright (c) the JPEG XL Project Authors. BSD 3-Clause License; see THIRD-PARTY-NOTICES.TXT.

using System;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jxl.Base;
using PinataLabs.ImagePastel.Formats.Jxl.Modular;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>
/// Compares the weighted predictor and the reference properties of the Modular mode with straightforward versions, on
/// random samples from flat areas to the whole range of an <see cref="int"/>.
/// </summary>
[Trait("Format", "Jxl")]
public class JxlModularPredictionReferenceTests
{
    [Fact]
    public void WeightedPredictor_RandomSamplesAndHeaders_GivesThePredictionsAndPropertiesOfTheReference()
    {
        Random random = new(1);
        for (int i = 0; i < 1500; i++)
        {
            int width = random.Next(1, 30);
            const int Height = 12;
            JxlWeightedHeader header = RandomHeader(random);
            JxlWeightedState state = new(header, width);
            ReferenceWeightedPredictor reference = new(header, width);
            int[][] rows = Enumerable.Range(0, Height).Select(_ => RandomRow(random, width, i)).ToArray();
            int[] properties = new int[JxlModularPredict.NumNonrefProperties];
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    long w = x > 0 ? rows[y][x - 1] : y > 0 ? rows[y - 1][x] : 0;
                    long n = y > 0 ? rows[y - 1][x] : w;
                    long nw = x > 0 && y > 0 ? rows[y - 1][x - 1] : w;
                    long ne = x + 1 < width && y > 0 ? rows[y - 1][x + 1] : n;
                    long nn = y > 1 ? rows[y - 2][x] : n;

                    long expected = reference.Predict(x, y, n, w, ne, nw, nn, out int expectedProperty);
                    long actual = state.Predict(true, x, y, width, n, w, ne, nw, nn, properties, JxlModularPredict.WPProp);

                    Assert.True(expected == actual, $"Image {i}, sample ({x}, {y}): {actual}, not {expected}.");
                    Assert.Equal(expectedProperty, properties[JxlModularPredict.WPProp]);

                    reference.UpdateErrors(rows[y][x], x, y);
                    state.UpdateErrors(rows[y][x], x, y, width);
                }
            }
        }
    }

    [Fact]
    public void PrecomputeReference_RandomSamples_GivesThePropertiesOfTheirDefinition()
    {
        const int Stride = 3 * JxlModularPredict.ExtraPropsPerChannel;
        const int Height = 5;
        Random random = new(2);
        for (int i = 0; i < 500; i++)
        {
            int width = random.Next(1, 30);
            int offset = random.Next(3) * JxlModularPredict.ExtraPropsPerChannel;
            using JxlModularImage image = JxlModularImage.Create(Configuration.Default.MemoryAllocator, width, Height, 8, 1);
            JxlModularChannel channel = image.Channel[0];
            for (int y = 0; y < Height; y++)
            {
                RandomRow(random, width, i).CopyTo(channel.Row(y));
            }

            int[] references = new int[Stride * width];
            for (int y = 0; y < Height; y++)
            {
                JxlModularPredict.PrecomputeReference(channel, y, references, offset, Stride);

                for (int x = 0; x < width; x++)
                {
                    long v = channel.Row(y)[x];
                    long left = x > 0 ? channel.Row(y)[x - 1] : 0;
                    long top = y > 0 ? channel.Row(y - 1)[x] : left;
                    long topleft = x > 0 && y > 0 ? channel.Row(y - 1)[x - 1] : left;

                    // The gradient, clamped to the range of left and top.
                    long predicted = Math.Min(Math.Max(left + top - topleft, Math.Min(left, top)), Math.Max(left, top));
                    long[] expected = { Math.Abs(v), v, Math.Abs(v - predicted), v - predicted };
                    for (int p = 0; p < Stride; p++)
                    {
                        long value = p >= offset && p < offset + expected.Length ? expected[p - offset] : 0;
                        Assert.True(unchecked((int)value) == references[(x * Stride) + p], $"Image {i}, sample ({x}, {y}), property {p}: {references[(x * Stride) + p]}, not {unchecked((int)value)}.");
                    }
                }
            }
        }
    }

    // The default parameters, or any that the header can code: 5 bits each, and 4 for the weights.
    private static JxlWeightedHeader RandomHeader(Random random)
    {
        JxlWeightedHeader header = new();
        if (random.Next(3) == 0)
        {
            return header;
        }

        header.P1C = random.Next(32);
        header.P2C = random.Next(32);
        header.P3Ca = random.Next(32);
        header.P3Cb = random.Next(32);
        header.P3Cc = random.Next(32);
        header.P3Cd = random.Next(32);
        header.P3Ce = random.Next(32);
        for (int i = 0; i < header.W.Length; i++)
        {
            header.W[i] = (uint)random.Next(16);
        }

        return header;
    }

    private static int[] RandomRow(Random random, int width, int image) => Enumerable.Range(0, width).Select(_ => (image % 5) switch
    {
        0 => random.Next(6) == 0 ? 1 : 0,
        1 => random.Next(256),
        2 => random.Next(-70000, 70000),
        3 => random.Next(8) switch { 0 => int.MinValue, 1 => int.MaxValue, _ => random.Next(int.MinValue, int.MaxValue) },
        _ => 100 + random.Next(-2, 3),
    }).ToArray();

    // One array per sub-predictor and a loop over them, as the source has it.
    private sealed class ReferenceWeightedPredictor
    {
        private const int Predictors = 4;

        private readonly JxlWeightedHeader header;
        private readonly int width;
        private readonly long[] prediction = new long[Predictors];
        private readonly uint[][] predErrors;
        private readonly int[] error;
        private long pred;

        public ReferenceWeightedPredictor(JxlWeightedHeader header, int width)
        {
            this.header = header;
            this.width = width;
            this.predErrors = Enumerable.Range(0, Predictors).Select(_ => new uint[(width + 2) * 2]).ToArray();
            this.error = new int[(width + 2) * 2];
        }

        public long Predict(int x, int y, long n, long w, long ne, long nw, long nn, out int property)
        {
            (int curRow, int prevRow) = this.Rows(y);
            int posN = prevRow + x;
            int posNE = x < this.width - 1 ? posN + 1 : posN;
            int posNW = x > 0 ? posN - 1 : posN;
            uint[] weights = new uint[Predictors];
            for (int i = 0; i < Predictors; i++)
            {
                uint[] e = this.predErrors[i];
                weights[i] = ErrorWeight(unchecked(e[posN] + e[posNE] + e[posNW]), this.header.W[i]);
            }

            (n, w, ne, nw, nn) = (n * 8, w * 8, ne * 8, nw * 8, nn * 8);
            long teW = x == 0 ? 0 : this.error[curRow + x - 1];
            long teN = this.error[posN];
            long teNW = this.error[posNW];
            long teNE = this.error[posNE];

            // The error of the largest magnitude, the first of equals.
            property = unchecked((int)new[] { teW, teN, teNW, teNE }.Aggregate((p, te) => Math.Abs(te) > Math.Abs(p) ? te : p));

            JxlWeightedHeader h = this.header;
            this.prediction[0] = w + ne - n;
            this.prediction[1] = n - (((teN + teW + teNE) * h.P1C) >> 5);
            this.prediction[2] = w - (((teN + teW + teNW) * h.P2C) >> 5);
            this.prediction[3] = n - (((teNW * h.P3Ca) + (teN * h.P3Cb) + (teNE * h.P3Cc) + ((nn - n) * h.P3Cd) + ((nw - w) * h.P3Ce)) >> 5);

            this.pred = this.WeightedAverage(weights);
            if (((teN ^ teW) | (teN ^ teNW)) <= 0)
            {
                long mx = Math.Max(w, Math.Max(ne, n));
                long mn = Math.Min(w, Math.Min(ne, n));
                this.pred = Math.Max(mn, Math.Min(mx, this.pred));
            }

            return (this.pred + 3) >> 3;
        }

        public void UpdateErrors(long val, int x, int y)
        {
            (int curRow, int prevRow) = this.Rows(y);
            val *= 8;
            this.error[curRow + x] = unchecked((int)(this.pred - val));
            for (int i = 0; i < Predictors; i++)
            {
                uint err = unchecked((uint)((Math.Abs(this.prediction[i] - val) + 3) >> 3));
                this.predErrors[i][curRow + x] = err;
                this.predErrors[i][prevRow + x + 1] = unchecked(this.predErrors[i][prevRow + x + 1] + err);
            }
        }

        private static uint ErrorWeight(uint x, uint maxWeight)
        {
            int shift = Math.Max(0, JxlBits.FloorLog2Nonzero((ulong)x + 1) - 5);
            return 4 + unchecked((maxWeight * Reciprocal((uint)(((ulong)x) >> shift))) >> shift);
        }

        // kDivLookup[i] = (1 << 24) / (i + 1).
        private static uint Reciprocal(uint i) => (1u << 24) / (i + 1);

        private long WeightedAverage(uint[] weights)
        {
            uint weightSum = 0;
            foreach (uint weight in weights)
            {
                weightSum += weight;
            }

            int logWeight = JxlBits.FloorLog2Nonzero(weightSum);
            weightSum = 0;
            for (int i = 0; i < Predictors; i++)
            {
                weights[i] >>= logWeight - 4;
                weightSum += weights[i];
            }

            long sum = (weightSum >> 1) - 1;
            for (int i = 0; i < Predictors; i++)
            {
                sum = unchecked(sum + (this.prediction[i] * weights[i]));
            }

            return unchecked(sum * Reciprocal(weightSum - 1)) >> 24;
        }

        private (int Current, int Previous) Rows(int y) => (y & 1) != 0 ? (0, this.width + 2) : (this.width + 2, 0);
    }
}
