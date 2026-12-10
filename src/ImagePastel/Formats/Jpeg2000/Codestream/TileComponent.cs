// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>One component's part of a tile (T.800 B.3), with its resolution levels.</summary>
internal sealed class TileComponent
{
    public TileComponent(ComponentSize size, ComponentCodingStyle coding, int regionOfInterestShift, Resolution[] resolutions, int decodedResolutions)
    {
        this.Size = size;
        this.Coding = coding;
        this.RegionOfInterestShift = regionOfInterestShift;
        this.Resolutions = resolutions;
        this.DecodedResolutions = decodedResolutions;
    }

    public ComponentSize Size { get; }

    public ComponentCodingStyle Coding { get; }

    public int RegionOfInterestShift { get; }

    /// <summary>Gets every resolution level, lowest first. Packets exist for all of them.</summary>
    public Resolution[] Resolutions { get; }

    /// <summary>Gets the number of resolution levels that are decoded: all of them, less the discarded levels.</summary>
    public int DecodedResolutions { get; }

    /// <summary>Gets the tile-component's area at the decoded resolution.</summary>
    public GridRectangle DecodedBounds => this.Resolutions[this.DecodedResolutions - 1].Bounds;

    public bool IsReversible => this.Coding.Wavelet == WaveletFilter.Reversible53;
}
