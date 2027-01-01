// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Transform;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Undoes one level of the wavelet of a C-RAW plane, a row at a time. It keeps four rows and takes each row of the
/// coarser level and of its own three bands when it needs it.
/// </summary>
/// <remarks>
/// The numbers in the comments are the entries of docs/cr3/crx.md, which give the source of each rule and value.
/// </remarks>
internal sealed class CrxWaveletLevel
{
    private const int HeldRows = 4;

    private readonly CrxWaveletLevel coarser;

    private readonly CrxBandDecoder ll;

    private readonly CrxBandDecoder hl;

    private readonly CrxBandDecoder lh;

    private readonly CrxBandDecoder hh;

    private readonly Size size;

    private readonly bool hasLeftTile;

    private readonly int lineLength;

    // The even rows are done when the odd row before them is, so two of them and two rows of high coefficients remain.
    private readonly Memory<int> lines;

    private int y;

    /// <summary>
    /// Initializes a new instance of the <see cref="CrxWaveletLevel"/> class.
    /// </summary>
    /// <param name="coarser">The next coarser level, or null if <paramref name="ll"/> takes its place.</param>
    /// <param name="ll">The LL band, or null.</param>
    /// <param name="hl">The band of high horizontal frequencies.</param>
    /// <param name="lh">The band of high vertical frequencies.</param>
    /// <param name="hh">The band of high frequencies in both directions.</param>
    /// <param name="size">The size of the output.</param>
    /// <param name="hasLeftTile">Whether the HL and HH bands start with a column of the tile to the left.</param>
    /// <param name="hasRightTile">Whether the HL and HH bands end with a column of the tile to the right.</param>
    /// <param name="buffer">A buffer of <see cref="GetBufferLength"/> values.</param>
    public CrxWaveletLevel(
        CrxWaveletLevel coarser,
        CrxBandDecoder ll,
        CrxBandDecoder hl,
        CrxBandDecoder lh,
        CrxBandDecoder hh,
        Size size,
        bool hasLeftTile,
        bool hasRightTile,
        Memory<int> buffer)
    {
        this.coarser = coarser;
        this.ll = ll;
        this.hl = hl;
        this.lh = lh;
        this.hh = hh;
        this.size = size;
        this.hasLeftTile = hasLeftTile;
        this.lineLength = GetLineLength(size.Width, hasLeftTile, hasRightTile);
        this.lines = buffer;
    }

    /// <summary>
    /// Gets the length of the buffer that a level needs.
    /// </summary>
    /// <param name="width">The width of the output.</param>
    /// <param name="hasLeftTile">Whether there is a tile to the left.</param>
    /// <param name="hasRightTile">Whether there is a tile to the right.</param>
    public static int GetBufferLength(int width, bool hasLeftTile, bool hasRightTile)
        => HeldRows * GetLineLength(width, hasLeftTile, hasRightTile);

    /// <summary>
    /// Gets the next row of the output.
    /// </summary>
    /// <returns>The row, which the next call can change.</returns>
    /// <exception cref="InvalidImageContentException">A coded band is not valid.</exception>
    public ReadOnlySpan<int> ReadRow()
    {
        // Entry 62: the lines are done horizontally when they are read, and then vertically. Entry 63: a row outside the
        // plane is the one on the other side.
        int y = this.y++;
        int pair = y >> 1;
        Span<int> even = this.GetRow(pair & 1);
        if (y == 0)
        {
            Span<int> first = this.ReadHighLine(0);
            this.ReadLowLine(0);
            ReversibleWavelet.LiftLow(even, first, first);
            return even;
        }

        if ((y & 1) == 0)
        {
            return even;
        }

        Span<int> high = this.GetRow(2 + (pair & 1));
        Span<int> nextEven = even;
        if (y + 1 < this.size.Height)
        {
            nextEven = this.ReadLowLine(pair + 1);
            Span<int> nextHigh = y + 2 < this.size.Height ? this.ReadHighLine(pair + 1) : high;
            ReversibleWavelet.LiftLow(nextEven, high, nextHigh);
        }

        ReversibleWavelet.LiftHigh(high, even, nextEven);
        return high;
    }

    // Entry 64: the line has room for the column of each other tile, next to the output.
    private static int GetLineLength(int width, bool hasLeftTile, bool hasRightTile)
        => width + (hasLeftTile ? 1 : 0) + (hasRightTile ? 1 : 0);

    private Span<int> GetLine(int index) => this.lines.Span.Slice(index * this.lineLength, this.lineLength);

    private Span<int> GetRow(int index) => this.GetLine(index).Slice(this.hasLeftTile ? 1 : 0, this.size.Width);

    private Span<int> ReadLowLine(int pair)
    {
        int index = pair & 1;
        Span<int> line = this.GetLine(index);
        int firstLow = this.hasLeftTile ? 1 : 0;
        if (this.coarser is null)
        {
            this.ll.ReadRow(line, firstLow);
        }
        else
        {
            ReadOnlySpan<int> low = this.coarser.ReadRow();
            for (int x = 0, at = firstLow; at < line.Length; x++, at += 2)
            {
                line[at] = low[x];
            }
        }

        this.hl.ReadRow(line, 1 - firstLow);
        default(ReversibleWavelet).SynthesizeRow(line, firstLow);
        return this.GetRow(index);
    }

    private Span<int> ReadHighLine(int pair)
    {
        int index = 2 + (pair & 1);
        Span<int> line = this.GetLine(index);
        int firstLow = this.hasLeftTile ? 1 : 0;
        this.lh.ReadRow(line, firstLow);
        this.hh.ReadRow(line, 1 - firstLow);
        default(ReversibleWavelet).SynthesizeRow(line, firstLow);
        return this.GetRow(index);
    }
}
