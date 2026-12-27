// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// The kind of raw image a CR2 file holds.
/// </summary>
public enum Cr2RawKind
{
    /// <summary>
    /// The full raw image: one value per photosite behind a Bayer colour filter.
    /// </summary>
    Raw,

    /// <summary>
    /// Canon's sRAW: a smaller raw image that stores luminance and colour differences (YCbCr), with the colour
    /// at half the width.
    /// </summary>
    SRaw,

    /// <summary>
    /// Canon's mRAW: a medium-sized raw image that stores luminance and colour differences (YCbCr), with the
    /// colour at half the width and half the height.
    /// </summary>
    MRaw,
}
