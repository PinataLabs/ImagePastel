// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Color;

/// <summary>The colour space of an image's colour channels, as the colour path reads it.</summary>
internal enum Jpeg2000ColorKind
{
    /// <summary>A colour space the path has no rule for. The channel count decides.</summary>
    Unknown,

    /// <summary>One grey channel.</summary>
    Gray,

    /// <summary>Red, green and blue.</summary>
    Rgb,

    /// <summary>Luma and two chroma channels (sYCC), converted to RGB.</summary>
    Ycc,

    /// <summary>Cyan, magenta, yellow and black ink amounts, converted to RGB.</summary>
    Cmyk,
}
