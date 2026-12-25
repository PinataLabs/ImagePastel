// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// A resolution level of a tile-component (T.800 B.5). Level 0 holds the LL band alone. Each level above it
/// holds the HL, LH and HH bands that, with the level below, rebuild the tile-component at twice the size.
/// </summary>
internal sealed class Resolution
{
    public Resolution(GridRectangle bounds, Subband[] bands, PrecinctPartition precincts)
    {
        this.Bounds = bounds;
        this.Bands = bands;
        this.Precincts = precincts;
    }

    /// <summary>Gets the tile-component's area at this resolution (T.800 equation B-14).</summary>
    public GridRectangle Bounds { get; }

    public Subband[] Bands { get; }

    /// <summary>Gets the precincts in raster order. A resolution with no samples has none.</summary>
    public PrecinctPartition Precincts { get; }
}
