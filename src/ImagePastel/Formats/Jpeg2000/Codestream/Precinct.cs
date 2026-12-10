// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// A precinct (T.800 B.6): one cell of a resolution level's precinct partition. Each packet carries one layer
/// of one precinct.
/// </summary>
internal sealed class Precinct
{
    public Precinct(PrecinctBand[] bands, long referenceX, long referenceY)
    {
        this.Bands = bands;
        this.ReferenceX = referenceX;
        this.ReferenceY = referenceY;
    }

    /// <summary>Gets the precinct's part of each sub-band of the resolution level, in the order LL, or HL, LH, HH.</summary>
    public PrecinctBand[] Bands { get; }

    /// <summary>Gets the reference grid column at which the position-based progression orders reach the precinct.</summary>
    public long ReferenceX { get; }

    /// <summary>Gets the reference grid row at which the position-based progression orders reach the precinct.</summary>
    public long ReferenceY { get; }
}
