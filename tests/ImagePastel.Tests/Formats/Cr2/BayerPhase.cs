// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>The colour filter layout of the top-left 2x2 block of a Bayer mosaic, in row-major order.</summary>
public enum BayerPhase
{
    Rggb,
    Bggr,
    Grbg,
    Gbrg,
}
