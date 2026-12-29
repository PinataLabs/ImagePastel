// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Where the as-shot white balance of a CR3 file comes from.
/// </summary>
internal enum Cr3WhiteBalanceSource
{
    /// <summary>
    /// The file has no white balance that can be read.
    /// </summary>
    Fallback,

    /// <summary>
    /// The camera's ColorData.
    /// </summary>
    AsShot,
}
