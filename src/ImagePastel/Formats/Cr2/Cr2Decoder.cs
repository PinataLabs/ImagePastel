// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Image decoder for Canon CR2 files.
/// </summary>
internal sealed class Cr2Decoder : IImageDecoder, IImageInfoDetector, ICr2DecoderOptions
{
    /// <summary>
    /// Gets or sets what the decoder returns.
    /// </summary>
    public Cr2DecodeTarget Target { get; set; } = Cr2DecodeTarget.RawMosaic;

    /// <inheritdoc/>
    public bool IgnoreMetadata { get; set; }

    /// <inheritdoc/>
    /// <remarks>
    /// A sensor of more than 2^28 photosites throws <see cref="InvalidMemoryOperationException"/>.
    /// </remarks>
    public Image<TPixel> Decode<TPixel>(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(stream, nameof(stream));

        var decoder = new Cr2DecoderCore(configuration, this);
        return decoder.DecodeKeepingMemoryLimitException<TPixel>(decoder.Configuration, stream, cancellationToken);
    }

    /// <inheritdoc/>
    public Image Decode(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        => this.Target == Cr2DecodeTarget.EmbeddedPreview
            ? this.Decode<Rgb24>(configuration, stream, cancellationToken)
            : this.Decode<L16>(configuration, stream, cancellationToken);

    /// <inheritdoc/>
    public IImageInfo Identify(Configuration configuration, Stream stream, CancellationToken cancellationToken)
    {
        Guard.NotNull(stream, nameof(stream));

        var decoder = new Cr2DecoderCore(configuration, this);
        return decoder.IdentifyKeepingMemoryLimitException(decoder.Configuration, stream, cancellationToken);
    }
}
