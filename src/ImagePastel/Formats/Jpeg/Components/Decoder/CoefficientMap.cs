// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Runtime.CompilerServices;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;

/// <summary>
/// Tells which coefficients of the blocks of a component can be other than zero, so a scan can step over the blocks
/// that it cannot change without reading them.
/// </summary>
/// <remarks>
/// Bit k of a mask stands for the coefficient at place k of the zigzag order. A clear bit means that the coefficient is
/// zero, but a coefficient with a set bit can be zero too. The memory holds one mask per block, then one per group of 64
/// blocks, and then one per section of 64 groups. The mask of a group has at least the bits that are set in its blocks,
/// and the mask of a section those of its groups.
/// </remarks>
internal readonly ref struct CoefficientMap
{
    /// <summary>
    /// The bit of the DC coefficient.
    /// </summary>
    public const ulong DC = 1;

    /// <summary>
    /// The bits of the AC coefficients.
    /// </summary>
    public const ulong AC = ~DC;

    private const int GroupShift = 6;
    private const int SectionShift = 2 * GroupShift;

    private readonly Span<ulong> blocks;
    private readonly Span<ulong> groups;
    private readonly Span<ulong> sections;

    /// <summary>
    /// Initializes a new instance of the <see cref="CoefficientMap"/> struct.
    /// </summary>
    /// <param name="memory">Memory of the length that <see cref="GetMemoryLength"/> gives, zeroed before its first use.</param>
    /// <param name="blockCount">The number of blocks.</param>
    public CoefficientMap(Span<ulong> memory, int blockCount)
    {
        this.blocks = memory.Slice(0, blockCount);
        this.groups = memory.Slice(blockCount, CountOf(blockCount, GroupShift));
        this.sections = memory.Slice(blockCount + this.groups.Length, CountOf(blockCount, SectionShift));
    }

    /// <summary>
    /// Gets or sets the mask of one block.
    /// </summary>
    /// <param name="block">The index of the block.</param>
    public ulong this[int block]
    {
        [MethodImpl(InliningOptions.ShortMethod)]
        get => this.blocks[block];

        [MethodImpl(InliningOptions.ShortMethod)]
        set
        {
            this.blocks[block] = value;
            this.groups[block >> GroupShift] |= value;
            this.sections[block >> SectionShift] |= value;
        }
    }

    /// <summary>
    /// Gets the number of elements that the masks of a component take.
    /// </summary>
    /// <param name="blockCount">The number of blocks.</param>
    /// <returns>The number of elements.</returns>
    public static int GetMemoryLength(int blockCount)
        => blockCount + CountOf(blockCount, GroupShift) + CountOf(blockCount, SectionShift);

    /// <summary>
    /// Sets bits of every block in a range.
    /// </summary>
    /// <param name="start">The first block of the range.</param>
    /// <param name="end">The block after the range.</param>
    /// <param name="bits">The bits.</param>
    public void Mark(int start, int end, ulong bits)
    {
        if (start >= end)
        {
            return;
        }

        SetBits(this.blocks, start, end - 1, bits);
        SetBits(this.groups, start >> GroupShift, (end - 1) >> GroupShift, bits);
        SetBits(this.sections, start >> SectionShift, (end - 1) >> SectionShift, bits);
    }

    /// <summary>
    /// Finds the first block of a range that has a set bit in a band.
    /// </summary>
    /// <param name="start">The first block of the range.</param>
    /// <param name="end">The block after the range.</param>
    /// <param name="band">The mask of the band.</param>
    /// <param name="masksRead">Grows by the number of masks that the search reads.</param>
    /// <returns>The block, or <paramref name="end"/> when there is none.</returns>
    public int FindNext(int start, int end, ulong band, ref long masksRead)
    {
        while (start < end)
        {
            masksRead++;
            int section = start >> SectionShift;
            if ((this.sections[section] & band) == 0)
            {
                start = (section + 1) << SectionShift;
                continue;
            }

            masksRead++;
            int group = start >> GroupShift;
            if ((this.groups[group] & band) == 0)
            {
                start = (group + 1) << GroupShift;
                continue;
            }

            int groupStart = group << GroupShift;
            int groupEnd = Math.Min(groupStart + (1 << GroupShift), this.blocks.Length);
            bool wholeGroup = start == groupStart && end >= groupEnd;
            ulong union = 0;
            for (int limit = Math.Min(groupEnd, end); start < limit; start++)
            {
                masksRead++;
                ulong mask = this.blocks[start];
                if ((mask & band) != 0)
                {
                    return start;
                }

                union |= mask;
            }

            if (wholeGroup)
            {
                // Bits of the blocks were cleared since the group got them.
                this.groups[group] = union;
                this.sections[section] = this.GetUnionOfGroups(section);
                masksRead += 1 << GroupShift;
            }
        }

        return end;
    }

    private static int CountOf(int blockCount, int shift) => (blockCount + (1 << shift) - 1) >> shift;

    private static void SetBits(Span<ulong> masks, int first, int last, ulong bits)
    {
        foreach (ref ulong mask in masks.Slice(first, last - first + 1))
        {
            mask |= bits;
        }
    }

    private ulong GetUnionOfGroups(int section)
    {
        int first = section << GroupShift;
        ulong union = 0;
        foreach (ulong mask in this.groups.Slice(first, Math.Min(1 << GroupShift, this.groups.Length - first)))
        {
            union |= mask;
        }

        return union;
    }
}
