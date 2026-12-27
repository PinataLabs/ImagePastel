// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// What <see cref="Cr2Decoder"/> returns from a CR2 file.
/// </summary>
public enum Cr2DecodeTarget
{
    /// <summary>
    /// The developed photo: an RGB image of the active area, made from the raw image as
    /// <see cref="Cr2Decoder.Development"/> says. It is <see cref="PixelFormats.Rgb48"/> unless another pixel
    /// type is asked for. It is the default.
    /// </summary>
    Developed,

    /// <summary>
    /// The JPEG the camera embedded in the file, decoded by the JPEG decoder.
    /// </summary>
    EmbeddedPreview,

    /// <summary>
    /// The raw data before development, as <see cref="PixelFormats.L16"/>: one value per photosite of the whole
    /// sensor, the covered border included, in unscaled raw counts. An sRAW or mRAW file has none, so this
    /// target throws <see cref="System.NotSupportedException"/> for it.
    /// </summary>
    RawMosaic,
}
