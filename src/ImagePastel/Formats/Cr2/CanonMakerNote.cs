// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// The directory of a Canon MakerNote. Its values lie in the file, so it reads them from the stream.
/// </summary>
internal sealed class CanonMakerNote
{
    private const int MaxLength = 1 << 20;

    private const int IfdEntrySize = 12;

    private const ushort ShortType = 3;

    private const ushort UndefinedType = 7;

    private readonly byte[] bytes;

    private readonly Stream stream;

    private CanonMakerNote(byte[] bytes, Stream stream)
    {
        this.bytes = bytes;
        this.stream = stream;
    }

    /// <summary>
    /// Takes the MakerNote from the first directory of a CR2 file.
    /// </summary>
    /// <param name="firstDirectory">
    /// The first directory. The directory reader reads the Exif sub-directory, which holds the MakerNote, into
    /// its parent's values.
    /// </param>
    /// <param name="stream">The stream of the file, which holds the values the MakerNote's entries point to.</param>
    /// <returns>The MakerNote.</returns>
    /// <exception cref="InvalidImageContentException">The file has no MakerNote, or it is longer than 1 MiB.</exception>
    public static CanonMakerNote Read(ExifProfile firstDirectory, Stream stream)
    {
        byte[] makerNote = firstDirectory.GetValue(ExifTag.MakerNote)?.Value;
        if (makerNote is null || makerNote.Length > MaxLength)
        {
            throw new InvalidImageContentException("CR2 file has no Canon MakerNote of at most 1 MiB.");
        }

        return new CanonMakerNote(makerNote, stream);
    }

    /// <summary>
    /// Reads the first values of a tag of 16-bit integers, which may be stored as UNDEFINED bytes.
    /// </summary>
    /// <remarks>
    /// The Canon MakerNote is a TIFF directory with no header of its own. A value longer than four bytes
    /// lies at an offset from the start of the file: every sample's SensorInfo and ColorData, read there,
    /// match what ExifTool reports for it.
    /// </remarks>
    /// <param name="tag">The tag.</param>
    /// <param name="destination">Takes the values. A tag with fewer values leaves the rest as it was.</param>
    /// <param name="count">The number of values the tag holds, which may be more than the destination takes.</param>
    /// <returns>False when the MakerNote has no such tag or the tag is of another type.</returns>
    /// <exception cref="InvalidImageContentException">The tag's values do not lie inside the file.</exception>
    public bool TryReadShorts(ushort tag, Span<ushort> destination, out int count)
    {
        ReadOnlySpan<byte> note = this.bytes;
        int entryCount = note.Length >= 2 ? BinaryPrimitives.ReadUInt16LittleEndian(note) : 0;
        entryCount = Math.Min(entryCount, (note.Length - 2) / IfdEntrySize);
        for (int i = 0; i < entryCount; i++)
        {
            ReadOnlySpan<byte> entry = note.Slice(2 + (i * IfdEntrySize), IfdEntrySize);
            if (BinaryPrimitives.ReadUInt16LittleEndian(entry) != tag)
            {
                continue;
            }

            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(entry.Slice(2));
            if (type is not (ShortType or UndefinedType))
            {
                break;
            }

            // The PowerShot G12 sample stores its ColorData as UNDEFINED, which counts bytes: ExifTool reads
            // it as 16-bit integers all the same, and the levels it reports lie at those places.
            uint total = BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(4));
            if (type == UndefinedType)
            {
                total /= sizeof(ushort);
            }

            count = (int)Math.Min(total, int.MaxValue);
            int take = (int)Math.Min(total, (uint)destination.Length);
            long length = (long)total * sizeof(ushort);
            Span<byte> values = stackalloc byte[take * sizeof(ushort)];
            if (length <= sizeof(uint))
            {
                entry.Slice(8, values.Length).CopyTo(values);
            }
            else
            {
                long offset = BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(8));
                if (offset + length > this.stream.Length)
                {
                    throw new InvalidImageContentException($"CR2 MakerNote tag {tag:X4} points outside the file.");
                }

                this.stream.Position = offset;
                if (this.stream.Read(values) != values.Length)
                {
                    throw new InvalidImageContentException($"CR2 MakerNote tag {tag:X4} points outside the file.");
                }
            }

            for (int v = 0; v < take; v++)
            {
                destination[v] = BinaryPrimitives.ReadUInt16LittleEndian(values.Slice(v * sizeof(ushort)));
            }

            return true;
        }

        count = 0;
        return false;
    }
}
