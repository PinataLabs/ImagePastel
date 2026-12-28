// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// What an icon file says about the entry that was loaded.
/// </summary>
public sealed class IcoMetadata : IDeepCloneable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="IcoMetadata"/> class.
    /// </summary>
    public IcoMetadata()
    {
    }

    private IcoMetadata(IcoMetadata other) => this.Encoding = other.Encoding;

    /// <summary>
    /// Gets or sets how the entry stores its image. Saving does not use it. Set <see cref="IcoEncoder.EntryEncoding"/> instead.
    /// </summary>
    public IconEntryEncoding Encoding { get; set; }

    /// <inheritdoc/>
    public IDeepCloneable DeepClone() => new IcoMetadata(this);
}
