// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// The Windows icon format.
/// </summary>
public sealed class IcoFormat : IImageFormat<IcoMetadata>
{
    private IcoFormat()
    {
    }

    /// <summary>
    /// Gets the current instance.
    /// </summary>
    public static IcoFormat Instance { get; } = new IcoFormat();

    /// <inheritdoc/>
    public string Name => "ICO";

    /// <inheritdoc/>
    public string DefaultMimeType => "image/vnd.microsoft.icon";

    /// <inheritdoc/>
    public IEnumerable<string> MimeTypes => IcoConstants.IcoMimeTypes;

    /// <inheritdoc/>
    public IEnumerable<string> FileExtensions => IcoConstants.IcoFileExtensions;

    /// <inheritdoc/>
    public IcoMetadata CreateDefaultFormatMetadata() => new IcoMetadata();
}
