// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Threading;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Decodes one plane of a lossless CRX image: a median edge predictor, adaptive Golomb-Rice codes and a run mode.
/// </summary>
/// <remarks>
/// The numbers in the comments are the entries of docs/cr3/crx.md, which give the source of each rule and value.
/// The neighbours are named as in ITU-T T.87: a is to the left, b above, c above left and d above right.
/// </remarks>
internal static class CrxPlaneDecoder
{
    /// <summary>
    /// The only bit depth that the rules are known for (entry 7).
    /// </summary>
    public const int BitsPerSample = 14;

    // Entry 7.
    private const int MaxSample = (1 << BitsPerSample) - 1;
    private const int SampleOffset = 1 << (BitsPerSample - 1);

    private const int RowsPerCancellationCheck = 16;

    /// <summary>
    /// Decodes a plane into its places in the mosaic.
    /// </summary>
    /// <param name="data">The coded plane, without padding.</param>
    /// <param name="plane">The plane, which lies inside the mosaic.</param>
    /// <param name="mosaic">The whole sensor.</param>
    /// <param name="allocator">The allocator for two rows of samples.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <exception cref="InvalidImageContentException">The coded plane is not valid.</exception>
    public static void Decode(ReadOnlySpan<byte> data, CrxPlane plane, Buffer2D<ushort> mosaic, MemoryAllocator allocator, CancellationToken cancellationToken)
    {
        int width = plane.Size.Width;
        using IMemoryOwner<ushort> rows = allocator.Allocate<ushort>(2 * width);
        Span<ushort> above = rows.Memory.Span.Slice(0, width);
        Span<ushort> row = rows.Memory.Span.Slice(width, width);

        // Entry 13.
        above.Fill(SampleOffset);

        var reader = new CrxBitReader(data);

        // Entries 15, 16 and 28.
        int k = 0;
        int runIndex = 0;
        for (int y = 0; y < plane.Size.Height; y++)
        {
            if (y % RowsPerCancellationCheck == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            DecodeRow(ref reader, above, row, y == 0, ref k, ref runIndex);
            if (reader.IsPastEnd)
            {
                throw new InvalidImageContentException("CR3 raw plane ends before its last sample.");
            }

            Span<ushort> target = mosaic.DangerousGetRowSpan(plane.Origin.Y + (2 * y)).Slice(plane.Origin.X);
            for (int x = 0; x < row.Length; x++)
            {
                target[2 * x] = row[x];
            }

            Span<ushort> decoded = row;
            row = above;
            above = decoded;
        }

        // Entry 2: the header says where a plane's last byte is, so another place means that the data is damaged.
        if (!reader.IsInLastByte)
        {
            throw new InvalidImageContentException("CR3 raw plane has data after its last sample.");
        }
    }

    private static void DecodeRow(ref CrxBitReader reader, ReadOnlySpan<ushort> above, Span<ushort> row, bool isFirstRow, ref int k, ref int runIndex)
    {
        int last = row.Length - 1;

        // Entry 14: left of the first column, a and c are b.
        int a = above[0];
        int c = a;
        int x = 0;
        while (x < row.Length)
        {
            int b = above[x];
            int prediction;

            // Entries 22 and 23.
            if (x < last && a == b && b == above[x + 1])
            {
                x = CrxCoding.DecodeRun(ref reader, row, x, (ushort)a, ref runIndex);
                if (x == row.Length)
                {
                    return;
                }

                // Entry 30.
                b = above[x];
                prediction = b;
            }
            else
            {
                prediction = CrxCoding.PredictMedianEdge(a, b, c);
            }

            // Entry 8.
            int symbol = reader.ReadSymbol(k);
            int sample = prediction + CrxCoding.ToSigned(symbol);

            // This also limits k: see entry 21.
            if ((uint)sample > MaxSample)
            {
                throw new InvalidImageContentException($"CR3 raw plane has a sample outside {BitsPerSample} bits.");
            }

            row[x] = (ushort)sample;

            // Entries 18 to 20 and 31.
            int estimate = isFirstRow || x == last ? symbol : (symbol >> 1) + Math.Abs(above[x + 1] - b);
            k = CrxCoding.UpdateParameter(k, estimate);
            a = sample;
            c = b;
            x++;
        }
    }
}
