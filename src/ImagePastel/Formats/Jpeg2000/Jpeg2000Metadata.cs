// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Metadata.Profiles.Icc;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// Provides JPEG 2000 specific metadata information for the image.
/// </summary>
public sealed class Jpeg2000Metadata : IDeepCloneable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Jpeg2000Metadata"/> class.
    /// </summary>
    public Jpeg2000Metadata()
    {
    }

    private Jpeg2000Metadata(Jpeg2000Metadata other)
    {
        // The colour boxes are immutable, so they are shared.
        this.ColorMetadata = other.ColorMetadata;
        this.EmbeddedIccProfile = other.EmbeddedIccProfile?.DeepClone();
    }

    /// <summary>
    /// Gets the colour boxes of the JP2 or JPX header as found, or null for a bare codestream and when the
    /// decoder was told to ignore metadata.
    /// </summary>
    // The setter is internal because only the decoder reads a file's boxes.
    public Jpeg2000ColorMetadata ColorMetadata { get; internal set; }

    /// <summary>
    /// Gets or sets the ICC profile that the file's colour specification holds, or null when it gives an
    /// enumerated colour space or none. It is set even where it does not describe the decoded pixels (CMYK),
    /// so it is not always the pixel profile.
    /// </summary>
    public IccProfile EmbeddedIccProfile { get; set; }

    /// <inheritdoc/>
    public IDeepCloneable DeepClone() => new Jpeg2000Metadata(this);
}
