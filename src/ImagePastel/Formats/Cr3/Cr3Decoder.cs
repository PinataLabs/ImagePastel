// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Image decoder for Canon CR3 camera raw files, both lossless RAW and lossy C-RAW. By default it returns the photo
/// developed from the raw image, see <see cref="Target"/>. No image is rotated: the camera's orientation is in the Exif
/// profile.
/// </summary>
/// <remarks>
/// <para>
/// These cameras have their own colour matrix: EOS R, RP, R5, R5 Mark II, R6, R6 Mark II, R10 and 200D II (250D,
/// Rebel SL3, Kiss X10). The EOS R8, R50 and R5 C use that of a camera with the same sensor. Every other camera uses
/// an average over the first eight, so its colours are less accurate. <see cref="Cr3Metadata.ColorMatrixSource"/>
/// says which.
/// </para>
/// <para>
/// A Dual Pixel RAW file gives its first image, the normal picture. An HDR PQ RAW file develops as any other raw file
/// does: the image is in the output colour space of <see cref="Development"/>, without the PQ curve.
/// </para>
/// <para>
/// Canon does not publish how the raw image is coded. Camera files confirm most of the rules that this decoder uses, but
/// not all of them. <c>docs/cr3/crx.md</c> in the source repository lists the rules, and the forms that are refused.
/// </para>
/// </remarks>
public sealed class Cr3Decoder : IImageDecoder, IImageInfoDetector
{
    /// <summary>
    /// Gets or sets what the decoder returns. The default is <see cref="Cr3DecodeTarget.Developed"/>.
    /// </summary>
    public Cr3DecodeTarget Target { get; set; } = Cr3DecodeTarget.Developed;

    /// <summary>
    /// Gets or sets how the raw image is developed. Only the <see cref="Cr3DecodeTarget.Developed"/> target uses it.
    /// Null means the default options.
    /// </summary>
    public RawDevelopmentOptions Development { get; set; } = new();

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
    /// The sensor has more than 2^28 photosites, or the raw image or the preview's coded bytes exceed an allocation
    /// limit.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// <see cref="Target"/> is <see cref="Cr3DecodeTarget.Developed"/>, and the raw image is in a form that no known
    /// file has. Or <see cref="Target"/> is <see cref="Cr3DecodeTarget.EmbeddedPreview"/>, and the file is an
    /// HDR PQ file, whose preview is HEVC. Or the file is a Canon RAW movie, a RAW burst or a frame taken from one.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <see cref="Development"/> asks for a custom white balance that cannot be used.
    /// </exception>
    public Image<TPixel> Decode<TPixel>(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(stream, nameof(stream));

        var decoder = new Cr3DecoderCore(configuration, this.Target, this.IgnoreMetadata, this.Development);
        return decoder.DecodeKeepingMemoryLimitException<TPixel>(decoder.Configuration, OffsetStream.FromCurrentPosition(stream), cancellationToken);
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

        var decoder = new Cr3DecoderCore(configuration, this.Target, this.IgnoreMetadata, this.Development);
        return decoder.IdentifyKeepingMemoryLimitException(decoder.Configuration, OffsetStream.FromCurrentPosition(stream), cancellationToken);
    }
}
