// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// A JPEG 2000 image as <see cref="Jpeg2000RawDecoder"/> returns it: the codestream's components, and the
/// colour metadata that a JP2 file carries, which is reported but not applied.
/// </summary>
public sealed class Jpeg2000RawImage
{
    internal Jpeg2000RawImage(int width, int height, IReadOnlyList<Jpeg2000Component> components, Jpeg2000ColorMetadata colorMetadata)
        : this(width, height, components, colorMetadata, 0, 0)
    {
    }

    internal Jpeg2000RawImage(int width, int height, IReadOnlyList<Jpeg2000Component> components, Jpeg2000ColorMetadata colorMetadata, int originX, int originY)
    {
        this.Width = width;
        this.Height = height;
        this.Components = components;
        this.ColorMetadata = colorMetadata;
        this.OriginX = originX;
        this.OriginY = originY;
    }

    /// <summary>Gets the width of the image area on the reference grid, at the decoded resolution.</summary>
    public int Width { get; }

    /// <summary>Gets the height of the image area on the reference grid, at the decoded resolution.</summary>
    public int Height { get; }

    /// <summary>Gets the components, in codestream order.</summary>
    public IReadOnlyList<Jpeg2000Component> Components { get; }

    /// <summary>
    /// Gets the colour metadata of a JP2 or JPX file. For a raw codestream it is <see cref="Jpeg2000ColorMetadata.Empty"/>.
    /// </summary>
    public Jpeg2000ColorMetadata ColorMetadata { get; }

    /// <summary>
    /// Gets the image area's left edge on the reference grid (<c>XOsiz</c>), at the decoded resolution. A
    /// component's sample for image column x is at index <c>floor((OriginX + x) / HorizontalSeparation) -
    /// ceil(OriginX / HorizontalSeparation)</c>, clamped to the component's width.
    /// </summary>
    public int OriginX { get; }

    /// <summary>
    /// Gets the image area's top edge on the reference grid (<c>YOsiz</c>), at the decoded resolution. Rows map to
    /// a component's samples as columns do, with <see cref="Jpeg2000Component.VerticalSeparation"/>.
    /// </summary>
    public int OriginY { get; }
}
