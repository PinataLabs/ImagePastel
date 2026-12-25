// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Transform;

/// <summary>The synthesis of the irreversible 9-7 wavelet transform (T.800 F.3.8.2), in single precision.</summary>
internal readonly struct IrreversibleWavelet : IWaveletSynthesis<float>
{
    // T.800 Table F.4.
    private const float Alpha = -1.586134342059924f;
    private const float Beta = -0.052980118572961f;
    private const float Gamma = 0.882911075530934f;
    private const float Delta = 0.443506852043971f;
    private const float K = 1.230174104914001f;

    /// <inheritdoc/>
    public void SynthesizeRow(Span<float> line, int firstLow)
    {
        if (line.Length == 1)
        {
            SynthesizeSingleSample(line, firstLow);
            return;
        }

        for (int i = firstLow; i < line.Length; i += 2)
        {
            line[i] *= K;
        }

        for (int i = 1 - firstLow; i < line.Length; i += 2)
        {
            line[i] *= 1 / K;
        }

        Lift(line, firstLow, -Delta);
        Lift(line, 1 - firstLow, -Gamma);
        Lift(line, firstLow, -Beta);
        Lift(line, 1 - firstLow, -Alpha);
    }

    /// <inheritdoc/>
    public void SynthesizeStrip(Span<float> strip, int width, int firstLow)
    {
        int height = strip.Length / width;
        if (height == 1)
        {
            SynthesizeSingleSample(strip, firstLow);
            return;
        }

        for (int i = 0; i < height; i++)
        {
            float factor = (i & 1) == firstLow ? K : 1 / K;
            Scale(strip.Slice(i * width, width), factor);
        }

        LiftStrip(strip, width, firstLow, -Delta);
        LiftStrip(strip, width, 1 - firstLow, -Gamma);
        LiftStrip(strip, width, firstLow, -Beta);
        LiftStrip(strip, width, 1 - firstLow, -Alpha);
    }

    // T.800 F.3.6: a single sample at an odd coordinate is a high-pass sample that holds twice the value.
    private static void SynthesizeSingleSample(Span<float> samples, int firstLow)
    {
        if (firstLow == 1)
        {
            Scale(samples, 0.5f);
        }
    }

    /// <summary>
    /// Adds to every second sample, from <paramref name="first"/>, a multiple of the sum of its two neighbours.
    /// The signal is extended by reflection about its end samples, so a missing neighbour is the other one.
    /// </summary>
    private static void Lift(Span<float> line, int first, float factor)
    {
        int length = line.Length;
        for (int i = first; i < length; i += 2)
        {
            float left = line[i > 0 ? i - 1 : i + 1];
            float right = line[i + 1 < length ? i + 1 : i - 1];
            line[i] += factor * (left + right);
        }
    }

    /// <summary>Does what <see cref="Lift"/> does, down each column of a strip.</summary>
    private static void LiftStrip(Span<float> strip, int width, int first, float factor)
    {
        int height = strip.Length / width;
        Vector<float> factors = new(factor);
        for (int i = first; i < height; i += 2)
        {
            Span<float> row = strip.Slice(i * width, width);
            ReadOnlySpan<float> above = strip.Slice((i > 0 ? i - 1 : i + 1) * width, width);
            ReadOnlySpan<float> below = strip.Slice((i + 1 < height ? i + 1 : i - 1) * width, width);
            Span<Vector<float>> rows = MemoryMarshal.Cast<float, Vector<float>>(row);
            ReadOnlySpan<Vector<float>> aboves = MemoryMarshal.Cast<float, Vector<float>>(above);
            ReadOnlySpan<Vector<float>> belows = MemoryMarshal.Cast<float, Vector<float>>(below);
            for (int v = 0; v < rows.Length; v++)
            {
                rows[v] += factors * (aboves[v] + belows[v]);
            }

            for (int x = rows.Length * Vector<float>.Count; x < row.Length; x++)
            {
                row[x] += factor * (above[x] + below[x]);
            }
        }
    }

    private static void Scale(Span<float> samples, float factor)
    {
        for (int x = 0; x < samples.Length; x++)
        {
            samples[x] *= factor;
        }
    }
}
