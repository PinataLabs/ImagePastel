// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace PinataLabs.ImagePastel.Formats;

/// <summary>
/// Collection of Image Formats to be used in <see cref="Configuration" /> class.
/// </summary>
public class ImageFormatManager
{
    /// <summary>
    /// Used for locking against as there is no ConcurrentSet type.
    /// <see href="https://github.com/dotnet/corefx/issues/6318"/>
    /// </summary>
    private static readonly object HashLock = new();

    /// <summary>
    /// The list of supported <see cref="IImageEncoder"/> keyed to mime types.
    /// </summary>
    private readonly ConcurrentDictionary<IImageFormat, IImageEncoder> mimeTypeEncoders = new();

    /// <summary>
    /// The list of supported <see cref="IImageEncoder"/> keyed to mime types.
    /// </summary>
    private readonly ConcurrentDictionary<IImageFormat, IImageDecoder> mimeTypeDecoders = new();

    /// <summary>
    /// The list of supported <see cref="IImageFormat"/>s.
    /// </summary>
    private readonly HashSet<IImageFormat> imageFormats = new();

    /// <summary>
    /// The supported <see cref="IImageFormatDetector"/>s in registration order. The array is replaced, never
    /// modified, so readers can enumerate it without a lock.
    /// </summary>
    private IImageFormatDetector[] imageFormatDetectors = Array.Empty<IImageFormatDetector>();

    /// <summary>
    /// Guards writes to <see cref="imageFormatDetectors"/> and <see cref="MaxHeaderSize"/>.
    /// </summary>
    private readonly object detectorLock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageFormatManager" /> class.
    /// </summary>
    public ImageFormatManager()
    {
    }

    /// <summary>
    /// Gets the maximum header size of all the formats.
    /// </summary>
    internal int MaxHeaderSize { get; private set; }

    /// <summary>
    /// Gets the currently registered <see cref="IImageFormat"/>s.
    /// </summary>
    public IEnumerable<IImageFormat> ImageFormats => this.imageFormats;

    /// <summary>
    /// Gets the currently registered <see cref="IImageFormatDetector"/>s in precedence order: when several
    /// detectors know a header, the first one wins.
    /// </summary>
    internal IReadOnlyList<IImageFormatDetector> FormatDetectors => Volatile.Read(ref this.imageFormatDetectors);

    /// <summary>
    /// Gets the currently registered <see cref="IImageDecoder"/>s.
    /// </summary>
    internal IEnumerable<KeyValuePair<IImageFormat, IImageDecoder>> ImageDecoders => this.mimeTypeDecoders;

    /// <summary>
    /// Gets the currently registered <see cref="IImageEncoder"/>s.
    /// </summary>
    internal IEnumerable<KeyValuePair<IImageFormat, IImageEncoder>> ImageEncoders => this.mimeTypeEncoders;

    /// <summary>
    /// Registers a new format provider.
    /// </summary>
    /// <param name="format">The format to register as a known format.</param>
    public void AddImageFormat(IImageFormat format)
    {
        Guard.NotNull(format, nameof(format));
        Guard.NotNull(format.MimeTypes, nameof(format.MimeTypes));
        Guard.NotNull(format.FileExtensions, nameof(format.FileExtensions));

        lock (HashLock)
        {
            if (!this.imageFormats.Contains(format))
            {
                this.imageFormats.Add(format);
            }
        }
    }

    /// <summary>
    /// For the specified file extensions type find the e <see cref="IImageFormat"/>.
    /// </summary>
    /// <param name="extension">The extension to discover</param>
    /// <returns>The <see cref="IImageFormat"/> if found otherwise null</returns>
    public IImageFormat FindFormatByFileExtension(string extension)
    {
        Guard.NotNullOrWhiteSpace(extension, nameof(extension));

        if (extension[0] == '.')
        {
            extension = extension.Substring(1);
        }

        return this.imageFormats.FirstOrDefault(x => x.FileExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// For the specified mime type find the <see cref="IImageFormat"/>.
    /// </summary>
    /// <param name="mimeType">The mime-type to discover</param>
    /// <returns>The <see cref="IImageFormat"/> if found; otherwise null</returns>
    public IImageFormat FindFormatByMimeType(string mimeType)
        => this.imageFormats.FirstOrDefault(x => x.MimeTypes.Contains(mimeType, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Sets a specific image encoder as the encoder for a specific image format.
    /// </summary>
    /// <param name="imageFormat">The image format to register the encoder for.</param>
    /// <param name="encoder">The encoder to use,</param>
    public void SetEncoder(IImageFormat imageFormat, IImageEncoder encoder)
    {
        Guard.NotNull(imageFormat, nameof(imageFormat));
        Guard.NotNull(encoder, nameof(encoder));
        this.AddImageFormat(imageFormat);
        this.mimeTypeEncoders.AddOrUpdate(imageFormat, encoder, (s, e) => encoder);
    }

    /// <summary>
    /// Sets a specific image decoder as the decoder for a specific image format.
    /// </summary>
    /// <param name="imageFormat">The image format to register the encoder for.</param>
    /// <param name="decoder">The decoder to use,</param>
    public void SetDecoder(IImageFormat imageFormat, IImageDecoder decoder)
    {
        Guard.NotNull(imageFormat, nameof(imageFormat));
        Guard.NotNull(decoder, nameof(decoder));
        this.AddImageFormat(imageFormat);
        this.mimeTypeDecoders.AddOrUpdate(imageFormat, decoder, (s, e) => decoder);
    }

    /// <summary>
    /// Removes all the registered image format detectors.
    /// </summary>
    public void ClearImageFormatDetectors()
    {
        lock (this.detectorLock)
        {
            this.imageFormatDetectors = Array.Empty<IImageFormatDetector>();
        }
    }

    /// <summary>
    /// Adds a new detector for detecting mime types. Detectors are tried in registration order and the first
    /// one that knows a header wins.
    /// </summary>
    /// <param name="detector">The detector to add</param>
    public void AddImageFormatDetector(IImageFormatDetector detector)
    {
        Guard.NotNull(detector, nameof(detector));
        this.InsertDetector(detector, null);
    }

    /// <summary>
    /// Adds a detector that takes precedence over the first already registered detector of type
    /// <typeparamref name="TDetector"/>. If there is none, the detector is appended like
    /// <see cref="AddImageFormatDetector"/> does.
    /// </summary>
    /// <typeparam name="TDetector">The type of the detector to precede.</typeparam>
    /// <param name="detector">The detector to add</param>
    internal void AddImageFormatDetectorBefore<TDetector>(IImageFormatDetector detector)
        where TDetector : IImageFormatDetector
    {
        Guard.NotNull(detector, nameof(detector));
        this.InsertDetector(detector, typeof(TDetector));
    }

    private void InsertDetector(IImageFormatDetector detector, Type before)
    {
        lock (this.detectorLock)
        {
            IImageFormatDetector[] current = this.imageFormatDetectors;
            int index = current.Length;
            if (before != null)
            {
                for (int i = 0; i < current.Length; i++)
                {
                    if (before.IsInstanceOfType(current[i]))
                    {
                        index = i;
                        break;
                    }
                }
            }

            var updated = new IImageFormatDetector[current.Length + 1];
            Array.Copy(current, 0, updated, 0, index);
            updated[index] = detector;
            Array.Copy(current, index, updated, index + 1, current.Length - index);

            this.imageFormatDetectors = updated;
            this.SetMaxHeaderSize();
        }
    }

    /// <summary>
    /// For the specified mime type find the decoder.
    /// </summary>
    /// <param name="format">The format to discover</param>
    /// <returns>The <see cref="IImageDecoder"/> if found otherwise null</returns>
    public IImageDecoder FindDecoder(IImageFormat format)
    {
        Guard.NotNull(format, nameof(format));

        return this.mimeTypeDecoders.TryGetValue(format, out IImageDecoder decoder)
            ? decoder
            : null;
    }

    /// <summary>
    /// For the specified mime type find the encoder.
    /// </summary>
    /// <param name="format">The format to discover</param>
    /// <returns>The <see cref="IImageEncoder"/> if found otherwise null</returns>
    public IImageEncoder FindEncoder(IImageFormat format)
    {
        Guard.NotNull(format, nameof(format));

        return this.mimeTypeEncoders.TryGetValue(format, out IImageEncoder encoder)
            ? encoder
            : null;
    }

    /// <summary>
    /// Sets the max header size.
    /// </summary>
    private void SetMaxHeaderSize() => this.MaxHeaderSize = this.imageFormatDetectors.Max(x => x.HeaderSize);
}
