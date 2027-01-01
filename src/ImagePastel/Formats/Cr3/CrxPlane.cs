// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// One coded plane of a tile: every second photosite of every second row of the tile. A plane is coded on its own.
/// </summary>
internal readonly struct CrxPlane
{
    public CrxPlane(Point origin, Size size, CrxSubband[] subbands, bool hasLeftTile = false, bool hasRightTile = false)
    {
        this.Origin = origin;
        this.Size = size;
        this.Subbands = subbands;
        this.HasLeftTile = hasLeftTile;
        this.HasRightTile = hasRightTile;
    }

    /// <summary>
    /// Gets the place on the sensor of the plane's first sample.
    /// </summary>
    public Point Origin { get; }

    /// <summary>
    /// Gets the number of samples in a row, and the number of rows.
    /// </summary>
    public Size Size { get; }

    /// <summary>
    /// Gets the bands in file order. A lossless plane has one, which holds its samples.
    /// </summary>
    public CrxSubband[] Subbands { get; }

    /// <summary>
    /// Gets a value indicating whether another tile lies to the left of the plane's tile.
    /// </summary>
    public bool HasLeftTile { get; }

    /// <summary>
    /// Gets a value indicating whether another tile lies to the right of the plane's tile.
    /// </summary>
    public bool HasRightTile { get; }
}
