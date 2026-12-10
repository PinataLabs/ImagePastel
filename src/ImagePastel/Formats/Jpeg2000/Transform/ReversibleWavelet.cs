// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Transform;

/// <summary>The inverse of the reversible 5-3 wavelet transform (T.800 F.3), in integers.</summary>
internal static class ReversibleWavelet
{
    /// <summary>
    /// Rebuilds a tile-component from its sub-bands, in place. The buffer holds each resolution level's
    /// sub-bands around the level below: HL to the right, LH underneath, HH diagonally.
    /// </summary>
    /// <param name="buffer">The coefficients, <paramref name="stride"/> per row.</param>
    /// <param name="stride">The width of the tile-component at the decoded resolution.</param>
    /// <param name="component">The tile-component.</param>
    /// <param name="line">A scratch line as long as the larger side of the tile-component.</param>
    public static void Inverse(int[] buffer, int stride, TileComponent component, int[] line)
    {
        for (int r = 1; r < component.DecodedResolutions; r++)
        {
            GridRectangle lower = component.Resolutions[r - 1].Bounds;
            GridRectangle bounds = component.Resolutions[r].Bounds;

            // T.800 F.3.2: the rows are synthesized first, then the columns.
            for (int y = 0; y < bounds.Height; y++)
            {
                Span<int> row = line.AsSpan(0, bounds.Width);
                WaveletLayout.Interleave(buffer.AsSpan(y * stride), 1, lower.Width, row, bounds.X0 & 1);
                Synthesize(row, bounds.X0 & 1);
                row.CopyTo(buffer.AsSpan(y * stride));
            }

            for (int x = 0; x < bounds.Width; x++)
            {
                Span<int> column = line.AsSpan(0, bounds.Height);
                WaveletLayout.Interleave(buffer.AsSpan(x), stride, lower.Height, column, bounds.Y0 & 1);
                Synthesize(column, bounds.Y0 & 1);
                WaveletLayout.Scatter(column, buffer.AsSpan(x), stride);
            }
        }
    }

    /// <summary>
    /// The 1D synthesis of T.800 F.3.8.1 on an interleaved line. The low-pass samples sit at the even
    /// coordinates, and <paramref name="firstLow"/> is the index of the first of them.
    /// </summary>
    private static void Synthesize(Span<int> line, int firstLow)
    {
        int length = line.Length;
        if (length == 1)
        {
            // T.800 F.3.6: a single sample at an odd coordinate is a high-pass sample that holds twice the value.
            // The standard gives no meaning to an odd one. OpenJPEG halves it towards zero, and its encoder
            // writes such values for a tile one sample wide, so the decoder does the same.
            if (firstLow == 1)
            {
                line[0] /= 2;
            }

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
}
