// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// The Windows cursor format.
/// </summary>
public sealed class CurFormat : IImageFormat<CurMetadata>
{
    private CurFormat()
    {
    }

    /// <summary>
    /// Gets the current instance.
    /// </summary>
    public static CurFormat Instance { get; } = new CurFormat();

    /// <inheritdoc/>
    public string Name => "CUR";

    /// <inheritdoc/>
    public string DefaultMimeType => "image/x-win-bitmap";

    /// <inheritdoc/>
    public IEnumerable<string> MimeTypes => IcoConstants.CurMimeTypes;

    /// <inheritdoc/>
    public IEnumerable<string> FileExtensions => IcoConstants.CurFileExtensions;

    /// <inheritdoc/>
    public CurMetadata CreateDefaultFormatMetadata() => new CurMetadata();
}
