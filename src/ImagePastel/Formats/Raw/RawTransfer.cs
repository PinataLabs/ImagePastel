// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// The curve that encodes linear light for an output space.
/// </summary>
internal enum RawTransfer
{
    Linear,

    /// <summary>IEC 61966-2-1.</summary>
    Srgb,

    /// <summary>ITU-R BT.709, which BT.2020 uses for its 10-bit and 12-bit systems.</summary>
    Rec709,

    /// <summary>A pure power curve.</summary>
    Gamma,
}
