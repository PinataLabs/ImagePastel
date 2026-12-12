// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// The colour space a developed image is delivered in.
/// </summary>
internal enum RawOutputColorSpace
{
    /// <summary>sRGB, gamma-encoded. The image carries no pixel profile.</summary>
    Srgb,

    /// <summary>sRGB primaries with linear values.</summary>
    LinearSrgb,

    /// <summary>Display P3 with the sRGB curve.</summary>
    DisplayP3,

    /// <summary>A space compatible with Adobe RGB (1998).</summary>
    AdobeRgb,

    /// <summary>ProPhoto RGB (ROMM RGB), D50, gamma 1.8.</summary>
    ProPhotoRgb,

    /// <summary>ITU-R BT.2020 primaries with the BT.709 curve.</summary>
    Rec2020,

    /// <summary>Linear camera RGB after white balance. No colour matrix and no pixel profile.</summary>
    CameraRgb,
}
