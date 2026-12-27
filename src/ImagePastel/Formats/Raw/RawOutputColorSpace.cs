// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// The colour space a developed image is delivered in. Except for <see cref="Srgb"/> and
/// <see cref="CameraRgb"/>, the image carries an ICC profile that describes its colour space.
/// </summary>
public enum RawOutputColorSpace
{
    /// <summary>sRGB, gamma-encoded. The image carries no ICC profile, as sRGB is what viewers assume.</summary>
    Srgb,

    /// <summary>sRGB primaries with linear values.</summary>
    LinearSrgb,

    /// <summary>Display P3 with the sRGB curve.</summary>
    DisplayP3,

    /// <summary>A space compatible with Adobe RGB (1998).</summary>
    AdobeRgb,

    /// <summary>ProPhoto RGB (ROMM RGB), with a D50 white point and gamma 1.8.</summary>
    ProPhotoRgb,

    /// <summary>ITU-R BT.2020 primaries with the BT.709 curve.</summary>
    Rec2020,

    /// <summary>
    /// The camera's own linear RGB after white balance, with no conversion to a standard colour space and no
    /// ICC profile.
    /// </summary>
    CameraRgb,
}
