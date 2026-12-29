// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;

namespace PinataLabs.ImagePastel.Formats.Canon;

/// <summary>
/// The directory of a Canon MakerNote. Its longer values lie outside the directory, at offsets from the start of
/// the data that holds it: the whole file in CR2, a TIFF structure of its own in CR3.
/// </summary>
internal sealed class CanonMakerNote
{
    private const int MaxLength = 1 << 20;

    private const int IfdEntrySize = 12;

    private const int TiffHeaderSize = 8;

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
    /// <param name="firstDirectory">The first directory, as <see cref="DirectoryReader"/> reads it.</param>
    /// <param name="stream">The stream of the file, which holds the values the MakerNote's entries point to.</param>
    /// <returns>The MakerNote.</returns>
    /// <exception cref="InvalidImageContentException">The file has no MakerNote, or it is longer than 1 MiB.</exception>
    public static CanonMakerNote Read(ExifProfile firstDirectory, Stream stream)
    {
        byte[] makerNote = DirectoryReader.GetMakerNote(firstDirectory);
        if (makerNote is null || makerNote.Length > MaxLength)
        {
            throw new InvalidImageContentException("CR2 file has no Canon MakerNote of at most 1 MiB.");
        }

        return new CanonMakerNote(makerNote, stream);
    }

    /// <summary>
    /// Takes the MakerNote from a TIFF structure of its own, as a CR3 file stores it in its CMT3 box. Offsets
    /// count from the start of that structure (the CR3 samples, which are all little-endian).
    /// </summary>
    /// <param name="block">The TIFF structure.</param>
    /// <returns>The MakerNote.</returns>
    /// <exception cref="InvalidImageContentException">
    /// The block is longer than 1 MiB, is not a little-endian TIFF structure, or its directory lies outside it.
    /// </exception>
    public static CanonMakerNote ReadTiffBlock(byte[] block)
    {
        ReadOnlySpan<byte> bytes = block;
        if (bytes.Length is < TiffHeaderSize or > MaxLength
            || bytes[0] != (byte)'I' || bytes[1] != (byte)'I' || BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(2)) != 42)
        {
            throw new InvalidImageContentException("Canon MakerNote block is not a little-endian TIFF structure of at most 1 MiB.");
        }

        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4));
        if (offset < TiffHeaderSize || offset > bytes.Length - sizeof(ushort))
        {
            throw new InvalidImageContentException("Canon MakerNote directory lies outside its TIFF structure.");
        }

        return new CanonMakerNote(bytes.Slice((int)offset).ToArray(), new MemoryStream(block, false));
    }

    /// <summary>
    /// Reads the first values of a tag of 16-bit integers, which may be stored as UNDEFINED bytes.
    /// </summary>
    /// <remarks>
    /// The Canon MakerNote is a TIFF directory with no header of its own. A value longer than four bytes
    /// lies at an offset from the start of the file in CR2: every CR2 sample's SensorInfo and ColorData, read there,
    /// match what ExifTool reports for it.
    /// </remarks>
    /// <param name="tag">The tag.</param>
    /// <param name="destination">Takes the values. A tag with fewer values leaves the rest as it was.</param>
    /// <param name="count">The number of values the tag holds, which may be more than the destination takes.</param>
    /// <returns>False when the MakerNote has no such tag or the tag is of another type.</returns>
    /// <exception cref="InvalidImageContentException">The tag's values do not lie inside the data that holds the MakerNote.</exception>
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
                    throw new InvalidImageContentException($"Canon MakerNote tag {tag:X4} points outside its data.");
                }

                this.stream.Position = offset;
                if (this.stream.Read(values) != values.Length)
                {
                    throw new InvalidImageContentException($"Canon MakerNote tag {tag:X4} points outside its data.");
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
