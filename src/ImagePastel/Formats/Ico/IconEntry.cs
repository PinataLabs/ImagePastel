// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// One image of an <see cref="IconFile"/>, with its own size.
/// </summary>
public sealed class IconEntry
{
    internal IconEntry(Image image) => this.Image = image;

    /// <summary>
    /// Gets the image. The <see cref="IconFile"/> owns it and disposes it.
    /// </summary>
    public Image Image { get; }

    /// <summary>
    /// Gets the pixel that marks the click point of a cursor, which is <see cref="CurMetadata.Hotspot"/> of the
    /// image. It is (0, 0) for an icon.
    /// </summary>
    public Point Hotspot => this.Image.Metadata.GetCurMetadata().Hotspot;
}
