// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// Provides JPEG 2000 specific metadata information for the image frame. The decoder reads one frame and
/// sets nothing here.
/// </summary>
public sealed class Jpeg2000FrameMetadata : IDeepCloneable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Jpeg2000FrameMetadata"/> class.
    /// </summary>
    public Jpeg2000FrameMetadata()
    {
    }

    /// <inheritdoc/>
    public IDeepCloneable DeepClone() => new Jpeg2000FrameMetadata();
}
