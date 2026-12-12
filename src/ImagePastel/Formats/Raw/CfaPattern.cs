// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// The 2x2 Bayer arrangement of colour filters that repeats across a raw mosaic. Each name reads the
/// block row by row from the active area's top-left photosite.
/// </summary>
internal enum CfaPattern
{
    Rggb,
    Bggr,
    Grbg,
    Gbrg,
}
