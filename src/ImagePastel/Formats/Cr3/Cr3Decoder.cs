// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Image decoder for Canon CR3 camera raw files. It identifies them. It cannot decode them yet.
/// </summary>
internal sealed class Cr3Decoder : IImageDecoder, IImageInfoDetector
{
    private const string DecodeMessage = "Decoding a CR3 image is not supported. Only Identify reads CR3 files.";

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="Identify"/> leaves out the Exif and XMP profiles.
    /// <see cref="Cr3Metadata"/> is filled either way.
    /// </summary>
    public bool IgnoreMetadata { get; set; }

    /// <inheritdoc/>
    /// <exception cref="NotSupportedException">Always.</exception>
    public Image<TPixel> Decode<TPixel>(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
        => throw new NotSupportedException(DecodeMessage);

    /// <inheritdoc/>
    /// <exception cref="NotSupportedException">Always.</exception>
    public Image Decode(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        => throw new NotSupportedException(DecodeMessage);

    /// <inheritdoc/>
    /// <exception cref="InvalidImageContentException">The file is not a valid CR3 file.</exception>
    /// <exception cref="Memory.InvalidMemoryOperationException">The sensor has more than 2^28 photosites.</exception>
    /// <exception cref="NotSupportedException">The file is a Canon RAW movie, a RAW burst or a frame taken from one.</exception>
    public IImageInfo Identify(Configuration configuration, Stream stream, CancellationToken cancellationToken)
    {
        Guard.NotNull(stream, nameof(stream));

        var decoder = new Cr3DecoderCore(configuration, this.IgnoreMetadata);
        return decoder.IdentifyKeepingMemoryLimitException(decoder.Configuration, stream, cancellationToken);
    }
}
