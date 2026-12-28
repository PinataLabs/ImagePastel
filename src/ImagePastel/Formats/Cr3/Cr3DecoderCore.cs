// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Reads a Canon CR3 file.
/// </summary>
internal sealed class Cr3DecoderCore : IImageDecoderInternals
{
    private const int DevelopedBitsPerPixel = 48;

    public Cr3DecoderCore(Configuration configuration)
        => this.Configuration = configuration ?? Configuration.Default;

    /// <inheritdoc/>
    public Configuration Configuration { get; }

    /// <inheritdoc/>
    public Size Dimensions { get; private set; }

    /// <inheritdoc/>
    public Image<TPixel> Decode<TPixel>(BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public IImageInfo Identify(BufferedReadStream stream, CancellationToken cancellationToken)
    {
        Cr3Container container = Cr3Container.Read(stream, cancellationToken);
        this.Dimensions = container.SensorInfo.ActiveArea.Size;
        return new ImageInfo(new PixelTypeInfo(DevelopedBitsPerPixel), this.Dimensions.Width, this.Dimensions.Height, new ImageMetadata());
    }
}
