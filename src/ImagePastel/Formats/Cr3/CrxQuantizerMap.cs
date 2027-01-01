// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Threading;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// The quantizer parameters of a C-RAW image of codec version 0x200. All planes and bands share them.
/// </summary>
/// <remarks>
/// The numbers in the comments are the entries of docs/cr3/crx.md, which give the source of each rule and value.
/// </remarks>
internal sealed class CrxQuantizerMap : IDisposable
{
    // Entry 52. A value covers four columns and one row of the bands of the finest level.
    private const int ColumnsPerValue = 4;

    // Entry 59.
    private const int StepScaleBits = 3;

    private const int RowsPerCancellationCheck = 16;

    private readonly IMemoryOwner<byte> values;

    private readonly Size size;

    private CrxQuantizerMap(IMemoryOwner<byte> values, Size size)
    {
        this.values = values;
        this.size = size;
    }

    /// <summary>
    /// Gets the number of values in a row, and the number of rows (entry 52).
    /// </summary>
    /// <param name="plane">The size of a plane.</param>
    public static Size GetSize(Size plane)
    {
        int columns = (plane.Width + 1) / 2;
        return new Size((columns + ColumnsPerValue - 1) / ColumnsPerValue, (plane.Height + 1) / 2);
    }

    /// <summary>
    /// Decodes the map.
    /// </summary>
    /// <param name="data">The coded map, without padding.</param>
    /// <param name="plane">The size of a plane.</param>
    /// <param name="allocator">The allocator.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The map. The caller disposes it.</returns>
    /// <exception cref="InvalidImageContentException">The coded map is not valid.</exception>
    public static CrxQuantizerMap Decode(ReadOnlySpan<byte> data, Size plane, MemoryAllocator allocator, CancellationToken cancellationToken)
    {
        Size size = GetSize(plane);
        IMemoryOwner<byte> values = allocator.Allocate<byte>(size.Width * size.Height);
        try
        {
            using IMemoryOwner<int> buffer = allocator.Allocate<int>(size.Width, AllocationOptions.Clean);
            Span<int> row = buffer.Memory.Span.Slice(0, size.Width);
            var reader = new CrxBitReader(data);
            int k = 0;
            for (int y = 0; y < size.Height; y++)
            {
                if (y % RowsPerCancellationCheck == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                DecodeRow(ref reader, row, y == 0, ref k);
                if (reader.IsPastEnd)
                {
                    throw new InvalidImageContentException("CR3 quantizer map ends before its last value.");
                }

                Span<byte> target = values.Memory.Span.Slice(y * size.Width, size.Width);
                for (int x = 0; x < row.Length; x++)
                {
                    target[x] = (byte)row[x];
                }
            }

            if (!reader.IsInLastByte)
            {
                throw new InvalidImageContentException("CR3 quantizer map has data after its last value.");
            }

            return new CrxQuantizerMap(values, size);
        }
        catch
        {
            values.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Gets the quantizer steps of one row of a band. Column x of the band has the step at <c>x >> (3 - level)</c>.
    /// </summary>
    /// <param name="band">The band.</param>
    /// <param name="level">The level of the band: 1 is the finest, 3 the coarsest.</param>
    /// <param name="y">The row of the band.</param>
    /// <param name="steps">The steps, one for each column of the map.</param>
    public void GetSteps(CrxSubband band, int level, int y, Span<int> steps)
    {
        // Entries 56 to 58: a row of a coarser level has the mean of its two or four rows here, and the last row stands for
        // those after it.
        ReadOnlySpan<byte> map = this.values.Memory.Span;
        steps.Clear();
        int rows = 1 << (level - 1);
        for (int i = 0; i < rows; i++)
        {
            int row = Math.Min((y * rows) + i, this.size.Height - 1);
            ReadOnlySpan<byte> source = map.Slice(row * this.size.Width, this.size.Width);
            for (int x = 0; x < steps.Length; x++)
            {
                steps[x] += source[x];
            }
        }

        for (int x = 0; x < steps.Length; x++)
        {
            int parameter = CrxQuantizer.MinParameter + (steps[x] >> (level - 1));

            // Entry 59.
            steps[x] = CrxQuantizer.LimitStep((((long)CrxQuantizer.GetStep(parameter) * band.StepScale) >> StepScaleBits) + band.StepOffset);
        }
    }

    public void Dispose() => this.values.Dispose();

    // Entry 53: as a lossless plane, but without runs, and with 0 above the first row. The row above is decoded over.
    private static void DecodeRow(ref CrxBitReader reader, Span<int> row, bool isFirstRow, ref int k)
    {
        int a = row[0];
        int c = a;
        for (int x = 0; x < row.Length; x++)
        {
            int b = row[x];
            int symbol = reader.ReadMapSymbol(k);

            // Entry 55.
            int value = CrxCoding.PredictMedianEdge(a, b, c) + CrxCoding.ToSigned(symbol);
            if ((uint)value > CrxQuantizer.MaxParameter - CrxQuantizer.MinParameter)
            {
                throw new InvalidImageContentException($"CR3 quantizer map has the parameter {value + CrxQuantizer.MinParameter}.");
            }

            int estimate = isFirstRow || x == row.Length - 1 ? symbol : (symbol >> 1) + Math.Abs(row[x + 1] - b);
            k = CrxCoding.UpdateParameter(k, estimate);
            row[x] = value;
            a = value;
            c = b;
        }
    }
}
