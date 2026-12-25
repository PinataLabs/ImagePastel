// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace PinataLabs.ImagePastel.Formats.Jxl.Modular;

/// <summary>
/// The properties that an MA tree takes from the channels before the one being decoded: only those that the tree tests.
/// They can be read one by one, or prepared for all samples of a block of rows.
/// </summary>
/// <remarks>
/// A departure from libjxl, which fills all properties of the earlier channels for each sample. A tree can test 240 of
/// them, while a sample meets ten. The earlier channels are complete, so the values of a property that many samples test
/// can be found at once. A block of a narrow channel has several rows.
/// </remarks>
internal sealed class JxlReferenceProperties
{
    private const int MinBlockSamples = 256;

    // For each property, how far back its channel is and which of the four of that channel it is: |v|, v,
    // |v - gradient| or v - gradient.
    private readonly int[] distances;
    private readonly int[] kinds;

    // For each distance, the kinds that the tree tests, a bit each, and the channel, or null if there is none.
    private readonly int[] testedKinds;
    private readonly JxlEarlierChannel[] sources;

    // The end of the rows that each property is prepared for.
    private readonly int[] preparedRows;

    // For each property, how often it was found for one sample of this block.
    private readonly int[] finds;
    private int width;
    private int height;
    private int blockRows;
    private int row;
    private int rowStart;
    private int findsPerBlock;
    private int firstRow;
    private int endRow;

    // The rows of a word that equal the row above them, from the first one that was asked for, and the end of the word.
    private ulong equalRows;
    private int equalRowsEnd;
    private long comparedRows;

    /// <summary>Initializes a new instance of the <see cref="JxlReferenceProperties"/> class.</summary>
    /// <param name="references">The number of each property, counted from the first one of the nearest earlier channel. Each channel has four.</param>
    public JxlReferenceProperties(int[] references)
    {
        this.distances = new int[references.Length];
        this.kinds = new int[references.Length];
        this.preparedRows = new int[references.Length];
        this.finds = new int[references.Length];
        int channels = 0;
        for (int p = 0; p < references.Length; p++)
        {
            this.distances[p] = Math.DivRem(references[p], JxlModularPredict.ExtraPropsPerChannel, out this.kinds[p]);
            channels = Math.Max(channels, this.distances[p] + 1);
        }

        this.sources = new JxlEarlierChannel[channels];
        this.testedKinds = new int[channels];
        for (int p = 0; p < references.Length; p++)
        {
            this.testedKinds[this.distances[p]] |= 1 << this.kinds[p];
        }
    }

    /// <summary>Gets the number of properties.</summary>
    public int Count => this.kinds.Length;

    /// <summary>Gets the prepared values: those of property p start at p * <see cref="Stride"/>.</summary>
    public int[] Values { get; private set; } = Array.Empty<int>();

    /// <summary>Gets the distance from the value of one property to that of the next, which is the size of a block.</summary>
    public int Stride { get; private set; }

    /// <summary>Gets a value indicating whether the values of a block take no more than the allocator's limit for one buffer.</summary>
    public bool CanPrepare { get; private set; }

    /// <summary>Gets the number of samples of the block.</summary>
    public int BlockSamples => (this.endRow - this.firstRow) * this.width;

    /// <summary>Gets the index of the value of property 0 for the first sample of the row.</summary>
    public int RowStart => this.rowStart;

    /// <summary>Gets the number of values that were prepared, for all channels.</summary>
    public long PreparedValues { get; private set; }

    /// <summary>Gets the number of rows of earlier channels that were compared with the row above them, once for each kind of property, for all channels.</summary>
    public long ComparedRows => this.comparedRows;

    /// <summary>Starts a channel.</summary>
    /// <param name="earlier">The channels before it, which are finished.</param>
    /// <param name="chan">The index of the channel.</param>
    public void StartChannel(JxlEarlierChannels earlier, int chan)
    {
        JxlModularImage image = earlier.Image;
        JxlModularChannel channel = image.Channel[chan];
        earlier.FindSources(chan, this.sources);
        this.width = channel.W;
        this.height = channel.H;
        this.blockRows = Math.Min(channel.H, ((MinBlockSamples - 1) / channel.W) + 1);
        this.Stride = this.blockRows * channel.W;

        // A palette can be so wide that the size overflows an int. The lookups need an array, so the allocator does not
        // provide it.
        this.CanPrepare = (long)this.Count * this.Stride * sizeof(int) <= Math.Min(image.Allocator.SingleBufferAllocationLimitBytes, int.MaxValue);

        // Preparing a row takes about as long as finding an eighth of a value, and a value more for each 32 samples.
        this.findsPerBlock = (this.blockRows / 8) + (this.Stride / 32) + 1;
        this.firstRow = 0;
        this.endRow = 0;
        this.equalRowsEnd = 0;
        Array.Clear(this.preparedRows, 0, this.preparedRows.Length);
    }

    /// <summary>Starts a row, which must be the one after the last row or row 0.</summary>
    /// <param name="y">The row.</param>
    /// <returns><see langword="true"/> if it starts a block.</returns>
    public bool StartRow(int y)
    {
        this.row = y;
        this.rowStart = (y - this.firstRow) * this.width;
        if (y < this.endRow || this.Count == 0)
        {
            return false;
        }

        Array.Clear(this.finds, 0, this.finds.Length);
        this.rowStart = 0;
        this.firstRow = y;
        this.endRow = Math.Min(y + this.blockRows, this.height);
        return true;
    }

    /// <summary>Prepares a property for the block, if it is not. Only if <see cref="CanPrepare"/>.</summary>
    /// <param name="property">The property.</param>
    public void Prepare(int property)
    {
        if (this.preparedRows[property] >= this.endRow)
        {
            return;
        }

        // Only the first property of a channel can find the array too small.
        if (this.Values.Length < this.Count * this.Stride)
        {
            this.Values = new int[this.Count * this.Stride];
        }

        Span<int> values = this.Values.AsSpan(property * this.Stride, this.Stride);
        JxlModularChannel channel = this.sources[this.distances[property]]?.Channel;
        if (channel == null)
        {
            // The values are those of all blocks.
            values.Clear();
            this.PreparedValues += this.Stride;
            this.preparedRows[property] = this.height;
            return;
        }

        this.PreparedValues += this.BlockSamples;
        this.preparedRows[property] = this.endRow;

        Fill(channel, this.firstRow, this.endRow - this.firstRow, this.kinds[property], values);
    }

    /// <summary>
    /// Returns the value of a property for a sample of the row. It prepares the property once finding its values one by one
    /// has taken as long in this block, or much sooner if the block before needed it.
    /// </summary>
    /// <param name="property">The property.</param>
    /// <param name="x">The column of the sample.</param>
    /// <returns>The value.</returns>
    public int Get(int property, int x)
    {
        int preparedEnd = this.preparedRows[property];
        if (preparedEnd < this.endRow)
        {
            // Properties 0 and 1 of a channel take a quarter of the time of the others to prepare.
            int limit = this.kinds[property] < 2 ? this.findsPerBlock / 4 : this.findsPerBlock;
            limit = preparedEnd == this.firstRow && preparedEnd > 0 ? limit / 4 : limit;
            if (this.finds[property]++ < limit || !this.CanPrepare)
            {
                return this.Find(property, x);
            }

            this.Prepare(property);
        }

        return this.Values[(property * this.Stride) + this.rowStart + x];
    }

    // JxlModularPredict.PrecomputeReference for one sample.
    private int Find(int property, int x)
    {
        JxlModularChannel channel = this.sources[this.distances[property]]?.Channel;
        if (channel == null)
        {
            return 0;
        }

        int kind = this.kinds[property];
        ReadOnlySpan<int> samples = channel.Row(this.row);
        int value = samples[x];
        if (kind < 2)
        {
            return unchecked(kind == 0 && value < 0 ? -value : value);
        }

        int left = x > 0 ? samples[x - 1] : 0;
        int gradient = left;
        if (this.row > 0)
        {
            ReadOnlySpan<int> top = channel.Row(this.row - 1);
            gradient = JxlModularPredict.ClampedGradient(left, top[x], x > 0 ? top[x - 1] : 0);
        }

        return Difference(value, gradient, kind == 2);
    }

    /// <summary>Returns whether the row, not row 0, has the values of the row above it.</summary>
    /// <returns><see langword="true"/> if all are equal.</returns>
    public bool EqualsRowAbove()
    {
        if (this.row >= this.equalRowsEnd)
        {
            this.FindEqualRows();
        }

        return (this.equalRows >> (this.row % JxlEarlierChannel.RowsPerWord) & 1) != 0;
    }

    // From this row to the last one of its word. The rows above it are not asked for again.
    private void FindEqualRows()
    {
        int word = this.row / JxlEarlierChannel.RowsPerWord;
        int end = (word + 1) * JxlEarlierChannel.RowsPerWord;
        this.equalRowsEnd = end;
        ulong equal = ulong.MaxValue << (this.row % JxlEarlierChannel.RowsPerWord);
        if (end > this.height)
        {
            equal &= ulong.MaxValue >> (end - this.height);
        }

        for (int i = 0; i < this.sources.Length && equal != 0; i++)
        {
            if (this.testedKinds[i] != 0 && this.sources[i] != null)
            {
                equal = this.sources[i].EqualRows(this.testedKinds[i], word, equal, ref this.comparedRows);
            }
        }

        this.equalRows = equal;
    }

    /// <summary>Finds the values of one kind of property for some rows of a channel, one row after the other.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="firstRow">The first row.</param>
    /// <param name="rowCount">The number of rows.</param>
    /// <param name="kind">Which of the four of the channel it is.</param>
    /// <param name="values">The values to fill.</param>
    internal static void Fill(JxlModularChannel channel, int firstRow, int rowCount, int kind, Span<int> values)
    {
        // The rows of a narrow channel are filled as if they were one, and then the first column again.
        int w = channel.W;
        int endRow = firstRow + rowCount;
        int first = Math.Max(firstRow, 1);
        int count = endRow - first;
        if (count > 1 && channel.TryGetRows(first - 1, count + 1, out Span<int> rows))
        {
            if (firstRow == 0)
            {
                Fill(channel.Row(0), default, kind, values);
                values = values.Slice(w);
            }

            ReadOnlySpan<int> top = rows.Slice(0, count * w);
            ReadOnlySpan<int> samples = rows.Slice(w);
            Fill(samples, top, kind, values);
            for (int i = w; kind >= 2 && i < samples.Length; i += w)
            {
                values[i] = Difference(samples[i], JxlModularPredict.ClampedGradient(0, top[i], 0), kind == 2);
            }

            return;
        }

        for (int y = firstRow; y < endRow; y++)
        {
            Fill(channel.Row(y), y == 0 ? default : channel.Row(y - 1), kind, values.Slice((y - firstRow) * w, w));
        }
    }

    /// <summary>Finds the values of one kind of property for a row, as <see cref="JxlModularPredict.PrecomputeReferences"/>.</summary>
    /// <param name="row">The samples of the row.</param>
    /// <param name="top">The samples of the row above, or empty for row 0.</param>
    /// <param name="kind">Which of the four of the channel it is.</param>
    /// <param name="values">The values to fill.</param>
    internal static void Fill(ReadOnlySpan<int> row, ReadOnlySpan<int> top, int kind, Span<int> values)
    {
        bool isAbsolute = (kind & 1) == 0;
        if (kind == 1)
        {
            row.CopyTo(values);
            return;
        }

        int x = 0;
        if (kind == 0)
        {
            ReadOnlySpan<Vector<int>> rows = MemoryMarshal.Cast<int, Vector<int>>(row);
            Span<Vector<int>> results = MemoryMarshal.Cast<int, Vector<int>>(values);
            for (int i = 0; i < rows.Length; i++)
            {
                Vector<int> v = rows[i];
                results[i] = Vector.ConditionalSelect(Vector.LessThan(v, Vector<int>.Zero), Vector<int>.Zero - v, v);
            }

            for (x = rows.Length * Vector<int>.Count; x < row.Length; x++)
            {
                values[x] = unchecked(row[x] < 0 ? -row[x] : row[x]);
            }

            return;
        }

        if (top.IsEmpty)
        {
            // The gradient is the sample to the left.
            int left = 0;
            for (; x < row.Length; x++)
            {
                values[x] = Difference(row[x], left, isAbsolute);
                left = row[x];
            }

            return;
        }

        values[0] = Difference(row[0], JxlModularPredict.ClampedGradient(0, top[0], 0), isAbsolute);
        ReadOnlySpan<Vector<int>> samples = MemoryMarshal.Cast<int, Vector<int>>(row.Slice(1));
        ReadOnlySpan<Vector<int>> lefts = MemoryMarshal.Cast<int, Vector<int>>(row);
        ReadOnlySpan<Vector<int>> tops = MemoryMarshal.Cast<int, Vector<int>>(top.Slice(1));
        ReadOnlySpan<Vector<int>> topLefts = MemoryMarshal.Cast<int, Vector<int>>(top);
        Span<Vector<int>> differences = MemoryMarshal.Cast<int, Vector<int>>(values.Slice(1));
        for (int i = 0; i < samples.Length; i++)
        {
            Vector<int> v = samples[i];
            Vector<int> w = lefts[i];
            Vector<int> n = tops[i];
            Vector<int> nw = topLefts[i];
            Vector<int> min = Vector.Min(n, w);
            Vector<int> max = Vector.Max(n, w);
            Vector<int> gradient = Vector.ConditionalSelect(Vector.LessThan(nw, min), max, n + w - nw);
            gradient = Vector.ConditionalSelect(Vector.GreaterThan(nw, max), min, gradient);
            Vector<int> difference = v - gradient;
            if (isAbsolute)
            {
                difference = Vector.ConditionalSelect(Vector.LessThan(v, gradient), gradient - v, difference);
            }

            differences[i] = difference;
        }

        for (x = 1 + (samples.Length * Vector<int>.Count); x < row.Length; x++)
        {
            values[x] = Difference(row[x], JxlModularPredict.ClampedGradient(row[x - 1], top[x], top[x - 1]), isAbsolute);
        }
    }

    // The sign is that of the difference before it wraps.
    private static int Difference(int value, int gradient, bool isAbsolute)
        => unchecked(isAbsolute && value < gradient ? gradient - value : value - gradient);
}
