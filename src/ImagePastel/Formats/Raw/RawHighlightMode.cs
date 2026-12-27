// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// What development does with highlights, the areas too bright for the sensor or the output to hold.
/// </summary>
public enum RawHighlightMode
{
    /// <summary>
    /// Clips all channels together, so that blown areas come out white with no colour cast. A negative
    /// <see cref="RawDevelopmentOptions.ExposureEv"/> makes them grey.
    /// </summary>
    Clip,

    /// <summary>
    /// Keeps values above white. They survive only in floating-point pixel types such as
    /// <see cref="PixelFormats.RgbaVector"/>, and other pixel types clamp them. Blown areas can have a colour cast.
    /// </summary>
    Preserve,
}
