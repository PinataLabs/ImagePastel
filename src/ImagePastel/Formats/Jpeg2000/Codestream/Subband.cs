// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>A sub-band of one resolution level of a tile-component (T.800 B.5).</summary>
internal sealed class Subband
{
    public Subband(SubbandOrientation orientation, GridRectangle bounds, int bitPlanes, float stepSize, int bufferX, int bufferY)
    {
        this.Orientation = orientation;
        this.Bounds = bounds;
        this.BitPlanes = bitPlanes;
        this.StepSize = stepSize;
        this.BufferX = bufferX;
        this.BufferY = bufferY;
    }

    public SubbandOrientation Orientation { get; }

    /// <summary>Gets the sub-band's area in its own coordinates (T.800 equation B-15).</summary>
    public GridRectangle Bounds { get; }

    /// <summary>
    /// Gets the number of magnitude bit-planes a code-block of the sub-band may code: <c>Mb</c> of T.800
    /// equation E-2, plus the Maxshift value when the component has a region of interest.
    /// </summary>
    public int BitPlanes { get; }

    /// <summary>Gets the quantization step size (T.800 equation E-3). It is 1 for a reversible tile-component.</summary>
    public float StepSize { get; }

    /// <summary>Gets the column of the sub-band's first sample in the tile-component's coefficient buffer.</summary>
    public int BufferX { get; }

    /// <summary>Gets the row of the sub-band's first sample in the tile-component's coefficient buffer.</summary>
    public int BufferY { get; }
}
