// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Metadata.Profiles.Icc;

/// <summary>
/// Multi process element signature
/// </summary>
internal enum IccMultiProcessElementSignature : uint
{
    /// <summary>
    /// Set of curves
    /// </summary>
    /// <remarks>
    /// ICC.1:2022, Table 57 names the signature 'cvst' but gives the hexadecimal value of 'mflt'. ICC.2:2019 and the
    /// profiles of the ICC have the value of 'cvst'.
    /// </remarks>
    CurveSet = 0x63767374,  // cvst

    /// <summary>
    /// Matrix transformation
    /// </summary>
    Matrix = 0x6D617466,    // matf

    /// <summary>
    /// Color lookup table
    /// </summary>
    Clut = 0x636C7574,      // clut

    /// <summary>
    /// Reserved for future expansion. Do not use!
    /// </summary>
    BAcs = 0x62414353,      // bACS

    /// <summary>
    /// Reserved for future expansion. Do not use!
    /// </summary>
    EAcs = 0x65414353,      // eACS
}
