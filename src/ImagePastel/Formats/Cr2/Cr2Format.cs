// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// The Canon CR2 camera raw format.
/// </summary>
internal sealed class Cr2Format : IImageFormat<Cr2Metadata>
{
    private Cr2Format()
    {
    }

    /// <summary>
    /// Gets the current instance.
    /// </summary>
    public static Cr2Format Instance { get; } = new Cr2Format();

    /// <inheritdoc/>
    public string Name => "CR2";

    /// <inheritdoc/>
    public string DefaultMimeType => "image/x-canon-cr2";

    /// <inheritdoc/>
    public IEnumerable<string> MimeTypes => Cr2Constants.MimeTypes;

    /// <inheritdoc/>
    public IEnumerable<string> FileExtensions => Cr2Constants.FileExtensions;

    /// <inheritdoc/>
    public Cr2Metadata CreateDefaultFormatMetadata() => new Cr2Metadata();
}
