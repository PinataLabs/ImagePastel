// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Threading;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// Finds the value at which the photosites of a raw mosaic saturate, from the samples themselves.
/// </summary>
/// <remarks>
/// <para>
/// A container rarely states the saturation of its sensor, and the bit depth only bounds it: real sensors
/// clip below <c>2^bits - 1</c>. A clipped highlight that is scaled to the bit depth stays below the white
/// level, so white balance tints it. The samples tell more. A clipped photosite reports one value, so a
/// highlight in the image leaves a spike in the histogram of its CFA place, far above the tail of the
/// scene.
/// </para>
/// <para>
/// Each of the four places of the CFA block is read on its own, inside the active area only: the masked
/// border holds values, such as the top of the range, that no light produced. A spike is a run of at most
/// <see cref="SpikeWidth"/> adjacent values whose top value holds at least <see cref="MinimumCount"/>
/// photosites. The run must hold at least <see cref="SpikeRatio"/> times as many photosites as the fullest
/// of the <see cref="NeighbourWidth"/> values below it, and as all the photosites above it: a clipped
/// highlight is the top of what its place holds, while a noisy area, a sky or a quantisation comb that
/// does not clip keeps a tail above any value that piles up. A place's saturation is the lowest value of
/// its strongest spike, so that a few stray photosites above the clip do not hide it. Light that clips
/// covers neighbouring photosites, so the spike's photosites must also touch each other: hot photosites
/// that share one value stand alone. The value must lie in the top quarter of the range from the black
/// level to <c>2^bits - 1</c>, so that a dark frame cannot supply one.
/// </para>
/// <para>
/// The committed and fetched CR2 samples that clip hold 13 to 17,400 photosites at one value, none above
/// it, and at most 15 at any of the 40 values below it. No sample that does not clip reaches the top
/// quarter, so the corpus cannot show a false level: <c>RawWhiteLevelSyntheticTests</c> draws the scenes
/// that can, from seeded noise.
/// </para>
/// <para>
/// The white level is the lowest saturation found, so that every colour clips together and a clipped
/// highlight is neutral after white balance. It is above every black level. When no place shows a spike it
/// is <c>2^bits - 1</c>.
/// </para>
/// </remarks>
internal static class RawWhiteLevel
{
    /// <summary>
    /// The fewest photosites that the top value of a spike holds.
    /// </summary>
    public const int MinimumCount = 8;

    /// <summary>
    /// How many times a spike's photosites must exceed the largest count among the values below it, and the
    /// photosites above it.
    /// </summary>
    public const int SpikeRatio = 4;

    /// <summary>
    /// The count of values below a spike that it must stand clear of.
    /// </summary>
    public const int NeighbourWidth = 4;

    /// <summary>
    /// The most adjacent values that one spike spans.
    /// </summary>
    public const int SpikeWidth = 4;

    // The saturation is in the top quarter of the range above black: from black + 3/4 of the range.
    private const int HeadroomNumerator = 3;

    private const int HeadroomDenominator = 4;

    /// <summary>
    /// Detects the white level of a raw mosaic.
    /// </summary>
    /// <param name="samples">The whole sensor.</param>
    /// <param name="activeArea">The active area, inside <paramref name="samples"/>, from which the samples are read.</param>
    /// <param name="blackLevel">The black level at each place of the CFA block.</param>
    /// <param name="maxLevel">The highest value the samples can take: <c>2^bits - 1</c>.</param>
    /// <param name="allocator">The memory allocator.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The detected saturation, or <paramref name="maxLevel"/> when the samples show none.</returns>
    public static int Detect(
        Buffer2D<ushort> samples,
        Rectangle activeArea,
        CfaBlackLevel blackLevel,
        int maxLevel,
        MemoryAllocator allocator,
        CancellationToken cancellationToken)
    {
        if (maxLevel <= 0)
        {
            return maxLevel;
        }

        Span<int> floor = stackalloc int[CfaPosition.Count];
        Span<int> lowestSaturation = stackalloc int[CfaPosition.Count];
        float highestBlack = 0;
        for (int position = 0; position < CfaPosition.Count; position++)
        {
            float black = blackLevel.At(position >> 1, position & 1);
            highestBlack = Math.Max(highestBlack, black);

            // The lowest value a saturation can take, less the values that it must stand clear of. A black
            // level far below zero puts the top quarter's start below zero too.
            double quarter = black + ((maxLevel - (double)black) * HeadroomNumerator / HeadroomDenominator);
            int lowest = quarter > 0 ? (int)Math.Min(Math.Ceiling(quarter), maxLevel + 1) : 0;
            lowestSaturation[position] = lowest;
            floor[position] = Math.Max(0, lowest - NeighbourWidth);
        }

        if (!(highestBlack < maxLevel))
        {
            return maxLevel;
        }

        int length = maxLevel + 1;
        long total = 0;
        Span<int> start = stackalloc int[CfaPosition.Count];
        for (int position = 0; position < CfaPosition.Count; position++)
        {
            start[position] = (int)Math.Min(total, int.MaxValue);
            total += length - floor[position];
        }

        if (total > int.MaxValue)
        {
            return maxLevel;
        }

        using IMemoryOwner<int> memory = allocator.Allocate<int>((int)total, AllocationOptions.Clean);
        Span<int> counts = memory.Memory.Span;

        for (int y = 0; y < activeArea.Height; y++)
        {
            if ((y & 15) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            ReadOnlySpan<ushort> row = samples.DangerousGetRowSpan(activeArea.Y + y).Slice(activeArea.X, activeArea.Width);
            for (int phase = 0; phase < 2; phase++)
            {
                int position = CfaPosition.IndexOf(y, phase);
                int lowest = floor[position];
                Span<int> histogram = counts.Slice(start[position], length - lowest);
                for (int x = phase; x < row.Length; x += 2)
                {
                    int value = row[x] - lowest;
                    if ((uint)value < (uint)histogram.Length)
                    {
                        histogram[value]++;
                    }
                }
            }
        }

        // The lowest value of each place's spike, or int.MaxValue when the place has none.
        Span<int> spike = stackalloc int[CfaPosition.Count];
        Span<long> mass = stackalloc long[CfaPosition.Count];
        bool any = false;
        for (int position = 0; position < CfaPosition.Count; position++)
        {
            ReadOnlySpan<int> histogram = counts.Slice(start[position], length - floor[position]);
            if (TryFindSpike(histogram, lowestSaturation[position] - floor[position], out int low, out mass[position]))
            {
                spike[position] = low + floor[position];
                any = true;
            }
            else
            {
                spike[position] = int.MaxValue;
            }
        }

        if (!any)
        {
            return maxLevel;
        }

        Span<long> pairs = stackalloc long[CfaPosition.Count];
        CountClippedPairs(samples, activeArea, spike, pairs, cancellationToken);

        int white = maxLevel;
        for (int position = 0; position < CfaPosition.Count; position++)
        {
            // Light that clips covers neighbouring photosites, so a spike whose photosites stand alone, as hot
            // photosites do, is not a saturation. A patch of n photosites holds about 2n neighbouring pairs.
            if (spike[position] != int.MaxValue && pairs[position] * 2 >= mass[position])
            {
                white = Math.Min(white, spike[position]);
            }
        }

        // Every place's black level is far below a saturation in the top quarter. This holds the invariant
        // that the developer relies on, whatever the black levels are.
        return white > highestBlack ? white : maxLevel;
    }

    /// <summary>
    /// Finds the strongest spike of a place's histogram at or above <paramref name="lowest"/>. A spike is a run
    /// of at most <see cref="SpikeWidth"/> values whose top value holds at least <see cref="MinimumCount"/>
    /// photosites, and whose photosites number at least <see cref="SpikeRatio"/> times both the largest count
    /// among the <see cref="NeighbourWidth"/> values below the run and the photosites above it.
    /// </summary>
    private static bool TryFindSpike(ReadOnlySpan<int> histogram, int lowest, out int low, out long mass)
    {
        low = 0;
        mass = 0;
        long above = 0;
        for (int top = histogram.Length - 1; top >= lowest; above += histogram[top], top--)
        {
            if (histogram[top] < MinimumCount)
            {
                continue;
            }

            // The narrowest run that stands clear of the values below it.
            long run = 0;
            for (int width = 1; width <= SpikeWidth && top - width + 1 >= lowest; width++)
            {
                int bottom = top - width + 1;
                run += histogram[bottom];
                int neighbours = 0;
                for (int value = Math.Max(0, bottom - NeighbourWidth); value < bottom; value++)
                {
                    neighbours = Math.Max(neighbours, histogram[value]);
                }

                if (run >= (long)SpikeRatio * neighbours)
                {
                    if (run >= (long)SpikeRatio * above && run > mass)
                    {
                        low = bottom;
                        mass = run;
                    }

                    break;
                }
            }
        }

        return mass > 0;
    }

    /// <summary>
    /// Counts, at each place, the pairs of photosites of that place, next to each other in a row or a column of
    /// the place, that both read at least the place's spike.
    /// </summary>
    private static void CountClippedPairs(Buffer2D<ushort> samples, Rectangle activeArea, ReadOnlySpan<int> spike, Span<long> pairs, CancellationToken cancellationToken)
    {
        for (int y = 0; y < activeArea.Height; y++)
        {
            if ((y & 15) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            ReadOnlySpan<ushort> row = samples.DangerousGetRowSpan(activeArea.Y + y).Slice(activeArea.X, activeArea.Width);
            ReadOnlySpan<ushort> next = y + 2 < activeArea.Height
                ? samples.DangerousGetRowSpan(activeArea.Y + y + 2).Slice(activeArea.X, activeArea.Width)
                : default;
            for (int phase = 0; phase < 2; phase++)
            {
                int position = CfaPosition.IndexOf(y, phase);
                int clip = spike[position];
                if (clip == int.MaxValue)
                {
                    continue;
                }

                long count = 0;
                for (int x = phase; x < row.Length; x += 2)
                {
                    if (row[x] >= clip)
                    {
                        if (x + 2 < row.Length && row[x + 2] >= clip)
                        {
                            count++;
                        }

                        if (!next.IsEmpty && next[x] >= clip)
                        {
                            count++;
                        }
                    }
                }

                pairs[position] += count;
            }
        }
    }
}
