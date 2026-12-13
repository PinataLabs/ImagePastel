// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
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
        return decoder.Identify(bufferedReadStream, cancellationToken);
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
            return decoder.Decode<TPixel>(bufferedReadStream, cancellationToken);
        }
        finally
        {
            if (bufferedReadStream != stream)
            {
                bufferedReadStream.Dispose();
            }
        }
    }

    private static InvalidImageContentException DefaultLargeImageExceptionFactory(
        InvalidMemoryOperationException memoryOperationException,
        Size dimensions) =>
        new(dimensions, memoryOperationException);
}
