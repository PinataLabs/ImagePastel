// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Runtime.CompilerServices;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// The edge rule every demosaicer shares: a read beyond the active area lands on its mirror image.
/// </summary>
internal static class RawEdge
{
    /// <summary>
    /// Reflects an index about the first and last pixel of a row or column. A reflection keeps the index's
    /// parity, so the mirrored photosite has the colour the unmirrored one would have had.
    /// </summary>
    /// <param name="index">The index, which may lie any distance outside the row or column.</param>
    /// <param name="length">The number of pixels in the row or column.</param>
    /// <returns>An index inside the row or column. For a length below 2 it is 0.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Mirror(int index, int length)
    {
        if ((uint)index < (uint)length)
        {
            return index;
        }

        if (length < 2)
        {
            return 0;
        }

        int period = 2 * (length - 1);
        index %= period;
        if (index < 0)
        {
            index += period;
        }

        return index < length ? index : period - index;
    }

    /// <summary>
    /// Checks the precondition of <see cref="IRawDemosaicer.Demosaic"/>: a Bayer block fits in the planes.
    /// </summary>
    /// <param name="planes">The planes.</param>
    /// <exception cref="ArgumentException">The planes are smaller than 2x2.</exception>
    public static void RequireBayerBlock(RawRgbPlanes planes)
    {
        if (planes.Width < 2 || planes.Height < 2)
        {
            throw new ArgumentException($"Demosaicing needs planes of at least 2x2, not {planes.Width}x{planes.Height}.", nameof(planes));
        }
    }
}
