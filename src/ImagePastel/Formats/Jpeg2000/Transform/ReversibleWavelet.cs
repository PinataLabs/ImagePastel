// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
#if NETCOREAPP3_0_OR_GREATER
using System.Numerics;
using System.Runtime.InteropServices;
#endif

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Transform;

/// <summary>The synthesis of the reversible 5-3 wavelet transform (T.800 F.3.8.1), in integers.</summary>
internal readonly struct ReversibleWavelet : IWaveletSynthesis<int>
{
    /// <inheritdoc/>
    public void SynthesizeRow(Span<int> line, int firstLow)
    {
        int length = line.Length;
        if (length == 1)
        {
            SynthesizeSingleSample(line, firstLow);
            return;
        }

        // The signal is extended by reflection about its end samples, so a missing neighbour is the other one.
        for (int i = firstLow; i < length; i += 2)
        {
            int left = line[i > 0 ? i - 1 : i + 1];
            int right = line[i + 1 < length ? i + 1 : i - 1];
            line[i] -= (left + right + 2) >> 2;
        }

        for (int i = 1 - firstLow; i < length; i += 2)
        {
            int left = line[i > 0 ? i - 1 : i + 1];
            int right = line[i + 1 < length ? i + 1 : i - 1];
            line[i] += (left + right) >> 1;
        }
    }

    /// <inheritdoc/>
    public void SynthesizeStrip(Span<int> strip, int width, int firstLow)
    {
        int height = strip.Length / width;
        if (height == 1)
        {
            SynthesizeSingleSample(strip, firstLow);
            return;
        }

        for (int i = firstLow; i < height; i += 2)
        {
            ReadOnlySpan<int> above = strip.Slice((i > 0 ? i - 1 : i + 1) * width, width);
            ReadOnlySpan<int> below = strip.Slice((i + 1 < height ? i + 1 : i - 1) * width, width);
            LiftLow(strip.Slice(i * width, width), above, below);
        }

        for (int i = 1 - firstLow; i < height; i += 2)
        {
            ReadOnlySpan<int> above = strip.Slice((i > 0 ? i - 1 : i + 1) * width, width);
            ReadOnlySpan<int> below = strip.Slice((i + 1 < height ? i + 1 : i - 1) * width, width);
            LiftHigh(strip.Slice(i * width, width), above, below);
        }
    }

    // T.800 F.3.6: a single sample at an odd coordinate is a high-pass sample that holds twice the value.
    // The standard gives no meaning to an odd one. OpenJPEG halves it towards zero, and its encoder
    // writes such values for a tile one sample wide, so the decoder does the same.
    private static void SynthesizeSingleSample(Span<int> samples, int firstLow)
    {
        if (firstLow == 1)
        {
            for (int x = 0; x < samples.Length; x++)
            {
                samples[x] /= 2;
            }
        }
    }

    /// <summary>Undoes the low-pass lifting step of a row: T.800 (F-5).</summary>
    /// <param name="row">The row of low-pass samples.</param>
    /// <param name="above">The row of high-pass samples above it.</param>
    /// <param name="below">The row of high-pass samples below it.</param>
    internal static void LiftLow(Span<int> row, ReadOnlySpan<int> above, ReadOnlySpan<int> below)
    {
        int x = 0;
#if NETCOREAPP3_0_OR_GREATER
        Span<Vector<int>> rows = MemoryMarshal.Cast<int, Vector<int>>(row);
        ReadOnlySpan<Vector<int>> aboves = MemoryMarshal.Cast<int, Vector<int>>(above);
        ReadOnlySpan<Vector<int>> belows = MemoryMarshal.Cast<int, Vector<int>>(below);
        Vector<int> two = new(2);
        for (int v = 0; v < rows.Length; v++)
        {
            rows[v] -= Vector.ShiftRightArithmetic(aboves[v] + belows[v] + two, 2);
        }

        x = rows.Length * Vector<int>.Count;
#endif
        for (; x < row.Length; x++)
        {
            row[x] -= (above[x] + below[x] + 2) >> 2;
        }
    }

    /// <summary>Undoes the high-pass lifting step of a row: T.800 (F-6).</summary>
    /// <param name="row">The row of high-pass samples.</param>
    /// <param name="above">The finished even row above it.</param>
    /// <param name="below">The finished even row below it.</param>
    internal static void LiftHigh(Span<int> row, ReadOnlySpan<int> above, ReadOnlySpan<int> below)
    {
        int x = 0;
#if NETCOREAPP3_0_OR_GREATER
        Span<Vector<int>> rows = MemoryMarshal.Cast<int, Vector<int>>(row);
        ReadOnlySpan<Vector<int>> aboves = MemoryMarshal.Cast<int, Vector<int>>(above);
        ReadOnlySpan<Vector<int>> belows = MemoryMarshal.Cast<int, Vector<int>>(below);
        for (int v = 0; v < rows.Length; v++)
        {
            rows[v] += Vector.ShiftRightArithmetic(aboves[v] + belows[v], 1);
        }

        x = rows.Length * Vector<int>.Count;
#endif
        for (; x < row.Length; x++)
        {
            row[x] += (above[x] + below[x]) >> 1;
        }
    }
}
