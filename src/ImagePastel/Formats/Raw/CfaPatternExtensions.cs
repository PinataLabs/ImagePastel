// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

internal static class CfaPatternExtensions
{
    private const CfaColor R = CfaColor.Red;
    private const CfaColor G = CfaColor.Green;
    private const CfaColor B = CfaColor.Blue;

    private static readonly CfaColor[][] Blocks =
    {
        new[] { R, G, G, B },
        new[] { B, G, G, R },
        new[] { G, R, B, G },
        new[] { G, B, R, G },
    };

    /// <summary>
    /// Gets the colour filter over a photosite.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="row">The row of the photosite, counted from the active area's top.</param>
    /// <param name="column">The column of the photosite, counted from the active area's left.</param>
    /// <returns>The colour.</returns>
    public static CfaColor ColorAt(this CfaPattern pattern, int row, int column)
        => Blocks[(int)pattern][CfaPosition.IndexOf(row, column)];

    /// <summary>
    /// Gets the pattern as it reads from a photosite other than the one it is named from.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="rows">The rows from the photosite the pattern is named from to the new one.</param>
    /// <param name="columns">The columns from the photosite the pattern is named from to the new one.</param>
    /// <returns>The pattern named from the new photosite.</returns>
    public static CfaPattern Shift(this CfaPattern pattern, int rows, int columns)
    {
        CfaColor first = pattern.ColorAt(rows, columns);
        if (first == G)
        {
            return pattern.ColorAt(rows, columns + 1) == R ? CfaPattern.Grbg : CfaPattern.Gbrg;
        }

        return first == R ? CfaPattern.Rggb : CfaPattern.Bggr;
    }
}
