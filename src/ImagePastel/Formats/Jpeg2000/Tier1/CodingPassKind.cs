// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Tier1;

/// <summary>One of the three coding passes over a bit-plane (T.800 D.3).</summary>
internal enum CodingPassKind
{
    Cleanup = 0,
    SignificancePropagation = 1,
    MagnitudeRefinement = 2,
}
