// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Metadata;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Extension methods for <see cref="ImageMetadata"/> that deal with CR2 metadata.
/// </summary>
internal static class Cr2MetadataExtensions
{
    /// <summary>
    /// Gets the CR2 format specific metadata of the image.
    /// </summary>
    /// <param name="metadata">The metadata this method extends.</param>
    /// <returns>The <see cref="Cr2Metadata"/>.</returns>
    public static Cr2Metadata GetCr2Metadata(this ImageMetadata metadata) => metadata.GetFormatMetadata(Cr2Format.Instance);
}
