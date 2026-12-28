// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// How an icon entry stores its image.
/// </summary>
public enum IconEntryEncoding
{
    /// <summary>
    /// A bitmap without a file header, followed by a transparency mask.
    /// </summary>
    Bmp,

    /// <summary>
    /// A whole PNG file.
    /// </summary>
    Png
}
