// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jxl.Modular;

/// <summary>
/// A channel of a stream that later channels take reference properties from. It keeps which of its rows have the
/// properties of the row above, a bit for each row and kind of property.
/// </summary>
internal sealed class JxlEarlierChannel
{
    /// <summary>The number of rows in a word of <see cref="EqualRows"/>.</summary>
    public const int RowsPerWord = 64;

    private const int Kinds = JxlModularPredict.ExtraPropsPerChannel;

    // The rows of a word are compared together up to this width, and one by one, in pieces of up to PieceSamples, above it.
    private const int MaxNarrowWidth = 16;
    private const int PieceSamples = 1024;

    // For each word and kind, the rows that were compared and those that were found equal. It takes a byte for
    // each row, and at least 64. A row has four bytes or more.
    private ulong[] rows;

    /// <summary>Initializes a new instance of the <see cref="JxlEarlierChannel"/> class.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="previous">The nearest channel before it with the same size and shifts, or <see langword="null"/>.</param>
    public JxlEarlierChannel(JxlModularChannel channel, JxlEarlierChannel previous)
    {
        this.Channel = channel;
        this.Previous = previous;
    }

    /// <summary>Gets the channel.</summary>
    public JxlModularChannel Channel { get; }

    /// <summary>Gets the nearest channel before it with the same size and shifts, or <see langword="null"/>.</summary>
    public JxlEarlierChannel Previous { get; }

    /// <summary>Finds the rows that have the properties of the row above. The channel must be finished.</summary>
    /// <param name="kinds">The kinds of property, a bit each.</param>
    /// <param name="word">The number of the first row, divided by <see cref="RowsPerWord"/>.</param>
    /// <param name="candidates">The rows to look at, a bit each, without row 0 of the channel.</param>
    /// <param name="comparedRows">The number of rows that were compared, once for each kind, to add to.</param>
    /// <returns>The candidates for which all of these properties are those of the row above.</returns>
    public ulong EqualRows(int kinds, int word, ulong candidates, ref long comparedRows)
    {
        this.rows ??= new ulong[(((this.Channel.H - 1) / RowsPerWord) + 1) * 2 * Kinds];
        Span<ulong> known = this.rows.AsSpan(word * 2 * Kinds, Kinds);
        Span<ulong> equal = this.rows.AsSpan((word * 2 * Kinds) + Kinds, Kinds);

        // Equal samples have equal absolute values. Equal differences may not: they wrap at 32 bits, and the sign is that of
        // before.
        kinds = (kinds & 2) != 0 ? kinds & ~1 : kinds;
        for (int kind = 0; kind < Kinds && candidates != 0; kind++)
        {
            if ((kinds >> kind & 1) == 0)
            {
                continue;
            }

            ulong missing = candidates & ~known[kind];
            if (missing != 0)
            {
                if (this.Channel.W <= MaxNarrowWidth)
                {
                    known[kind] = ulong.MaxValue;
                    equal[kind] = this.CompareNarrowRows(kind, word * RowsPerWord, ref comparedRows);
                }
                else
                {
                    known[kind] |= missing;
                    equal[kind] |= this.CompareRows(kind, word * RowsPerWord, missing, ref comparedRows);
                }
            }

            candidates &= equal[kind];
        }

        return candidates;
    }

    private ulong CompareNarrowRows(int kind, int firstRow, ref long comparedRows)
    {
        int w = this.Channel.W;
        int first = Math.Max(firstRow - 1, 0);
        int count = Math.Min(firstRow + RowsPerWord, this.Channel.H) - first;
        Span<int> values = stackalloc int[(RowsPerWord + 1) * MaxNarrowWidth];
        JxlReferenceProperties.Fill(this.Channel, first, count, kind, values);
        ulong equal = 0;
        for (int i = 1; i < count; i++)
        {
            if (values.Slice(i * w, w).SequenceEqual(values.Slice((i - 1) * w, w)))
            {
                equal |= 1UL << (first + i - firstRow);
            }
        }

        comparedRows += count - 1;
        return equal;
    }

    private ulong CompareRows(int kind, int firstRow, ulong missing, ref long comparedRows)
    {
        Span<int> values = stackalloc int[2 * (PieceSamples + 1)];
        ulong equal = 0;
        for (int i = 0; i < RowsPerWord; i++)
        {
            if ((missing >> i & 1) != 0)
            {
                comparedRows++;
                equal |= this.EqualsRowAbove(kind, firstRow + i, values) ? 1UL << i : 0;
            }
        }

        return equal;
    }

    private bool EqualsRowAbove(int kind, int y, Span<int> values)
    {
        ReadOnlySpan<int> row = this.Channel.Row(y);
        ReadOnlySpan<int> above = this.Channel.Row(y - 1);
        ReadOnlySpan<int> aboveThat = y > 1 ? this.Channel.Row(y - 2) : default;
        if (kind == 1)
        {
            return row.SequenceEqual(above);
        }

        // The first piece is small, as rows that differ mostly do so there.
        int size = PieceSamples / 16;
        for (int x = 0; x < row.Length; x += size, size = PieceSamples)
        {
            // The gradient needs the sample to the left. The first value of a later piece is not that of the row.
            int start = Math.Max(x - 1, 0);
            int count = Math.Min(x + size, row.Length) - start;
            Span<int> piece = values.Slice(0, count);
            Span<int> pieceAbove = values.Slice(count, count);
            JxlReferenceProperties.Fill(row.Slice(start, count), above.Slice(start, count), kind, piece);
            JxlReferenceProperties.Fill(above.Slice(start, count), aboveThat.IsEmpty ? default : aboveThat.Slice(start, count), kind, pieceAbove);
            if (!piece.Slice(x - start).SequenceEqual(pieceAbove.Slice(x - start)))
            {
                return false;
            }
        }

        return true;
    }
}
