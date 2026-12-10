// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Transform;

/// <summary>
/// Moves one line of a tile-component between the coefficient buffer, where the low-pass samples come before
/// the high-pass ones, and the interleaved order that the synthesis filters work on (T.800 F.3.3).
/// </summary>
internal static class WaveletLayout
{
    /// <summary>Interleaves a line of the buffer into <paramref name="line"/>.</summary>
    /// <param name="source">The buffer, from the line's first sample.</param>
    /// <param name="step">The distance between the line's samples in the buffer: 1 for a row, the stride for a column.</param>
    /// <param name="lowCount">The number of low-pass samples in the line.</param>
    /// <param name="line">The interleaved line.</param>
    /// <param name="firstLow">The index in <paramref name="line"/> of the first low-pass sample: the parity of the line's first coordinate.</param>
    public static void Interleave<T>(ReadOnlySpan<T> source, int step, int lowCount, Span<T> line, int firstLow)
    {
        int position = 0;
        for (int i = firstLow; i < line.Length; i += 2, position += step)
        {
            line[i] = source[position];
        }

        position = lowCount * step;
        for (int i = 1 - firstLow; i < line.Length; i += 2, position += step)
        {
            line[i] = source[position];
        }
    }

    /// <summary>Writes a line back to a column of the buffer.</summary>
    public static void Scatter<T>(ReadOnlySpan<T> line, Span<T> destination, int stride)
    {
        for (int i = 0, position = 0; i < line.Length; i++, position += stride)
        {
            destination[position] = line[i];
        }
    }
}
