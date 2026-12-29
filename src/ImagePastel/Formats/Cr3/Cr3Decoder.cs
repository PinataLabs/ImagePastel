// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Image decoder for Canon CR3 camera raw files. It identifies them and, when <see cref="Target"/> asks for it,
/// decodes the camera's embedded preview. It cannot develop the raw image yet, so <c>Image.Load</c> throws
/// <see cref="NotSupportedException"/> unless it is given a decoder whose <see cref="Target"/> is
/// <see cref="Cr3DecodeTarget.EmbeddedPreview"/>. That target throws it too for an HDR PQ file, whose preview
/// is HEVC. No image is rotated: the camera's orientation is in the Exif profile.
/// </summary>
public sealed class Cr3Decoder : IImageDecoder, IImageInfoDetector
{
    /// <summary>
    /// Gets or sets what the decoder returns. The default is <see cref="Cr3DecodeTarget.Developed"/>, which is not
    /// supported yet.
    /// </summary>
    public Cr3DecodeTarget Target { get; set; } = Cr3DecodeTarget.Developed;

    /// <summary>
    /// Gets or sets a value indicating whether the Exif and XMP profiles are left out of the image's metadata.
    /// <see cref="Cr3Metadata"/> is filled either way.
    /// </summary>
    public bool IgnoreMetadata { get; set; }

    /// <inheritdoc/>
    /// <exception cref="InvalidImageContentException">
    /// The file or its preview is not valid. Or the preview's pixels exceed an allocation limit, and the inner
    /// exception is <see cref="Memory.InvalidMemoryOperationException"/>.
    /// </exception>
    /// <exception cref="Memory.InvalidMemoryOperationException">
    /// The sensor has more than 2^28 photosites, or the preview's coded bytes exceed an allocation limit.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// <see cref="Target"/> is <see cref="Cr3DecodeTarget.Developed"/>. Or the file is an HDR PQ file, whose
    /// preview is HEVC, or a Canon RAW movie, a RAW burst or a frame taken from one.
    /// </exception>
    public Image<TPixel> Decode<TPixel>(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(stream, nameof(stream));

        var decoder = new Cr3DecoderCore(configuration, this.Target, this.IgnoreMetadata);
        return decoder.DecodeKeepingMemoryLimitException<TPixel>(decoder.Configuration, stream, cancellationToken);
    }

    /// <inheritdoc/>
    public Image Decode(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        => this.Target == Cr3DecodeTarget.EmbeddedPreview
        ? this.Decode<Rgb24>(configuration, stream, cancellationToken)
        : this.Decode<Rgb48>(configuration, stream, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    /// With <see cref="Cr3DecodeTarget.EmbeddedPreview"/> the size and pixel type are those of the preview JPEG.
    /// For an HDR PQ file, whose preview cannot be read, they are the same as with the default target.
    /// </remarks>
    /// <exception cref="InvalidImageContentException">
    /// The file is not a valid CR3 file, or <see cref="Target"/> asks for the preview and it is not valid.
    /// </exception>
    /// <exception cref="Memory.InvalidMemoryOperationException">
    /// The sensor has more than 2^28 photosites, or the preview's coded bytes exceed an allocation limit.
    /// </exception>
    /// <exception cref="NotSupportedException">The file is a Canon RAW movie, a RAW burst or a frame taken from one.</exception>
    public IImageInfo Identify(Configuration configuration, Stream stream, CancellationToken cancellationToken)
    {
        Guard.NotNull(stream, nameof(stream));

        var decoder = new Cr3DecoderCore(configuration, this.Target, this.IgnoreMetadata);
        return decoder.IdentifyKeepingMemoryLimitException(decoder.Configuration, stream, cancellationToken);
    }
}
