// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// How a CR3 file stores its full-size picture.
/// </summary>
internal enum Cr3PictureCodec
{
    Jpeg,

    /// <summary>
    /// HEVC, which HDR PQ files use (canon_cr3 readme, "HDR"; the EOS R8 samples).
    /// </summary>
    Hevc,
}
