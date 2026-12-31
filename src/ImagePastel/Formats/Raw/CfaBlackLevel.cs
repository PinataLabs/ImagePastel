// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Numerics;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// The black level of a raw mosaic at each place of its 2x2 CFA block, in raw counts.
/// </summary>
internal readonly struct CfaBlackLevel
{
    public CfaBlackLevel(float topLeft, float topRight, float bottomLeft, float bottomRight)
    {
        this.TopLeft = topLeft;
        this.TopRight = topRight;
        this.BottomLeft = bottomLeft;
        this.BottomRight = bottomRight;
    }

    public float TopLeft { get; }

    public float TopRight { get; }

    public float BottomLeft { get; }

    public float BottomRight { get; }

    /// <summary>
    /// Gets the black level of a photosite.
    /// </summary>
    /// <param name="row">The row of the photosite, counted from the active area's top.</param>
    /// <param name="column">The column of the photosite, counted from the active area's left.</param>
    /// <returns>The black level.</returns>
    public float At(int row, int column)
        => CfaPosition.IndexOf(row, column) switch
        {
            0 => this.TopLeft,
            1 => this.TopRight,
            2 => this.BottomLeft,
            _ => this.BottomRight,
        };

    /// <summary>
    /// Gets the levels in the order in which the metadata of the raw formats gives them: X is the top left, Y the
    /// top right, Z the bottom left and W the bottom right.
    /// </summary>
    /// <returns>The levels.</returns>
    public Vector4 ToVector4() => new(this.TopLeft, this.TopRight, this.BottomLeft, this.BottomRight);
}
