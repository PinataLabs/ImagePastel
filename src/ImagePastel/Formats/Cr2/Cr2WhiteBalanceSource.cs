// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Where <see cref="Cr2Metadata.AsShotWhiteBalance"/> comes from.
/// </summary>
public enum Cr2WhiteBalanceSource
{
    /// <summary>
    /// The white balance the camera recorded for the shot.
    /// </summary>
    AsShot,

    /// <summary>
    /// The file has no as-shot white balance that this reader understands, so development uses a daylight
    /// white balance. <see cref="Cr2Metadata.AsShotWhiteBalance"/> is then all 1.
    /// </summary>
    Fallback,
}
