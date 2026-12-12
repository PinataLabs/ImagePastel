// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// The kind of raw image a CR2 file holds.
/// </summary>
internal enum Cr2RawKind
{
    /// <summary>
    /// A Bayer mosaic.
    /// </summary>
    Raw,

    /// <summary>
    /// A small raw image: three YCbCr components with the chroma halved across (the samples' sRAW2).
    /// </summary>
    SRaw,

    /// <summary>
    /// A medium raw image: three YCbCr components with the chroma halved across and down (the samples' sRAW1).
    /// </summary>
    MRaw,
}
