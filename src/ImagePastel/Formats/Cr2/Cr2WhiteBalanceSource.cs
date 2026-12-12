// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Where <see cref="Cr2Metadata.AsShotWhiteBalance"/> comes from.
/// </summary>
internal enum Cr2WhiteBalanceSource
{
    /// <summary>
    /// The camera's as-shot white balance, from the MakerNote's ColorData.
    /// </summary>
    AsShot,

    /// <summary>
    /// The file has no as-shot white balance that this reader understands, so development uses the colour
    /// matrix's D65 neutral. The multipliers are all 1.
    /// </summary>
    Fallback,
}
