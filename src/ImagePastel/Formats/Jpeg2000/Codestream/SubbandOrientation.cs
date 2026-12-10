// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// A sub-band's orientation. The first letter is the horizontal filter and the second the vertical one. The
/// values of HL, LH and HH are their order within a resolution level, in packets and in QCD.
/// </summary>
internal enum SubbandOrientation
{
    LL = 0,
    HL = 1,
    LH = 2,
    HH = 3,
}
