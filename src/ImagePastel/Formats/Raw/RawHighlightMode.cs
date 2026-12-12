// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// What development does with values above white.
/// </summary>
internal enum RawHighlightMode
{
    /// <summary>Clips every channel at the lowest white-balanced saturation level, so blown areas go neutral white.</summary>
    Clip,

    /// <summary>Keeps values above 1.0. They survive only in floating-point pixel types.</summary>
    Preserve,
}
