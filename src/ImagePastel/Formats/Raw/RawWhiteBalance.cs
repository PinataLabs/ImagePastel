// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// Where the white balance of a developed image comes from.
/// </summary>
public enum RawWhiteBalance
{
    /// <summary>What the camera recorded for the shot. When the file has none that can be read, <see cref="Daylight"/>.</summary>
    AsShot,

    /// <summary>A white balance for daylight (the D65 illuminant).</summary>
    Daylight,

    /// <summary>The multipliers in <see cref="RawDevelopmentOptions.CustomWhiteBalance"/>.</summary>
    Custom,
}
