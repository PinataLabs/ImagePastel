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
/// border holds values, such as the top of the range, that no light produced. A place has a saturation
/// when the highest value with at least <see cref="MinimumCount"/> photosites has a spike: that value and
/// the one below hold at least <see cref="SpikeRatio"/> times the most that any of the next
/// <see cref="NeighbourWidth"/> values holds. The committed and fetched CR2 samples that clip hold 13 to
/// 17,000 photosites at their one clipped value and nothing at the values around it, while the highest
/// values of a scene that does not clip are isolated photosites or a thin falling tail, so neither
/// threshold is close to a sample. The value must also lie in the top quarter of the range from the black
/// level to <c>2^bits - 1</c>, so that a dark frame cannot supply one.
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
    /// The fewest photosites that a saturation value holds.
    /// </summary>
    public const int MinimumCount = 8;

    /// <summary>
    /// How many times the count at a saturation must exceed the largest count among the values below it.
    /// </summary>
    public const int SpikeRatio = 4;

    /// <summary>
    /// The count of values below a spike that it must stand clear of.
    /// </summary>
    public const int NeighbourWidth = 4;

    // The saturation is in the top quarter of the range above black: from black + 3/4 of the range.
    private const int HeadroomNumerator = 3;

    private const int HeadroomDenominator = 4;

    // The spike's band is the value and the one below it, then the neighbours.
    private const int Reach = 1 + NeighbourWidth;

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
        Span<int> floor = stackalloc int[CfaPosition.Count];
        Span<int> lowestSaturation = stackalloc int[CfaPosition.Count];
        float highestBlack = 0;
        for (int position = 0; position < CfaPosition.Count; position++)
        {
            float black = blackLevel.At(position >> 1, position & 1);
            highestBlack = Math.Max(highestBlack, black);

            // The lowest value a saturation can take, less the neighbours that it must stand clear of.
            int lowest = (int)Math.Ceiling(black + ((maxLevel - black) * HeadroomNumerator / HeadroomDenominator));
            lowestSaturation[position] = lowest;
            floor[position] = Math.Max(0, lowest - Reach);
        }

        if (!(highestBlack < maxLevel) || maxLevel <= 0)
        {
            return maxLevel;
        }

        int length = maxLevel + 1;
        long total = 0;
        Span<int> start = stackalloc int[CfaPosition.Count];
        for (int position = 0; position < CfaPosition.Count; position++)
        {
            start[position] = (int)Math.Min(total, int.MaxValue);
            total += Math.Max(0, length - floor[position]);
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

        int white = maxLevel;
        bool found = false;
        for (int position = 0; position < CfaPosition.Count; position++)
        {
            ReadOnlySpan<int> histogram = counts.Slice(start[position], length - floor[position]);
            if (TryFindSaturation(histogram, floor[position], lowestSaturation[position], out int saturation))
            {
                white = Math.Min(white, saturation);
                found = true;
            }
        }

        // Every place's black level is far below a saturation in the top quarter. This holds the invariant
        // that the developer relies on, whatever the black levels are.
        return found && white > highestBlack ? white : maxLevel;
    }

    private static bool TryFindSaturation(ReadOnlySpan<int> histogram, int offset, int lowest, out int saturation)
    {
        saturation = 0;
        for (int value = histogram.Length - 1; value >= lowest - offset; value--)
        {
            if (histogram[value] < MinimumCount)
            {
                continue;
            }

            // The highest value that holds enough photosites is the candidate, and decides alone.
            long mass = histogram[value] + (value > 0 ? histogram[value - 1] : 0);
            int neighbours = 0;
            for (int step = 2; step <= Reach && value - step >= 0; step++)
            {
                neighbours = Math.Max(neighbours, histogram[value - step]);
            }

            if (mass >= (long)SpikeRatio * neighbours)
            {
                saturation = value + offset;
                return true;
            }

            return false;
        }

        return false;
    }
}
