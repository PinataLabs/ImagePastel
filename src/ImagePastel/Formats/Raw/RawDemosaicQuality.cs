// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// The trade between quality and speed when the missing colours of each pixel of a raw image are
/// reconstructed (demosaicing). The names say what is wanted, so the algorithm behind each may change.
/// </summary>
public enum RawDemosaicQuality
{
    /// <summary>The best result. It is the default.</summary>
    Quality,

    /// <summary>A faster result with more artefacts around fine detail.</summary>
    Fast,
}
