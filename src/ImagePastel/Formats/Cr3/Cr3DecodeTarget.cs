// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// What <see cref="Cr3Decoder"/> returns from a CR3 file.
/// </summary>
internal enum Cr3DecodeTarget
{
    /// <summary>
    /// The photo developed from the raw image. It is the default. It is not supported yet: decoding throws
    /// <see cref="System.NotSupportedException"/>.
    /// </summary>
    Developed,

    /// <summary>
    /// The full-size JPEG the camera embedded in the file, decoded by the JPEG decoder. An HDR PQ file has none:
    /// its preview is HEVC, and decoding throws <see cref="System.NotSupportedException"/>.
    /// </summary>
    EmbeddedPreview,
}
