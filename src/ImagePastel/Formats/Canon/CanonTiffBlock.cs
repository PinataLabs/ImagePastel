// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;

namespace PinataLabs.ImagePastel.Formats.Canon;

/// <summary>
/// A TIFF structure of its own, as CR3 stores each block of Exif and MakerNote data. Its offsets count from its
/// own start, and it is little-endian (the CR3 samples).
/// </summary>
internal static class CanonTiffBlock
{
    public const int MaxLength = 1 << 20;

    private const int HeaderSize = 8;

    private const int EntrySize = 12;

    // Exif (CIPA DC-008) has five directories: IFD0, IFD1, Exif, GPS and Interoperability. A block of a CR3 sample
    // has one. Without a limit, pointers that chain through a block overflow the stack, and pointers to overlapping
    // directories take minutes to check.
    private const int MaxDirectories = 8;

    /// <summary>
    /// Checks that every offset in the structure's directory, and in the Exif and GPS directories it points to,
    /// stays inside the structure. The Exif readers skip what does not fit, which would hide a broken file.
    /// </summary>
    /// <param name="block">The TIFF structure.</param>
    /// <returns>The offset of the first directory.</returns>
    /// <exception cref="InvalidImageContentException">
    /// The block is longer than 1 MiB or is not a little-endian TIFF structure, a directory or a value does not
    /// lie inside it, two pointers name one directory, or there are more than 8 directories.
    /// </exception>
    public static int Check(ReadOnlySpan<byte> block)
    {
        if (block.Length is < HeaderSize or > MaxLength
            || block[0] != (byte)'I' || block[1] != (byte)'I' || BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(2)) != 42)
        {
            throw new InvalidImageContentException("Canon metadata block is not a little-endian TIFF structure of at most 1 MiB.");
        }

        uint first = BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(4));
        CheckDirectory(block, first, new HashSet<uint>());
        return (int)first;
    }

    private static void CheckDirectory(ReadOnlySpan<byte> block, uint offset, HashSet<uint> seen)
    {
        if (seen.Count == MaxDirectories)
        {
            throw new InvalidImageContentException($"Canon metadata has more than {MaxDirectories} directories in one TIFF structure.");
        }

        if (offset < HeaderSize || offset > block.Length - sizeof(ushort) || !seen.Add(offset))
        {
            throw new InvalidImageContentException("Canon metadata directory lies outside its TIFF structure or is read twice.");
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(block.Slice((int)offset));
        if (count * EntrySize > block.Length - (int)offset - sizeof(ushort))
        {
            throw new InvalidImageContentException("Canon metadata directory has more entries than its TIFF structure holds.");
        }

        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> entry = block.Slice((int)offset + sizeof(ushort) + (i * EntrySize), EntrySize);
            ushort tag = BinaryPrimitives.ReadUInt16LittleEndian(entry);
            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(entry.Slice(2));

            // The Exif readers skip a type they do not know, so it has no values to check.
            ExifDataType dataType = EnumUtils.Parse(type, ExifDataType.Unknown);
            ulong size = dataType == ExifDataType.Unknown ? 0 : (ulong)BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(4)) * ExifDataTypes.GetSize(dataType);
            uint value = BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(8));
            if (size > sizeof(uint) && value + size > (ulong)block.Length)
            {
                throw new InvalidImageContentException($"Canon metadata tag {tag:X4} points outside its TIFF structure.");
            }

            if ((ExifTagValue)tag is ExifTagValue.SubIFDOffset or ExifTagValue.GPSIFDOffset or ExifTagValue.InteroperabilityIFD)
            {
                CheckDirectory(block, value, seen);
            }
        }
    }
}
