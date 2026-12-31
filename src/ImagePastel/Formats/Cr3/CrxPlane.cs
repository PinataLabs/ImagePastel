// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// One coded plane of a tile: every second photosite of every second row of the tile. A plane is coded on its own.
/// </summary>
internal readonly struct CrxPlane
{
    public CrxPlane(Point origin, Size size, long offset, int length)
    {
        this.Origin = origin;
        this.Size = size;
        this.Offset = offset;
        this.Length = length;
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
    /// Gets the offset of the coded plane from the end of the image's headers.
    /// </summary>
    public long Offset { get; }

    /// <summary>
    /// Gets the length of the coded plane in bytes, without the padding after it.
    /// </summary>
    public int Length { get; }
}
