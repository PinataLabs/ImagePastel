// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// The options of the CR2 decoder.
/// </summary>
internal interface ICr2DecoderOptions
{
    /// <summary>
    /// Gets what the decoder returns.
    /// </summary>
    Cr2DecodeTarget Target { get; }

    /// <summary>
    /// Gets a value indicating whether the decoder leaves the Exif and XMP profiles out of the image's
    /// metadata. <see cref="Cr2Metadata"/> is filled either way.
    /// </summary>
    bool IgnoreMetadata { get; }
}
