// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Transform;

/// <summary>The inverse wavelet transform (T.800 F.3), with the filter of <typeparamref name="TSynthesis"/>.</summary>
/// <typeparam name="T">The type of the samples.</typeparam>
/// <typeparam name="TSynthesis">The filter.</typeparam>
internal static class InverseWavelet<T, TSynthesis>
    where T : unmanaged
    where TSynthesis : struct, IWaveletSynthesis<T>
{
    /// <summary>
    /// Rebuilds a tile-component from its sub-bands, in place. The buffer holds each resolution level's
    /// sub-bands around the level below: HL to the right, LH underneath, HH diagonally. Lines whose
    /// coefficients are all zero are left as they are, because they synthesize to zeros.
    /// </summary>
    /// <param name="buffer">The coefficients, <paramref name="stride"/> per row.</param>
    /// <param name="stride">The width of the tile-component at the decoded resolution.</param>
    /// <param name="component">The tile-component.</param>
    /// <param name="scratch">
    /// A buffer at least as long as the larger side of the tile-component. The columns are synthesized as many at a
    /// time as it holds, up to <see cref="WaveletLayout.StripWidth"/>.
    /// </param>
    public static void Run(T[] buffer, int stride, TileComponent component, T[] scratch)
    {
        TSynthesis synthesis = default;
        bool[] rowHasData = new bool[component.DecodedBounds.Height];
        for (int r = 1; r < component.DecodedResolutions; r++)
        {
            GridRectangle lower = component.Resolutions[r - 1].Bounds;
            GridRectangle bounds = component.Resolutions[r].Bounds;
            if (bounds.IsEmpty)
            {
                continue;
            }

            // T.800 F.3.2: the rows are synthesized first, then the columns.
            for (int y = 0; y < bounds.Height; y++)
            {
                Span<T> samples = buffer.AsSpan(y * stride, bounds.Width);
                rowHasData[y] = !WaveletLayout.IsZero<T>(samples);
                if (rowHasData[y])
                {
                    Span<T> row = scratch.AsSpan(0, bounds.Width);
                    WaveletLayout.Interleave(samples, lower.Width, row, bounds.X0 & 1);
                    synthesis.SynthesizeRow(row, bounds.X0 & 1);
                    row.CopyTo(samples);
                }
            }

            int stripWidth = Math.Min(WaveletLayout.StripWidth, scratch.Length / bounds.Height);
            for (int x = 0; x < bounds.Width; x += stripWidth)
            {
                int width = Math.Min(stripWidth, bounds.Width - x);
                if (!StripHasData(buffer, stride, x, width, rowHasData.AsSpan(0, bounds.Height)))
                {
                    continue;
                }

                Span<T> strip = scratch.AsSpan(0, bounds.Height * width);
                WaveletLayout.InterleaveStrip(buffer.AsSpan(x), stride, lower.Height, strip, width, bounds.Y0 & 1);
                synthesis.SynthesizeStrip(strip, width, bounds.Y0 & 1);
                WaveletLayout.ScatterStrip<T>(strip, width, buffer.AsSpan(x), stride);
            }
        }
    }

    private static bool StripHasData(T[] buffer, int stride, int x, int width, ReadOnlySpan<bool> rowHasData)
    {
        for (int y = 0; y < rowHasData.Length; y++)
        {
            if (rowHasData[y] && !WaveletLayout.IsZero<T>(buffer.AsSpan((y * stride) + x, width)))
            {
                return true;
            }
        }

        return false;
    }
}
