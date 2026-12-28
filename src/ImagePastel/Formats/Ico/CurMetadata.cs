// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// What a cursor file says about the entry that was loaded.
/// </summary>
public sealed class CurMetadata : IDeepCloneable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CurMetadata"/> class.
    /// </summary>
    public CurMetadata()
    {
    }

    private CurMetadata(CurMetadata other)
    {
        this.Encoding = other.Encoding;
        this.Hotspot = other.Hotspot;
    }

    /// <summary>
    /// Gets or sets how the entry stores its image. Saving does not use it. Set <see cref="CurEncoder.EntryEncoding"/> instead.
    /// </summary>
    public IconEntryEncoding Encoding { get; set; }

    /// <summary>
    /// Gets or sets the pixel that marks the click point, counted from the top-left pixel. It is the value in the
    /// file, which can lie outside the image. Processing the image does not change it.
    /// </summary>
    public Point Hotspot { get; set; }

    /// <inheritdoc/>
    public IDeepCloneable DeepClone() => new CurMetadata(this);
}
