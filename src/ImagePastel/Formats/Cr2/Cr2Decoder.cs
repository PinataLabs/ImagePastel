// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Image decoder for Canon CR2 camera raw files. By default it returns the developed photo, see
/// <see cref="Target"/>. The photo is not rotated: the camera's orientation is in the Exif profile.
/// </summary>
public sealed class Cr2Decoder : IImageDecoder, IImageInfoDetector, ICr2DecoderOptions
{
    /// <summary>
    /// Gets or sets what the decoder returns. The default is <see cref="Cr2DecodeTarget.Developed"/>.
    /// </summary>
    public Cr2DecodeTarget Target { get; set; } = Cr2DecodeTarget.Developed;

    /// <summary>
    /// Gets or sets how the raw image is developed. Only the <see cref="Cr2DecodeTarget.Developed"/> target uses it.
    /// Null means the default options.
    /// </summary>
    public RawDevelopmentOptions Development { get; set; } = new();

    /// <summary>
    /// Gets or sets a value indicating whether the Exif and XMP profiles are left out of the image's metadata.
    /// <see cref="Cr2Metadata"/> is filled either way.
    /// </summary>
    public bool IgnoreMetadata { get; set; }

    /// <inheritdoc/>
    /// <exception cref="InvalidImageContentException">The file is not a valid CR2 file.</exception>
    /// <exception cref="InvalidMemoryOperationException">
    /// The image is too large: the sensor has more than 2^28 photosites, or an allocation limit is exceeded.
    /// </exception>
    /// <exception cref="System.NotSupportedException">
    /// The file is an sRAW or mRAW file, and one of these is true. <see cref="Target"/> is
    /// <see cref="Cr2DecodeTarget.RawMosaic"/>: such a file has no raw mosaic. Or <see cref="Target"/> is
    /// <see cref="Cr2DecodeTarget.Developed"/>, and how the camera stored the colours is not known.
    /// <see cref="Cr2DecodeTarget.EmbeddedPreview"/> works for every such file.
    /// </exception>
    /// <exception cref="System.ArgumentException">
    /// <see cref="Development"/> asks for a custom white balance that cannot be used.
    /// </exception>
    public Image<TPixel> Decode<TPixel>(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(stream, nameof(stream));

        var decoder = new Cr2DecoderCore(configuration, this);
        return decoder.DecodeKeepingMemoryLimitException<TPixel>(decoder.Configuration, OffsetStream.FromCurrentPosition(stream), cancellationToken);
    }

    /// <inheritdoc/>
    public Image Decode(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        => this.Target switch
        {
            Cr2DecodeTarget.EmbeddedPreview => this.Decode<Rgb24>(configuration, stream, cancellationToken),
            Cr2DecodeTarget.RawMosaic => this.Decode<L16>(configuration, stream, cancellationToken),
            _ => this.Decode<Rgb48>(configuration, stream, cancellationToken),
        };

    /// <inheritdoc/>
    public IImageInfo Identify(Configuration configuration, Stream stream, CancellationToken cancellationToken)
    {
        Guard.NotNull(stream, nameof(stream));

        var decoder = new Cr2DecoderCore(configuration, this);
        return decoder.IdentifyKeepingMemoryLimitException(decoder.Configuration, OffsetStream.FromCurrentPosition(stream), cancellationToken);
    }
}
