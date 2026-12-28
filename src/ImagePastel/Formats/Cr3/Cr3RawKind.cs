// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// How a CR3 file compresses its raw image.
/// </summary>
internal enum Cr3RawKind
{
    /// <summary>
    /// Lossless RAW, with no wavelet levels.
    /// </summary>
    Raw,

    /// <summary>
    /// Lossy C-RAW, with wavelet levels.
    /// </summary>
    CRaw,
}
