// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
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
}
