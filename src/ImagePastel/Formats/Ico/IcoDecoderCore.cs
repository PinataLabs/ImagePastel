// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Bmp;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// Reads the directory of an icon or cursor file, and decodes its best entry or all entries with the BMP or PNG decoder.
/// </summary>
internal sealed class IcoDecoderCore : IImageDecoderInternals
{
    /// <summary>
    /// The bytes of a PNG file up to and including the colour type: the signature, the length and type of the
    /// IHDR chunk, the size, the bit depth and the colour type.
    /// </summary>
    private const int PngPeekSize = 26;

    /// <summary>
    /// The bytes of a bitmap header up to and including the bits per pixel.
    /// </summary>
    private const int BmpPeekSize = 16;

    private readonly bool ignoreMetadata;

    private IImageDecoderInternals entryDecoder;

    public IcoDecoderCore(Configuration configuration, bool ignoreMetadata)
    {
        this.Configuration = configuration;
        this.ignoreMetadata = ignoreMetadata;
    }

    private static ReadOnlySpan<byte> PngSignature => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    /// <inheritdoc/>
    public Configuration Configuration { get; }

    /// <inheritdoc/>
    public Size Dimensions => this.entryDecoder?.Dimensions ?? default;

    /// <inheritdoc/>
    public Image<TPixel> Decode<TPixel>(BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        IconDirectoryEntry entry = this.OpenBestEntry(stream, out ushort fileType, cancellationToken);
        return this.DecodeOpenEntry<TPixel>(stream, fileType, entry, cancellationToken);
    }

    /// <summary>
    /// Decodes every entry, in the order of the directory.
    /// </summary>
    /// <param name="stream">The stream, at the start of the file.</param>
    /// <param name="format">The format of the file: icon or cursor.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The entries.</returns>
    public List<IconEntry> DecodeAll(BufferedReadStream stream, out IImageFormat format, CancellationToken cancellationToken)
    {
        long fileStart = stream.Position;
        IconDirectoryEntry[] directory = this.ReadDirectory(stream, fileStart, out ushort fileType, cancellationToken);
        VerifyTotalLength(directory, stream.Length - fileStart);
        format = fileType == IcoConstants.CursorFileType ? CurFormat.Instance : IcoFormat.Instance;

        var entries = new List<IconEntry>();
        try
        {
            foreach (IconDirectoryEntry entry in directory)
            {
                cancellationToken.ThrowIfCancellationRequested();
                this.OpenEntry(stream, fileStart, entry);
                Image<Rgba32> image = this.DecodeOpenEntry<Rgba32>(stream, fileType, entry, cancellationToken);
                entries.Add(new IconEntry(image, entry.Hotspot));
            }
        }
        catch
        {
            foreach (IconEntry entry in entries)
            {
                entry.Image.Dispose();
            }

            throw;
        }

        return entries;
    }

    /// <inheritdoc/>
    public IImageInfo Identify(BufferedReadStream stream, CancellationToken cancellationToken)
    {
        IconDirectoryEntry entry = this.OpenBestEntry(stream, out ushort fileType, cancellationToken);
        using BufferedReadStream pngStream = this.CopyPngEntry(stream, entry);
        IImageInfo info = this.entryDecoder.Identify(pngStream ?? stream, cancellationToken);
        SetMetadata(info.Metadata, fileType, entry);
        return info;
    }

    /// <summary>
    /// Rejects entries that share data. Without this check, a small file could repeat one large image up to 65,535
    /// times and fill the memory.
    /// </summary>
    private static void VerifyTotalLength(IconDirectoryEntry[] directory, long fileLength)
    {
        long total = IcoConstants.FileHeaderSize + ((long)directory.Length * IcoConstants.DirectoryRecordSize);
        foreach (IconDirectoryEntry entry in directory)
        {
            total += entry.Length;
        }

        if (total > fileLength)
        {
            throw new InvalidImageContentException($"The {directory.Length} icon entries need {total} bytes, but the file has {fileLength}.");
        }
    }

    private static void SetMetadata(ImageMetadata metadata, ushort fileType, in IconDirectoryEntry entry)
    {
        if (fileType == IcoConstants.CursorFileType)
        {
            CurMetadata curMetadata = metadata.GetCurMetadata();
            curMetadata.Encoding = entry.Encoding;
            curMetadata.Hotspot = entry.Hotspot;
        }
        else
        {
            metadata.GetIcoMetadata().Encoding = entry.Encoding;
        }
    }

    /// <summary>
    /// Chooses the best entry, creates its decoder and moves the stream to its image.
    /// </summary>
    private IconDirectoryEntry OpenBestEntry(BufferedReadStream stream, out ushort fileType, CancellationToken cancellationToken)
    {
        long fileStart = stream.Position;
        IconDirectoryEntry[] directory = this.ReadDirectory(stream, fileStart, out fileType, cancellationToken);
        IconDirectoryEntry best = directory[0];
        foreach (IconDirectoryEntry entry in directory)
        {
            if (entry.IsBetterThan(best))
            {
                best = entry;
            }
        }

        this.OpenEntry(stream, fileStart, best);
        return best;
    }

    /// <summary>
    /// Creates the decoder of an entry and moves the stream to its image.
    /// </summary>
    private void OpenEntry(BufferedReadStream stream, long fileStart, in IconDirectoryEntry entry)
    {
        long position = fileStart + entry.Offset;
        long end = position + entry.Length;
        if (end > stream.Length)
        {
            throw new InvalidImageContentException(
                $"The icon entry at offset {entry.Offset} with length {entry.Length} does not fit in the file.");
        }

        // The BMP decoder holds stream positions as int.
        if (end > int.MaxValue)
        {
            throw new NotSupportedException("Icon entries that end after the first 2 GB of the stream are not supported.");
        }

        this.entryDecoder = entry.Encoding == IconEntryEncoding.Png
            ? new PngDecoderCore(this.Configuration, new PngDecoder { IgnoreMetadata = this.ignoreMetadata })
            : new BmpDecoderCore(this.Configuration, new BmpDecoder { IgnoreMetadata = this.ignoreMetadata }, (int)entry.Length);

        stream.Position = position;
    }

    private Image<TPixel> DecodeOpenEntry<TPixel>(
        BufferedReadStream stream,
        ushort fileType,
        in IconDirectoryEntry entry,
        CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using BufferedReadStream pngStream = this.CopyPngEntry(stream, entry);
        Image<TPixel> image = this.entryDecoder.Decode<TPixel>(pngStream ?? stream, cancellationToken);
        SetMetadata(image.Metadata, fileType, entry);

        // IconFile does not decode through ImageDecoderUtilities.
        ImageDecoderUtilities.SetXmpFromExif(image.Metadata);
        return image;
    }

    /// <summary>
    /// Copies the bytes of an open PNG entry to a stream of its own. The PNG decoder reads to the end of its stream,
    /// so it would read the data of other entries after an entry without an end chunk.
    /// </summary>
    /// <returns>The stream, or null for a BMP entry, whose decoder knows the length.</returns>
    private BufferedReadStream CopyPngEntry(BufferedReadStream stream, in IconDirectoryEntry entry)
    {
        if (entry.Encoding != IconEntryEncoding.Png)
        {
            return null;
        }

        byte[] data = new byte[entry.Length];
        stream.Read(data, 0, data.Length);
        return new BufferedReadStream(this.Configuration, new MemoryStream(data));
    }

    /// <summary>
    /// Reads the directory, which has at least one entry.
    /// </summary>
    private IconDirectoryEntry[] ReadDirectory(
        BufferedReadStream stream,
        long fileStart,
        out ushort fileType,
        CancellationToken cancellationToken)
    {
        Span<byte> header = stackalloc byte[IcoConstants.FileHeaderSize];
        if (stream.RemainingBytes < header.Length)
        {
            throw new InvalidImageContentException("The file is too short for an icon header.");
        }

        stream.Read(header);
        fileType = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(2));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(4));
        if (BinaryPrimitives.ReadUInt16LittleEndian(header) != 0
            || fileType is not (IcoConstants.IconFileType or IcoConstants.CursorFileType)
            || count == 0)
        {
            throw new InvalidImageContentException("The file does not have a valid icon or cursor header.");
        }

        int directoryLength = count * IcoConstants.DirectoryRecordSize;
        if (stream.RemainingBytes < directoryLength)
        {
            throw new InvalidImageContentException($"The file is too short for a directory of {count} icon entries.");
        }

        using IMemoryOwner<byte> directory = this.Configuration.MemoryAllocator.Allocate<byte>(directoryLength);
        Span<byte> records = directory.GetSpan();
        stream.Read(records);

        var entries = new IconDirectoryEntry[count];
        for (int i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            entries[i] = ReadEntry(stream, fileStart, fileType, records.Slice(i * IcoConstants.DirectoryRecordSize));
        }

        return entries;
    }

    private static IconDirectoryEntry ReadEntry(BufferedReadStream stream, long fileStart, ushort fileType, ReadOnlySpan<byte> record)
    {
        // A size of 0 means 256. A cursor has its hotspot in place of the colour planes and the bits per pixel.
        var size = new Size(record[0] == 0 ? 256 : record[0], record[1] == 0 ? 256 : record[1]);
        ushort planesOrHotspotX = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(4));
        ushort bitsPerPixelOrHotspotY = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(6));
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(8));
        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(12));

        bool isCursor = fileType == IcoConstants.CursorFileType;
        Point hotspot = isCursor ? new Point(planesOrHotspotX, bitsPerPixelOrHotspotY) : default;
        int bitsPerPixel = isCursor ? 0 : bitsPerPixelOrHotspotY;
        IconEntryEncoding encoding = IconEntryEncoding.Bmp;

        long position = fileStart + offset;
        Span<byte> buffer = stackalloc byte[PngPeekSize];
        long available = Math.Min(PngPeekSize, Math.Min(length, stream.Length - position));
        if (available >= BmpPeekSize)
        {
            buffer = buffer.Slice(0, (int)available);
            stream.Position = position;
            stream.Read(buffer);

            if (buffer.StartsWith(PngSignature))
            {
                encoding = IconEntryEncoding.Png;
                if (available == PngPeekSize)
                {
                    UseImageHeader(
                        BinaryPrimitives.ReadInt32BigEndian(buffer.Slice(16)),
                        BinaryPrimitives.ReadInt32BigEndian(buffer.Slice(20)),
                        buffer[24] * GetPngChannelCount(buffer[25]),
                        ref size,
                        ref bitsPerPixel);
                }
            }
            else if (BinaryPrimitives.ReadInt32LittleEndian(buffer) >= BmpInfoHeader.SizeV3)
            {
                // The height counts the mask too. It is negative if the first row is the top one.
                UseImageHeader(
                    BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(4)),
                    Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(8)) / 2),
                    BinaryPrimitives.ReadUInt16LittleEndian(buffer.Slice(14)),
                    ref size,
                    ref bitsPerPixel);
            }
        }

        return new IconDirectoryEntry(size, bitsPerPixel, encoding, hotspot, offset, length);
    }

    /// <summary>
    /// Replaces the values of the directory with those of the image itself, which decoding uses. An image header
    /// with an impossible size is ignored.
    /// </summary>
    private static void UseImageHeader(int width, int height, int imageBitsPerPixel, ref Size size, ref int bitsPerPixel)
    {
        if (width > 0 && height > 0)
        {
            size = new Size(width, height);
            bitsPerPixel = imageBitsPerPixel;
        }
    }

    private static int GetPngChannelCount(byte colorType) => (PngColorType)colorType switch
    {
        PngColorType.Rgb => 3,
        PngColorType.GrayscaleWithAlpha => 2,
        PngColorType.RgbWithAlpha => 4,
        _ => 1
    };
}
