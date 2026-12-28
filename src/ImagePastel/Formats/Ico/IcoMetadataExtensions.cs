// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Metadata;

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// Extension methods for <see cref="ImageMetadata"/> that deal with icon and cursor metadata.
/// </summary>
public static class IcoMetadataExtensions
{
    /// <summary>
    /// Gets the icon metadata of the image. For an image that was not loaded from an icon file, it holds default
    /// values.
    /// </summary>
    /// <param name="metadata">The metadata this method extends.</param>
    /// <returns>The <see cref="IcoMetadata"/>.</returns>
    public static IcoMetadata GetIcoMetadata(this ImageMetadata metadata) => metadata.GetFormatMetadata(IcoFormat.Instance);

    /// <summary>
    /// Gets the cursor metadata of the image. For an image that was not loaded from a cursor file, it holds
    /// default values.
    /// </summary>
    /// <param name="metadata">The metadata this method extends.</param>
    /// <returns>The <see cref="CurMetadata"/>.</returns>
    public static CurMetadata GetCurMetadata(this ImageMetadata metadata) => metadata.GetFormatMetadata(CurFormat.Instance);
}
