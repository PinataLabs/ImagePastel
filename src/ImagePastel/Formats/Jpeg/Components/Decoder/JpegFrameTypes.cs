// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;

/// <summary>
/// The kinds of frame a scan decoder decodes.
/// </summary>
[Flags]
internal enum JpegFrameTypes
{
    /// <summary>
    /// No frame.
    /// </summary>
    None = 0,

    /// <summary>
    /// A DCT frame: baseline, extended sequential or progressive (SOF0 to SOF2).
    /// </summary>
    Dct = 1,

    /// <summary>
    /// A lossless frame (SOF3).
    /// </summary>
    Lossless = 2,
}
