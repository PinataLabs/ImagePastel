// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// One image of an <see cref="IconFile"/>, with its own size.
/// </summary>
public sealed class IconEntry
{
    internal IconEntry(Image image, Point hotspot)
    {
        this.Image = image;
        this.Hotspot = hotspot;
    }

    /// <summary>
    /// Gets the image. The <see cref="IconFile"/> owns it and disposes it.
    /// </summary>
    public Image Image { get; }

    /// <summary>
    /// Gets the pixel that marks the click point of a cursor, counted from the top-left pixel. It is the value in
    /// the file, which can lie outside the image. It is (0, 0) for an icon.
    /// </summary>
    public Point Hotspot { get; }
}
