// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// The four places of a 2x2 CFA block, counted from the active area's top-left photosite.
/// </summary>
internal static class CfaPosition
{
    public const int Count = 4;

    /// <summary>
    /// Gets the place in the block of a photosite: 0 and 1 on the block's first row, 2 and 3 on its second.
    /// </summary>
    /// <param name="row">The row of the photosite, counted from the active area's top.</param>
    /// <param name="column">The column of the photosite, counted from the active area's left.</param>
    /// <returns>The place, from 0 to 3.</returns>
    public static int IndexOf(int row, int column) => ((row & 1) << 1) | (column & 1);
}
