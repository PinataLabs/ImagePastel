// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Formats.Raw;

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
    /// Gets how the raw image is developed with the <see cref="Cr2DecodeTarget.Developed"/> target.
    /// </summary>
    RawDevelopmentOptions Development { get; }

    /// <summary>
    /// Gets a value indicating whether the decoder leaves the Exif and XMP profiles out of the image's
    /// metadata. <see cref="Cr2Metadata"/> is filled either way.
    /// </summary>
    bool IgnoreMetadata { get; }
}
