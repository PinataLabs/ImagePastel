// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// What development does with values above white.
/// </summary>
internal enum RawHighlightMode
{
    /// <summary>
    /// Clips every channel at the lowest white-balanced saturation level, so blown areas go neutral at
    /// <c>s · 2^ExposureEv</c>, where <c>s = (white - black) / (maximum - black)</c>. They are grey, not white,
    /// when the sensor saturates below the sample maximum.
    /// </summary>
    Clip,

    /// <summary>
    /// Keeps values above 1.0. They survive only in floating-point pixel types. Saturated photosites are not
    /// levelled: when two places of one colour have different black levels, a saturated area of that colour
    /// keeps a checkerboard of their difference in <c>s</c>, about 1e-5 for a black offset of one count.
    /// </summary>
    Preserve,
}
