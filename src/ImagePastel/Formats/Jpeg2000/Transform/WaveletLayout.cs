// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Runtime.InteropServices;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Transform;

/// <summary>
/// Moves lines of a tile-component between the coefficient buffer, where the low-pass samples come before
/// the high-pass ones, and the interleaved order that the synthesis filters work on (T.800 F.3.3). A row is one
/// line. Columns move as a strip of neighbouring lines, so that each memory access reaches all of them.
/// </summary>
internal static class WaveletLayout
{
    /// <summary>The most columns in a strip: a cache line of 4-byte samples.</summary>
    public const int StripWidth = 16;

    /// <summary>Interleaves a row of the buffer into <paramref name="line"/>.</summary>
    /// <param name="source">The buffer, from the row's first sample.</param>
    /// <param name="lowCount">The number of low-pass samples in the row.</param>
    /// <param name="line">The interleaved row.</param>
    /// <param name="firstLow">The index in <paramref name="line"/> of the first low-pass sample: the parity of the row's first coordinate.</param>
    public static void Interleave<T>(ReadOnlySpan<T> source, int lowCount, Span<T> line, int firstLow)
    {
        int position = 0;
        for (int i = firstLow; i < line.Length; i += 2, position++)
        {
            line[i] = source[position];
        }

        position = lowCount;
        for (int i = 1 - firstLow; i < line.Length; i += 2, position++)
        {
            line[i] = source[position];
        }
    }

    /// <summary>Interleaves a strip of columns into <paramref name="strip"/>, which holds <paramref name="width"/> samples per row.</summary>
    /// <param name="source">The buffer, from the strip's first sample.</param>
    /// <param name="stride">The distance between rows in the buffer.</param>
    /// <param name="lowCount">The number of low-pass rows.</param>
    /// <param name="strip">The interleaved strip.</param>
    /// <param name="width">The number of columns.</param>
    /// <param name="firstLow">The index of the first low-pass row in <paramref name="strip"/>.</param>
    public static void InterleaveStrip<T>(ReadOnlySpan<T> source, int stride, int lowCount, Span<T> strip, int width, int firstLow)
    {
        int height = strip.Length / width;
        int row = 0;
        for (int i = firstLow; i < height; i += 2, row++)
        {
            source.Slice(row * stride, width).CopyTo(strip.Slice(i * width));
        }

        row = lowCount;
        for (int i = 1 - firstLow; i < height; i += 2, row++)
        {
            source.Slice(row * stride, width).CopyTo(strip.Slice(i * width));
        }
    }

    /// <summary>Writes a strip of columns back to the buffer.</summary>
    public static void ScatterStrip<T>(ReadOnlySpan<T> strip, int width, Span<T> destination, int stride)
    {
        int height = strip.Length / width;
        for (int y = 0; y < height; y++)
        {
            strip.Slice(y * width, width).CopyTo(destination.Slice(y * stride));
        }
    }

    /// <summary>Gets a value indicating whether every bit of the samples is zero. The filters map such a line to itself.</summary>
    public static bool IsZero<T>(ReadOnlySpan<T> samples)
        where T : unmanaged
    {
        ReadOnlySpan<int> bits = MemoryMarshal.Cast<T, int>(samples);
#if NETCOREAPP3_0_OR_GREATER
        return bits.IndexOfAnyExcept(0) < 0;
#else
        foreach (int value in bits)
        {
            if (value != 0)
            {
                return false;
            }
        }

        return true;
#endif
    }
}
