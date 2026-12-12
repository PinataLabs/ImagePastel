// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Image decoder for Canon CR2 files.
/// </summary>
internal sealed class Cr2Decoder : IImageDecoder, IImageInfoDetector
{
    /// <summary>
    /// Gets or sets what the decoder returns.
    /// </summary>
    public Cr2DecodeTarget Target { get; set; } = Cr2DecodeTarget.RawMosaic;

    /// <inheritdoc/>
    /// <remarks>
    /// A sensor of more than 2^28 photosites throws <see cref="InvalidMemoryOperationException"/>.
    /// </remarks>
    public Image<TPixel> Decode<TPixel>(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(stream, nameof(stream));

        // The limit stays InvalidMemoryOperationException because this bypasses ImageDecoderUtilities, which
        // would turn it into an InvalidImageContentException.
        var decoder = new Cr2DecoderCore(configuration);
        BufferedReadStream bufferedReadStream = stream as BufferedReadStream ?? new BufferedReadStream(decoder.Configuration, stream);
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

    /// <inheritdoc/>
    public Image Decode(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        => this.Decode<L16>(configuration, stream, cancellationToken);

    /// <inheritdoc/>
    public IImageInfo Identify(Configuration configuration, Stream stream, CancellationToken cancellationToken)
    {
        Guard.NotNull(stream, nameof(stream));

        var decoder = new Cr2DecoderCore(configuration);
        using var bufferedReadStream = new BufferedReadStream(decoder.Configuration, stream);
        return decoder.Identify(bufferedReadStream, cancellationToken);
    }
}
