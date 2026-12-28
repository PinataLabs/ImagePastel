// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// The Canon CR3 camera raw format.
/// </summary>
internal sealed class Cr3Format : IImageFormat<Cr3Metadata>
{
    private Cr3Format()
    {
    }

    /// <summary>
    /// Gets the current instance.
    /// </summary>
    public static Cr3Format Instance { get; } = new Cr3Format();

    /// <inheritdoc/>
    public string Name => "CR3";

    /// <inheritdoc/>
    public string DefaultMimeType => "image/x-canon-cr3";

    /// <inheritdoc/>
    public IEnumerable<string> MimeTypes => Cr3Constants.MimeTypes;

    /// <inheritdoc/>
    public IEnumerable<string> FileExtensions => Cr3Constants.FileExtensions;

    /// <inheritdoc/>
    public Cr3Metadata CreateDefaultFormatMetadata() => new Cr3Metadata();
}
