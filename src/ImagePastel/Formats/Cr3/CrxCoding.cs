// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Runtime.CompilerServices;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// The steps that the lossless planes, the wavelet bands and the quantizer map of a CRX image share.
/// </summary>
/// <remarks>
/// The numbers in the comments are the entries of docs/cr3/crx.md, which give the source of each rule and value.
/// The neighbours are named as in ITU-T T.87: a is to the left, b above, c above left and d above right.
/// </remarks>
internal static class CrxCoding
{
    // Entry 28.
    private const int MaxRunIndex = 31;

    /// <summary>
    /// Gets the table J, the number of bits of a run's remainder at each run index (entries 25 to 27).
    /// </summary>
    private static ReadOnlySpan<byte> RunBits => new byte[]
    {
        0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3,
        4, 4, 5, 5, 6, 6, 7, 7, 8, 9, 10, 11, 12, 13, 14, 15,
    };

    /// <summary>
    /// Gets the signed number that a symbol stands for (entry 8).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ToSigned(int symbol) => (symbol >> 1) ^ -(symbol & 1);

    // Entry 12.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int PredictMedianEdge(int a, int b, int c)
    {
        int minimum = Math.Min(a, b);
        int maximum = Math.Max(a, b);
        return c >= maximum ? minimum : c <= minimum ? maximum : a + b - c;
    }

    // Entry 17.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int UpdateParameter(int k, int estimate)
    {
        if (estimate < (1 << k) >> 1)
        {
            return k - 1;
        }

        int quotient = estimate >> k;
        return quotient >= 6 ? k + 2 : quotient >= 3 ? k + 1 : k;
    }

    /// <summary>
    /// Reads a run of samples that equal the one before it: entries 24, 28 and 29.
    /// </summary>
    /// <returns>The column after the run, which is <paramref name="x"/> if there is none.</returns>
    public static int DecodeRun<T>(ref CrxBitReader reader, Span<T> row, int x, T value, ref int runIndex)
        where T : unmanaged
    {
        if (!reader.ReadBit())
        {
            return x;
        }

        int start = x;
        x++;
        while (x < row.Length)
        {
            int remainderBits = RunBits[runIndex];
            if (!reader.ReadBit())
            {
                x += reader.ReadBits(remainderBits);
                if (x >= row.Length)
                {
                    throw new InvalidImageContentException("CR3 raw plane has a run past the end of its row.");
                }

                runIndex = Math.Max(runIndex - 1, 0);
                break;
            }

            x += 1 << remainderBits;
            if (x <= row.Length)
            {
                runIndex = Math.Min(runIndex + 1, MaxRunIndex);
            }
        }

        x = Math.Min(x, row.Length);
        row.Slice(start, x - start).Fill(value);
        return x;
    }
}
