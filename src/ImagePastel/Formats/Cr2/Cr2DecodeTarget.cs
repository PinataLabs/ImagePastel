// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// What <see cref="Cr2Decoder"/> returns from a CR2 file.
/// </summary>
internal enum Cr2DecodeTarget
{
    /// <summary>
    /// The raw mosaic as <see cref="PixelFormats.L16"/>: the whole sensor, masked borders included, in
    /// unscaled raw counts.
    /// </summary>
    RawMosaic,

    /// <summary>
    /// The JPEG the camera embedded in the file, decoded by the JPEG decoder.
    /// </summary>
    EmbeddedPreview,
}
