// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Metadata;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Extension methods for <see cref="ImageMetadata"/> that deal with CR3 metadata.
/// </summary>
public static class Cr3MetadataExtensions
{
    /// <summary>
    /// Gets the CR3 format specific metadata of the image. For an image that was not loaded from a CR3 file, it
    /// holds default values.
    /// </summary>
    /// <param name="metadata">The metadata this method extends.</param>
    /// <returns>The <see cref="Cr3Metadata"/>.</returns>
    public static Cr3Metadata GetCr3Metadata(this ImageMetadata metadata) => metadata.GetFormatMetadata(Cr3Format.Instance);
}
