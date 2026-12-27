// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// The colour filter array of a raw image: the 2x2 Bayer block of red, green and blue filters that repeats
/// across the sensor. Each name reads the block row by row from the top-left photosite of the image area.
/// </summary>
public enum CfaPattern
{
    /// <summary>Red and green on the first row, green and blue on the second.</summary>
    Rggb,

    /// <summary>Blue and green on the first row, green and red on the second.</summary>
    Bggr,

    /// <summary>Green and red on the first row, blue and green on the second.</summary>
    Grbg,

    /// <summary>Green and blue on the first row, red and green on the second.</summary>
    Gbrg,
}
