// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Advanced;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// A Windows icon or cursor file with all its images. <see cref="Image.Load(Stream)"/> returns only the largest one.
/// </summary>
/// <remarks>
/// Loading decodes every entry as <see cref="IcoDecoder"/> does. It throws if any entry is damaged, or if the lengths
/// of the entries add up to more than the file holds, which happens when entries share data.
/// </remarks>
public sealed class IconFile : IDisposable
{
    private readonly List<IconEntry> entries;

    /// <summary>
    /// Initializes a new instance of the <see cref="IconFile"/> class without entries.
    /// </summary>
    /// <param name="format">The format of the file: <see cref="IcoFormat"/> or <see cref="CurFormat"/>.</param>
    /// <exception cref="ArgumentException">The format is another one.</exception>
    public IconFile(IImageFormat format)
        : this(format, new List<IconEntry>())
    {
        Guard.NotNull(format, nameof(format));
        if (format is not (IcoFormat or CurFormat))
        {
            throw new ArgumentException("The format must be the icon or cursor format.", nameof(format));
        }
    }

    private IconFile(IImageFormat format, List<IconEntry> entries)
    {
        this.Format = format;
        this.entries = entries;
    }

    /// <summary>
    /// Gets the format of the file: <see cref="IcoFormat"/> or <see cref="CurFormat"/>.
    /// </summary>
    public IImageFormat Format { get; }

    /// <summary>
    /// Gets the entries, in the order of the file.
    /// </summary>
    public IReadOnlyList<IconEntry> Entries => this.entries;

    /// <summary>
    /// Loads an icon or cursor file.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The <see cref="IconFile"/>.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="InvalidImageContentException">The file is not an icon or cursor, or it is damaged.</exception>
    /// <exception cref="NotSupportedException">An entry uses a feature that is not supported.</exception>
    public static IconFile Load(string path) => Load(Configuration.Default, path);

    /// <summary>
    /// Loads an icon or cursor file.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="path">The path of the file.</param>
    /// <returns>The <see cref="IconFile"/>.</returns>
    /// <exception cref="ArgumentNullException">The configuration or the path is null.</exception>
    /// <exception cref="InvalidImageContentException">The file is not an icon or cursor, or it is damaged.</exception>
    /// <exception cref="NotSupportedException">An entry uses a feature that is not supported.</exception>
    public static IconFile Load(Configuration configuration, string path)
    {
        Guard.NotNull(configuration, nameof(configuration));
        Guard.NotNull(path, nameof(path));

        using Stream stream = configuration.FileSystem.OpenRead(path);
        return Load(configuration, stream);
    }

    /// <summary>
    /// Loads an icon or cursor file from a stream.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <returns>The <see cref="IconFile"/>.</returns>
    /// <exception cref="ArgumentNullException">The stream is null.</exception>
    /// <exception cref="InvalidImageContentException">The file is not an icon or cursor, or it is damaged.</exception>
    /// <exception cref="NotSupportedException">The stream is not readable, or an entry uses a feature that is not supported.</exception>
    public static IconFile Load(Stream stream) => Load(Configuration.Default, stream);

    /// <summary>
    /// Loads an icon or cursor file from a stream.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="stream">The stream.</param>
    /// <returns>The <see cref="IconFile"/>.</returns>
    /// <exception cref="ArgumentNullException">The configuration or the stream is null.</exception>
    /// <exception cref="InvalidImageContentException">The file is not an icon or cursor, or it is damaged.</exception>
    /// <exception cref="NotSupportedException">The stream is not readable, or an entry uses a feature that is not supported.</exception>
    public static IconFile Load(Configuration configuration, Stream stream)
        => Image.WithSeekableStream(configuration, stream, s => Decode(configuration, s, default));

    /// <summary>
    /// Loads an icon or cursor file.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task with the <see cref="IconFile"/>.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="InvalidImageContentException">The file is not an icon or cursor, or it is damaged.</exception>
    /// <exception cref="NotSupportedException">An entry uses a feature that is not supported.</exception>
    public static Task<IconFile> LoadAsync(string path, CancellationToken cancellationToken = default)
        => LoadAsync(Configuration.Default, path, cancellationToken);

    /// <summary>
    /// Loads an icon or cursor file.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="path">The path of the file.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task with the <see cref="IconFile"/>.</returns>
    /// <exception cref="ArgumentNullException">The configuration or the path is null.</exception>
    /// <exception cref="InvalidImageContentException">The file is not an icon or cursor, or it is damaged.</exception>
    /// <exception cref="NotSupportedException">An entry uses a feature that is not supported.</exception>
    public static async Task<IconFile> LoadAsync(Configuration configuration, string path, CancellationToken cancellationToken = default)
    {
        Guard.NotNull(configuration, nameof(configuration));
        Guard.NotNull(path, nameof(path));

        using Stream stream = configuration.FileSystem.OpenRead(path);
        return await LoadAsync(configuration, stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Loads an icon or cursor file from a stream.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task with the <see cref="IconFile"/>.</returns>
    /// <exception cref="ArgumentNullException">The stream is null.</exception>
    /// <exception cref="InvalidImageContentException">The file is not an icon or cursor, or it is damaged.</exception>
    /// <exception cref="NotSupportedException">The stream is not readable, or an entry uses a feature that is not supported.</exception>
    public static Task<IconFile> LoadAsync(Stream stream, CancellationToken cancellationToken = default)
        => LoadAsync(Configuration.Default, stream, cancellationToken);

    /// <summary>
    /// Loads an icon or cursor file from a stream.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="stream">The stream.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task with the <see cref="IconFile"/>.</returns>
    /// <exception cref="ArgumentNullException">The configuration or the stream is null.</exception>
    /// <exception cref="InvalidImageContentException">The file is not an icon or cursor, or it is damaged.</exception>
    /// <exception cref="NotSupportedException">The stream is not readable, or an entry uses a feature that is not supported.</exception>
    public static Task<IconFile> LoadAsync(Configuration configuration, Stream stream, CancellationToken cancellationToken = default)
        => Image.WithSeekableStreamAsync(configuration, stream, (s, token) => Decode(configuration, s, token), cancellationToken);

    /// <summary>
    /// Adds an entry after the others. The <see cref="IconFile"/> then owns the image and disposes it.
    /// </summary>
    /// <param name="image">The image. An image larger than 256x256 cannot be saved.</param>
    /// <param name="hotspot">
    /// The pixel that marks the click point of a cursor. The default is null, which uses <see cref="CurMetadata.Hotspot"/>
    /// of the image. An icon file does not store it.
    /// </param>
    /// <returns>The new entry.</returns>
    /// <exception cref="ArgumentNullException">The image is null.</exception>
    public IconEntry Add(Image image, Point? hotspot = null)
    {
        Guard.NotNull(image, nameof(image));

        var entry = new IconEntry(image, hotspot ?? image.Metadata.GetCurMetadata().Hotspot);
        this.entries.Add(entry);
        return entry;
    }

    /// <summary>
    /// Saves the file with all its entries, in their order. Of an image with several frames, only the first is saved.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="encoding">
    /// How the entries store their images. The default is null, which stores 256x256 entries as PNG and smaller ones
    /// as 32 bit BMP.
    /// </param>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="ImageFormatException">There are no entries, an image is larger than 256x256, or a hotspot does not fit in the file.</exception>
    public void Save(string path, IconEntryEncoding? encoding = null)
    {
        Guard.NotNull(path, nameof(path));

        using MemoryStream file = this.Write(encoding, default);
        using Stream stream = this.OpenWrite(path);
        file.CopyTo(stream);
    }

    /// <summary>
    /// Saves the file to a stream with all its entries, in their order. Of an image with several frames, only the
    /// first is saved.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="encoding">
    /// How the entries store their images. The default is null, which stores 256x256 entries as PNG and smaller ones
    /// as 32 bit BMP.
    /// </param>
    /// <exception cref="ArgumentNullException">The stream is null.</exception>
    /// <exception cref="ImageFormatException">There are no entries, an image is larger than 256x256, or a hotspot does not fit in the file.</exception>
    public void Save(Stream stream, IconEntryEncoding? encoding = null)
    {
        Guard.NotNull(stream, nameof(stream));

        using MemoryStream file = this.Write(encoding, default);
        file.CopyTo(stream);
    }

    /// <summary>
    /// Saves the file with all its entries, in their order. Of an image with several frames, only the first is saved.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="encoding">
    /// How the entries store their images. The default is null, which stores 256x256 entries as PNG and smaller ones
    /// as 32 bit BMP.
    /// </param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when the file is saved.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="ImageFormatException">There are no entries, an image is larger than 256x256, or a hotspot does not fit in the file.</exception>
    public async Task SaveAsync(string path, IconEntryEncoding? encoding = null, CancellationToken cancellationToken = default)
    {
        Guard.NotNull(path, nameof(path));

        using MemoryStream file = this.Write(encoding, cancellationToken);
        using Stream stream = this.OpenWrite(path);
        await file.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves the file to a stream with all its entries, in their order. Of an image with several frames, only the
    /// first is saved.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="encoding">
    /// How the entries store their images. The default is null, which stores 256x256 entries as PNG and smaller ones
    /// as 32 bit BMP.
    /// </param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when the file is saved.</returns>
    /// <exception cref="ArgumentNullException">The stream is null.</exception>
    /// <exception cref="ImageFormatException">There are no entries, an image is larger than 256x256, or a hotspot does not fit in the file.</exception>
    public async Task SaveAsync(Stream stream, IconEntryEncoding? encoding = null, CancellationToken cancellationToken = default)
    {
        Guard.NotNull(stream, nameof(stream));

        using MemoryStream file = this.Write(encoding, cancellationToken);
        await file.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Disposes the image of every entry.
    /// </summary>
    public void Dispose()
    {
        foreach (IconEntry entry in this.entries)
        {
            entry.Image.Dispose();
        }
    }

    private static IconFile Decode(Configuration configuration, Stream stream, CancellationToken cancellationToken)
    {
        var decoder = new IcoDecoderCore(configuration, ignoreMetadata: false);
        try
        {
            using var bufferedStream = new BufferedReadStream(configuration, stream);
            List<IconEntry> entries = decoder.DecodeAll(bufferedStream, out IImageFormat format, cancellationToken);
            return new IconFile(format, entries);
        }
        catch (InvalidMemoryOperationException ex)
        {
            throw new InvalidImageContentException(decoder.Dimensions, ex);
        }
    }

    private MemoryStream Write(IconEntryEncoding? encoding, CancellationToken cancellationToken)
        => IconFileWriter.Write(this.entries, this.Format is CurFormat, encoding, cancellationToken);

    // The entries are already written to memory, so there is at least one.
    private Stream OpenWrite(string path) => this.entries[0].Image.GetConfiguration().FileSystem.Create(path);
}
