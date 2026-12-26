// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Jpeg;

/// <summary>
/// Image decoder for generating an image out of a jpg stream.
/// </summary>
public sealed class JpegDecoder : IImageDecoder, IJpegDecoderOptions, IImageInfoDetector
{
    /// <inheritdoc/>
    public bool IgnoreMetadata { get; set; }

    /// <summary>
    /// Gets or sets the conversion from the embedded ICC profile that runs after the pixels are
    /// decoded. Defaults to <see cref="ColorProfileConversion.None"/>. Nothing is converted when
    /// <see cref="IgnoreMetadata"/> is set, when the image has no embedded profile, or when the
    /// embedded profile is corrupt or not supported; the image then keeps its embedded profile.
    /// Adobe CMYK and YCCK images with an embedded CMYK profile are converted from their CMYK samples
    /// through that profile instead of through the CMYK-to-RGB formula; without one, the formula stays.
    /// A CMYK profile is never the pixel profile, since the decoded pixels are RGB; it is exposed as
    /// <see cref="JpegMetadata.EmbeddedIccProfile"/>, with or without a conversion.
    /// </summary>
    public ColorProfileConversion ColorProfileConversion { get; set; }

    /// <summary>
    /// Gets or sets the profile to convert to when <see cref="ColorProfileConversion"/> is
    /// <see cref="ColorProfileConversion.ToTargetProfile"/>. Decoding throws when it is missing,
    /// corrupt or not supported.
    /// </summary>
    public IccProfile ColorProfileConversionTarget { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a component stored at half resolution is interpolated when it is
    /// scaled to the size of the image. The default, <see langword="false"/>, repeats each stored sample.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When <see langword="true"/>, a component stored at half the width, half the height or both is interpolated
    /// with a triangle filter. That covers the chroma of 4:2:2, 4:4:0 and 4:2:0 files and the subsampled inks of a
    /// CMYK or YCCK file. On each halved axis an output sample is 3/4 of the nearest stored sample plus 1/4 of the
    /// next nearest, which follows from the JFIF siting of chroma samples at the centre of the pixels they cover.
    /// At the edges of the image the edge sample is repeated. libjpeg calls this fancy upsampling and applies it by
    /// default, so the pixels are within a few levels of <c>djpeg</c>, and colour edges lose the blocks that
    /// repeated samples leave. An image 4 pixels wide or less is an exception: <c>djpeg</c> repeats its samples.
    /// </para>
    /// <para>
    /// A component at any other ratio is still repeated, such as the quarter-width chroma of 4:1:1. So is every
    /// component of a lossless JPEG, and of a JPEG inside a TIFF or a Canon CR2 file.
    /// </para>
    /// <para>
    /// The filter adds about 10% to the decoding time of a 4:2:0 file, and one row of samples per component to
    /// the working memory.
    /// </para>
    /// </remarks>
    public bool SmoothUpsampling { get; set; }

    /// <inheritdoc/>
    public Image<TPixel> Decode<TPixel>(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(stream, nameof(stream));

        using var decoder = new JpegDecoderCore(configuration, this);
        Image<TPixel> image = decoder.Decode<TPixel>(configuration, stream, cancellationToken);
        return DecoderColorProfileConversion.Apply(image, this, cancellationToken);
    }

    /// <inheritdoc />
    public Image Decode(Configuration configuration, Stream stream, CancellationToken cancellationToken)
    {
        Guard.NotNull(stream, nameof(stream));
        Guard.IsTrue(stream.CanSeek, nameof(stream), "Stream must be seekable.");

        long startPosition = stream.Position;
        IImageInfo info = null;
        try
        {
            info = new JpegDecoder { IgnoreMetadata = true }.Identify(configuration, stream, cancellationToken);
        }
        catch (InvalidImageContentException)
        {
            // The decode below reads the same headers and reports the error.
        }

        stream.Position = startPosition;

        if (info?.Metadata.GetJpegMetadata().Lossless != true)
        {
            return this.Decode<Rgb24>(configuration, stream, cancellationToken);
        }

        return info.PixelType.BitsPerPixel switch
        {
            8 => this.Decode<L8>(configuration, stream, cancellationToken),
            16 => this.Decode<L16>(configuration, stream, cancellationToken),
            48 => this.Decode<Rgb48>(configuration, stream, cancellationToken),
            _ => this.Decode<Rgb24>(configuration, stream, cancellationToken),
        };
    }

    /// <inheritdoc/>
    public IImageInfo Identify(Configuration configuration, Stream stream, CancellationToken cancellationToken)
    {
        Guard.NotNull(stream, nameof(stream));

        using var decoder = new JpegDecoderCore(configuration, this);
        return decoder.Identify(configuration, stream, cancellationToken);
    }
}
