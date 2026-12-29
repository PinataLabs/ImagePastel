// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Where <see cref="Cr3Metadata.AsShotWhiteBalance"/> comes from.
/// </summary>
public enum Cr3WhiteBalanceSource
{
    /// <summary>
    /// The white balance the camera recorded for the shot, from the ColorData in its MakerNote.
    /// </summary>
    AsShot,

    /// <summary>
    /// The file has no as-shot white balance that this reader understands.
    /// <see cref="Cr3Metadata.AsShotWhiteBalance"/> is then all 1.
    /// </summary>
    Fallback,
}
