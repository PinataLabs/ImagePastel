// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// Where the white balance multipliers come from.
/// </summary>
internal enum RawWhiteBalance
{
    /// <summary>The multipliers the camera recorded. Without them, <see cref="Daylight"/>.</summary>
    AsShot,

    /// <summary>The multipliers that make a D65 neutral white, taken from the colour matrix.</summary>
    Daylight,

    /// <summary>The multipliers in <see cref="RawDevelopmentOptions.CustomWhiteBalance"/>.</summary>
    Custom,
}
