// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>The parameters in force for one tile-component, after the main header and the tile's own headers.</summary>
internal readonly struct TileComponentParameters
{
    private TileComponentParameters(ComponentCodingStyle coding, QuantizationStyle quantization, int regionOfInterestShift)
    {
        this.Coding = coding;
        this.Quantization = quantization;
        this.RegionOfInterestShift = regionOfInterestShift;
    }

    public ComponentCodingStyle Coding { get; }

    public QuantizationStyle Quantization { get; }

    /// <summary>Gets the Maxshift value of RGN, or 0.</summary>
    public int RegionOfInterestShift { get; }

    /// <summary>
    /// Applies the precedence of T.800 A.6.2: the tile's COC, then the tile's COD, then the main COC, then the
    /// main COD. QCC and QCD follow the same rule.
    /// </summary>
    public static TileComponentParameters Resolve(CodingParameters main, CodingParameters tile, int component)
        => new(
            tile.ComponentCoding(component) ?? tile.DefaultCoding ?? main.ComponentCoding(component) ?? main.DefaultCoding,
            tile.ComponentQuantization(component) ?? tile.DefaultQuantization ?? main.ComponentQuantization(component) ?? main.DefaultQuantization,
            tile.RegionOfInterestShift(component) ?? main.RegionOfInterestShift(component) ?? 0);
}
