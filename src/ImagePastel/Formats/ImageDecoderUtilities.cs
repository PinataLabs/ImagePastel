// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats;

internal static class ImageDecoderUtilities
{
    public static IImageInfo Identify(
        this IImageDecoderInternals decoder,
        Configuration configuration,
        Stream stream,
        CancellationToken cancellationToken)
    {
        try
        {
            return decoder.IdentifyKeepingMemoryLimitException(configuration, stream, cancellationToken);
        }
        catch (InvalidMemoryOperationException ex)
        {
            throw new InvalidImageContentException(decoder.Dimensions, ex);
        }
    }

    /// <summary>
    /// Identifies as <see cref="Identify"/> does, but lets <see cref="InvalidMemoryOperationException"/> reach
    /// the caller, for a decoder that documents it as the error for an image too large to decode.
    /// </summary>
    /// <param name="decoder">The decoder.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="stream">The stream.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The image information.</returns>
    public static IImageInfo IdentifyKeepingMemoryLimitException(
        this IImageDecoderInternals decoder,
        Configuration configuration,
        Stream stream,
        CancellationToken cancellationToken)
    {
        using var bufferedReadStream = new BufferedReadStream(configuration, stream);
        IImageInfo info = decoder.Identify(bufferedReadStream, cancellationToken);
        SetXmpFromExif(info.Metadata);
        return info;
    }

    public static Image<TPixel> Decode<TPixel>(
        this IImageDecoderInternals decoder,
        Configuration configuration,
        Stream stream,
        CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
        => decoder.Decode<TPixel>(configuration, stream, DefaultLargeImageExceptionFactory, cancellationToken);

    public static Image<TPixel> Decode<TPixel>(
        this IImageDecoderInternals decoder,
        Configuration configuration,
        Stream stream,
        Func<InvalidMemoryOperationException, Size, InvalidImageContentException> largeImageExceptionFactory,
        CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        try
        {
            return decoder.DecodeKeepingMemoryLimitException<TPixel>(configuration, stream, cancellationToken);
        }
        catch (InvalidMemoryOperationException ex)
        {
            throw largeImageExceptionFactory(ex, decoder.Dimensions);
        }
    }

    /// <summary>
    /// Decodes as <see cref="Decode{TPixel}(IImageDecoderInternals, Configuration, Stream, CancellationToken)"/>
    /// does, but lets <see cref="InvalidMemoryOperationException"/> reach the caller, for a decoder that
    /// documents it as the error for an image too large to decode.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="decoder">The decoder.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="stream">The stream.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The decoded image.</returns>
    public static Image<TPixel> DecodeKeepingMemoryLimitException<TPixel>(
        this IImageDecoderInternals decoder,
        Configuration configuration,
        Stream stream,
        CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        // Test may pass a BufferedReadStream in order to monitor EOF hits, if so, use the existing instance.
        BufferedReadStream bufferedReadStream = stream as BufferedReadStream ?? new BufferedReadStream(configuration, stream);

        try
        {
            Image<TPixel> image = decoder.Decode<TPixel>(bufferedReadStream, cancellationToken);
            SetXmpFromExif(image.Metadata);
            return image;
        }
        finally
        {
            if (bufferedReadStream != stream)
            {
                bufferedReadStream.Dispose();
            }
        }
    }

    /// <summary>
    /// Exposes XMP that a file stores in its Exif, in tag 0x02BC, as the XMP of the image. Encoders do not write the tag.
    /// XMP that the decoder found in the normal place of the format is kept.
    /// </summary>
    /// <param name="metadata">The metadata of a decoded image, with everything the file holds.</param>
    public static void SetXmpFromExif(ImageMetadata metadata)
    {
        if (metadata.XmpProfile is null && metadata.ExifProfile?.GetXmp() is { } xmp)
        {
            metadata.XmpProfile = new XmpProfile(xmp);
        }
    }

    private static InvalidImageContentException DefaultLargeImageExceptionFactory(
        InvalidMemoryOperationException memoryOperationException,
        Size dimensions) =>
        new(dimensions, memoryOperationException);
}
