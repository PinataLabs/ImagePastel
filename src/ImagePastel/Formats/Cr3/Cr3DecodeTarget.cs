// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// What <see cref="Cr3Decoder"/> returns from a CR3 file.
/// </summary>
public enum Cr3DecodeTarget
{
    /// <summary>
    /// The photo developed from the lossless RAW or lossy C-RAW image, as <see cref="Cr3Decoder.Development"/> says. It
    /// is the default. It has the size of the camera's own image, and it is <see cref="PixelFormats.Rgb48"/> unless
    /// another pixel type is asked for.
    /// </summary>
    Developed,

    /// <summary>
    /// The full-size JPEG the camera embedded in the file, decoded by the JPEG decoder. It shows the camera's own
    /// processing, and it is <see cref="PixelFormats.Rgb24"/> unless another pixel type is asked for. An HDR PQ
    /// file has no JPEG: its preview is HEVC, and decoding throws <see cref="System.NotSupportedException"/>.
    /// </summary>
    EmbeddedPreview,
}
