// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// Describes the JPEG 2000 format (ITU-T T.800 and T.801): its name, mime types and file extensions.
/// </summary>
public sealed class Jpeg2000Format : IImageFormat<Jpeg2000Metadata, Jpeg2000FrameMetadata>
{
    private Jpeg2000Format()
    {
    }

    /// <summary>
    /// Gets the current instance.
    /// </summary>
    public static Jpeg2000Format Instance { get; } = new();

    /// <inheritdoc/>
    public string Name => "JPEG 2000";

    /// <inheritdoc/>
    public string DefaultMimeType => "image/jp2";

    /// <inheritdoc/>
    public IEnumerable<string> MimeTypes => Jpeg2000Constants.MimeTypes;

    /// <inheritdoc/>
    public IEnumerable<string> FileExtensions => Jpeg2000Constants.FileExtensions;

    /// <inheritdoc/>
    public Jpeg2000Metadata CreateDefaultFormatMetadata() => new();

    /// <inheritdoc/>
    public Jpeg2000FrameMetadata CreateDefaultFormatFrameMetadata() => new();
}
