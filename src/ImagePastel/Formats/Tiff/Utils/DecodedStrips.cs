// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Tiff.Utils;

/// <summary>
/// The strips of an image that are decoded, to find those that point at the same data. Writers may store one blank
/// strip for many entries, and its rows are the same each time.
/// </summary>
/// <remarks>
/// The rows depend only on the data of the strip, as samples that it does not hold are 0. To keep few strips in the
/// dictionary, only two cases are shared: a strip that repeats the one just before it, and a strip with much more data
/// than its rows hold, which is slow to read again.
/// </remarks>
internal sealed class DecodedStrips : IEqualityComparer<int>
{
    /// <summary>
    /// The number of bytes that a strip can have above twice the size of its rows, and still be read again.
    /// </summary>
    private const int ExtraBytes = 256;

    private readonly ReadOnlyMemory<ulong> offsets;

    private readonly ReadOnlyMemory<ulong> byteCounts;

    private readonly int stripsPerPlane;

    private readonly int planes;

    private readonly long stripBytes;

    /// <summary>
    /// The first of each kind of strip that is much longer than its rows. Few files have any.
    /// </summary>
    private Dictionary<int, int> longStrips;

    /// <summary>
    /// Initializes a new instance of the <see cref="DecodedStrips"/> class.
    /// </summary>
    /// <param name="offsets">The strip offsets, one plane after the other.</param>
    /// <param name="byteCounts">The strip byte counts, one plane after the other.</param>
    /// <param name="stripsPerPlane">The number of strips in a plane.</param>
    /// <param name="planes">The number of planes.</param>
    /// <param name="stripBytes">The number of bytes that a strip decodes to, in all planes.</param>
    public DecodedStrips(ReadOnlyMemory<ulong> offsets, ReadOnlyMemory<ulong> byteCounts, int stripsPerPlane, int planes, long stripBytes)
    {
        this.offsets = offsets;
        this.byteCounts = byteCounts;
        this.stripsPerPlane = stripsPerPlane;
        this.planes = planes;
        this.stripBytes = stripBytes;
    }

    /// <summary>
    /// Finds a decoded strip with the same data in every plane. The given strip counts as decoded from now on.
    /// </summary>
    /// <param name="strip">The index of the strip in its plane.</param>
    /// <param name="decoded">The index of the decoded strip.</param>
    /// <returns>Whether there is such a strip, whose rows can be copied.</returns>
    public bool TryFindOrAdd(int strip, out int decoded)
    {
        decoded = strip - 1;
        if (strip > 0 && this.Equals(strip, decoded))
        {
            return true;
        }

        if (!this.IsLongerThanItsRows(strip))
        {
            return false;
        }

        this.longStrips ??= new Dictionary<int, int>(this);
        return !this.longStrips.TryAdd(strip, strip) && this.longStrips.TryGetValue(strip, out decoded);
    }

    private bool IsLongerThanItsRows(int strip)
    {
        ulong length = 0;
        for (int plane = 0; plane < this.planes; plane++)
        {
            // A strip longer than int.MaxValue is rejected when it is decoded, so the sum need not be exact for it.
            length += Math.Min(this.byteCounts.Span[(plane * this.stripsPerPlane) + strip], int.MaxValue);
        }

        return length > (2 * (ulong)this.stripBytes) + ExtraBytes;
    }

    /// <inheritdoc/>
    public bool Equals(int x, int y)
    {
        ReadOnlySpan<ulong> offsets = this.offsets.Span;
        ReadOnlySpan<ulong> byteCounts = this.byteCounts.Span;
        for (int plane = 0; plane < this.planes; plane++)
        {
            int first = plane * this.stripsPerPlane;
            if (offsets[first + x] != offsets[first + y] || byteCounts[first + x] != byteCounts[first + y])
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public int GetHashCode(int strip)
    {
        ReadOnlySpan<ulong> offsets = this.offsets.Span;
        ReadOnlySpan<ulong> byteCounts = this.byteCounts.Span;
        HashCode hash = default;
        for (int i = strip; i < this.planes * this.stripsPerPlane; i += this.stripsPerPlane)
        {
            hash.Add(offsets[i]);
            hash.Add(byteCounts[i]);
        }

        return hash.ToHashCode();
    }
}
