// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// Image decoder for Windows icons and cursors. It returns the largest entry of the file. If several entries have
/// that size, it returns the one with the highest colour depth.
/// </summary>
/// <remarks>
/// Pixels that ask Windows to invert the screen become transparent. If the chosen entry is damaged, the decoder
/// throws. It does not return a smaller entry instead. Use <see cref="IconFile"/> to get every entry.
/// </remarks>
public sealed class IcoDecoder : IImageDecoder, IImageInfoDetector
{
    /// <summary>
    /// Gets or sets a value indicating whether the profiles and text that an entry holds are left out of the
    /// image's metadata. <see cref="IcoMetadata"/> and <see cref="CurMetadata"/> are filled either way.
    /// </summary>
    public bool IgnoreMetadata { get; set; }

    /// <inheritdoc/>
    public Image<TPixel> Decode<TPixel>(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(stream, nameof(stream));

        return new IcoDecoderCore(configuration, this.IgnoreMetadata).Decode<TPixel>(configuration, stream, cancellationToken);
    }

    /// <inheritdoc/>
    public Image Decode(Configuration configuration, Stream stream, CancellationToken cancellationToken)
        => this.Decode<Rgba32>(configuration, stream, cancellationToken);

    /// <inheritdoc/>
    public IImageInfo Identify(Configuration configuration, Stream stream, CancellationToken cancellationToken)
    {
        Guard.NotNull(stream, nameof(stream));

        return new IcoDecoderCore(configuration, this.IgnoreMetadata).Identify(configuration, stream, cancellationToken);
    }
}
