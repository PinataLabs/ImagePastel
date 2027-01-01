// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Decodes one band of a C-RAW plane, a row at a time. Each band has its own place in the coded data, because the
/// wavelet needs rows of all the bands at the same time.
/// </summary>
/// <remarks>
/// The numbers in the comments are the entries of docs/cr3/crx.md, which give the source of each rule and value.
/// </remarks>
internal sealed class CrxBandDecoder
{
    // Entry 48.
    private const int MaxParameter = 15;

    private readonly ReadOnlyMemory<byte> data;

    private readonly CrxSubband band;

    private readonly Size size;

    private readonly int level;

    private readonly bool isLow;

    private readonly CrxQuantizerMap map;

    // The coefficients of the last row, before they are multiplied. The next row is decoded over them.
    private readonly Memory<int> row;

    // Entries 45 and 46: K after each column of the last row, and a 0 after the last column. Not used in the LL band.
    private readonly Memory<int> parameters;

    private readonly Memory<int> steps;

    private CrxBitReader.State position;

    private int k;

    private int runIndex;

    private int y;

    /// <summary>
    /// Initializes a new instance of the <see cref="CrxBandDecoder"/> class.
    /// </summary>
    /// <param name="data">The coded band, without padding.</param>
    /// <param name="band">The band.</param>
    /// <param name="size">The number of coefficients in a row, and the number of rows.</param>
    /// <param name="level">The level of the band: 1 is the finest, 3 the coarsest.</param>
    /// <param name="isLow">Whether this is the LL band, which is coded in another way than the others.</param>
    /// <param name="map">The quantizer map, or null if the image has none.</param>
    /// <param name="buffer">Zeros, <see cref="GetBufferLength"/> of them.</param>
    public CrxBandDecoder(ReadOnlyMemory<byte> data, CrxSubband band, Size size, int level, bool isLow, CrxQuantizerMap map, Memory<int> buffer)
    {
        this.data = data;
        this.band = band;
        this.size = size;
        this.level = level;
        this.isLow = isLow;
        this.map = map;
        this.row = buffer.Slice(0, size.Width);
        this.parameters = buffer.Slice(size.Width, size.Width + 1);
        this.steps = buffer.Slice((2 * size.Width) + 1);
    }

    /// <summary>
    /// Gets the length of the buffer that a band needs.
    /// </summary>
    /// <param name="width">The number of coefficients in a row.</param>
    /// <param name="mapWidth">The number of values in a row of the quantizer map.</param>
    public static int GetBufferLength(int width, int mapWidth) => (2 * width) + 1 + mapWidth;

    /// <summary>
    /// Decodes the next row, multiplies it by its steps and writes it to every second place of a line.
    /// </summary>
    /// <param name="line">The line, which can be too short for the last coefficient.</param>
    /// <param name="start">The place of the first coefficient.</param>
    /// <exception cref="InvalidImageContentException">The coded band is not valid.</exception>
    public void ReadRow(Span<int> line, int start)
    {
        Span<int> row = this.row.Span;
        var reader = new CrxBitReader(this.data.Span, this.position);
        if (this.isLow)
        {
            this.DecodeLowRow(ref reader, row);
        }
        else
        {
            this.DecodeHighRow(ref reader, row);
        }

        if (reader.IsPastEnd)
        {
            throw new InvalidImageContentException("CR3 raw band ends before its last coefficient.");
        }

        if (this.y == this.size.Height - 1 && !reader.IsInLastByte)
        {
            throw new InvalidImageContentException("CR3 raw band has data after its last coefficient.");
        }

        this.position = reader.Position;
        this.Multiply(row, line, start);
        this.y++;
    }

    // Entry 39: as a lossless plane, but with 0 above the first row and a limit for K. A value that grows too large is
    // found when the row is multiplied, before the next row uses it. The step is at least 1, so it cannot hide one.
    private void DecodeLowRow(ref CrxBitReader reader, Span<int> row)
    {
        int last = row.Length - 1;
        int a = row[0];
        int c = a;
        int x = 0;
        while (x < row.Length)
        {
            int b = row[x];
            int prediction;
            if (x < last && a == b && b == row[x + 1])
            {
                x = CrxCoding.DecodeRun(ref reader, row, x, a, ref this.runIndex);
                if (x == row.Length)
                {
                    return;
                }

                b = row[x];
                prediction = b;
            }
            else
            {
                prediction = CrxCoding.PredictMedianEdge(a, b, c);
            }

            int symbol = reader.ReadSymbol(this.k);
            int value = prediction + CrxCoding.ToSigned(symbol);
            int estimate = this.y == 0 || x == last ? symbol : (symbol >> 1) + Math.Abs(row[x + 1] - b);
            this.k = Math.Min(CrxCoding.UpdateParameter(this.k, estimate), MaxParameter);
            row[x] = value;
            a = value;
            c = b;
            x++;
        }
    }

    private void DecodeHighRow(ref CrxBitReader reader, Span<int> row)
    {
        Span<int> parameters = this.parameters.Span;
        int last = row.Length - 1;
        int k = this.k;
        int a = 0;
        int x = 0;
        while (x < row.Length)
        {
            // Entries 41 and 42.
            int excluded = 0;
            if (x < last && (a | row[x] | row[x + 1]) == 0)
            {
                int start = x;
                x = CrxCoding.DecodeRun(ref reader, row, x, 0, ref this.runIndex);
                parameters.Slice(start, x - start).Clear();
                if (x == row.Length)
                {
                    break;
                }

                excluded = 1;
            }

            // Entry 40.
            int symbol = reader.ReadSymbol(k);
            a = CrxCoding.ToSigned(symbol + excluded);
            row[x] = a;

            // Entries 43 to 48. The zeros in the buffer leave out the first row and the last column.
            k = Math.Min(CrxCoding.UpdateParameter(k, symbol), MaxParameter);
            if (parameters[x + 1] - k > 1)
            {
                k++;
            }

            parameters[x] = k;
            x++;
        }

        this.k = k;
    }

    // Entry 49.
    private void Multiply(ReadOnlySpan<int> row, Span<int> line, int start)
    {
        int count = Math.Min(row.Length, (line.Length - start + 1) / 2);
        if (this.band.StepScale == 0)
        {
            int step = CrxQuantizer.LimitStep(this.band.StepOffset);
            for (int x = 0; x < count; x++)
            {
                line[start + (2 * x)] = Multiply(row[x], step);
            }

            return;
        }

        Span<int> steps = this.steps.Span;
        this.map.GetSteps(this.band, this.level, this.y, steps);
        int shift = 3 - this.level;
        for (int x = 0; x < count; x++)
        {
            line[start + (2 * x)] = Multiply(row[x], steps[x >> shift]);
        }
    }

    private static int Multiply(int coefficient, int step)
    {
        long product = (long)coefficient * step;
        if (Math.Abs(product) > CrxQuantizer.MaxCoefficient)
        {
            throw new InvalidImageContentException($"CR3 raw band has a coefficient above {CrxQuantizer.MaxCoefficient}.");
        }

        return (int)product;
    }
}
