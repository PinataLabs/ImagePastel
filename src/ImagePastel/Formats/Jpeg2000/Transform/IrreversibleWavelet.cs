// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Transform;

/// <summary>The inverse of the irreversible 9-7 wavelet transform (T.800 F.3), in single precision.</summary>
internal static class IrreversibleWavelet
{
    // T.800 Table F.4. OpenJPEG scales the high-pass samples by 13318 / 8192 where the standard has 2 / K, which
    // is 0.003% less. That alone is why its output differs from this decoder's, by 1 in a few samples at 8 bits.
    private const float Alpha = -1.586134342059924f;
    private const float Beta = -0.052980118572961f;
    private const float Gamma = 0.882911075530934f;
    private const float Delta = 0.443506852043971f;
    private const float K = 1.230174104914001f;

    /// <summary>Rebuilds a tile-component from its sub-bands, in place. See <see cref="ReversibleWavelet.Inverse"/> for the layout.</summary>
    /// <param name="buffer">The coefficients, <paramref name="stride"/> per row.</param>
    /// <param name="stride">The width of the tile-component at the decoded resolution.</param>
    /// <param name="component">The tile-component.</param>
    /// <param name="line">A scratch line as long as the larger side of the tile-component.</param>
    public static void Inverse(float[] buffer, int stride, TileComponent component, float[] line)
    {
        for (int r = 1; r < component.DecodedResolutions; r++)
        {
            GridRectangle lower = component.Resolutions[r - 1].Bounds;
            GridRectangle bounds = component.Resolutions[r].Bounds;

            // T.800 F.3.2: the rows are synthesized first, then the columns.
            for (int y = 0; y < bounds.Height; y++)
            {
                Span<float> row = line.AsSpan(0, bounds.Width);
                WaveletLayout.Interleave(buffer.AsSpan(y * stride), 1, lower.Width, row, bounds.X0 & 1);
                Synthesize(row, bounds.X0 & 1);
                row.CopyTo(buffer.AsSpan(y * stride));
            }

            for (int x = 0; x < bounds.Width; x++)
            {
                Span<float> column = line.AsSpan(0, bounds.Height);
                WaveletLayout.Interleave(buffer.AsSpan(x), stride, lower.Height, column, bounds.Y0 & 1);
                Synthesize(column, bounds.Y0 & 1);
                WaveletLayout.Scatter(column, buffer.AsSpan(x), stride);
            }
        }
    }

    /// <summary>
    /// The 1D synthesis of T.800 F.3.8.2 on an interleaved line. The low-pass samples sit at the even
    /// coordinates, and <paramref name="firstLow"/> is the index of the first of them.
    /// </summary>
    private static void Synthesize(Span<float> line, int firstLow)
    {
        if (line.Length == 1)
        {
            // T.800 F.3.6: a single sample at an odd coordinate is a high-pass sample that holds twice the value.
            if (firstLow == 1)
            {
                line[0] *= 0.5f;
            }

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
}
