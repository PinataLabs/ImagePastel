// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Advanced;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// Image encoder for Windows cursors. It writes one entry with the size of the image, which can be at most 256x256.
/// The hotspot is <see cref="CurMetadata.Hotspot"/> of the image. Set <see cref="Sizes"/> to add resized entries.
/// </summary>
/// <remarks>
/// Only the first frame is written. To give each entry its own image, use <see cref="IconFile"/>.
/// </remarks>
public sealed class CurEncoder : IImageEncoder
{
    /// <summary>
    /// Gets or sets the sizes of the entries to add. Each is the image resized to exactly that size, so a size with
    /// another aspect ratio stretches it. Repeated sizes and the size of the image itself are written once. The hotspot is scaled too.
    /// </summary>
    public IEnumerable<Size> Sizes { get; set; }

    /// <summary>
    /// Gets or sets how the entries store their images. The default is null, which stores 256x256 entries as PNG
    /// and smaller ones as 32 bit BMP. BMP entries do not hold the color of fully transparent pixels, or metadata
    /// such as a color profile.
    /// </summary>
    public IconEntryEncoding? EntryEncoding { get; set; }

    /// <inheritdoc/>
    public void Encode<TPixel>(Image<TPixel> image, Stream stream)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(image, nameof(image));
        Guard.NotNull(stream, nameof(stream));

        using MemoryStream file = IconFileWriter.Write(image, isCursor: true, this.Sizes, this.EntryEncoding, default);
        file.CopyTo(stream);
    }

    /// <inheritdoc/>
    public async Task EncodeAsync<TPixel>(Image<TPixel> image, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(image, nameof(image));
        Guard.NotNull(stream, nameof(stream));

        using MemoryStream file = IconFileWriter.Write(image, isCursor: true, this.Sizes, this.EntryEncoding, cancellationToken);
        await file.CopyToAsync(stream, image.GetConfiguration().StreamProcessingBufferSize, cancellationToken).ConfigureAwait(false);
    }
}
