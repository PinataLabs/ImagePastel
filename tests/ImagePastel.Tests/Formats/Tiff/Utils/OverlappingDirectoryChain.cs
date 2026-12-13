// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;

/// <summary>
/// Builds a little-endian TIFF or BigTIFF file whose chain of directories overlap: each starts one entry
/// after the one before, and its next-directory offset points at the next one. A reader that follows the
/// chain reads directoryCount * entriesPerDirectory entries from a file of about directoryCount +
/// entriesPerDirectory entries.
/// </summary>
internal static class OverlappingDirectoryChain
{
    /// <summary>
    /// Builds the file.
    /// </summary>
    /// <param name="bigTiff">Whether to build a BigTIFF file.</param>
    /// <param name="directoryCount">The number of directories in the chain.</param>
    /// <param name="entriesPerDirectory">The number of entries each directory declares, at most 65535.</param>
    /// <returns>The file.</returns>
    public static byte[] Build(bool bigTiff, int directoryCount, int entriesPerDirectory)
    {
        if (directoryCount < 1 || entriesPerDirectory is < 1 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(directoryCount));
        }

        int headerSize = bigTiff ? 16 : 8;
        int countSize = bigTiff ? 8 : 2;
        int entrySize = bigTiff ? 20 : 12;

        // Slot j is the entry at slotStart + entrySize * j. Directory k starts countSize bytes before slot
        // k, so its count is the last countSize bytes of slot k - 1, its entries are slots k to
        // k + entriesPerDirectory - 1, and its next-directory offset is the start of slot
        // k + entriesPerDirectory.
        int slotStart = headerSize + countSize;
        int slotCount = directoryCount + entriesPerDirectory;
        byte[] file = new byte[slotStart + (slotCount * entrySize)];

        file[0] = (byte)'I';
        file[1] = (byte)'I';
        if (bigTiff)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 43);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(4), 8);
            BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(8), (ulong)headerSize);
            BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(headerSize), (ulong)entriesPerDirectory);
        }
        else
        {
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 42);
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)headerSize);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(headerSize), (ushort)entriesPerDirectory);
        }

        for (int slot = 0; slot < slotCount; slot++)
        {
            Span<byte> entry = file.AsSpan(slotStart + (slot * entrySize), entrySize);

            // A private tag whose value is stored in the entry. The value ends with the count of the
            // directory that starts at the next slot.
            BinaryPrimitives.WriteUInt16LittleEndian(entry, 0xC000);
            if (bigTiff)
            {
                // LONG, 2.
                BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(2), 4);
                BinaryPrimitives.WriteUInt64LittleEndian(entry.Slice(4), 2);
                BinaryPrimitives.WriteUInt64LittleEndian(entry.Slice(12), (ulong)entriesPerDirectory);
            }
            else
            {
                // SHORT, 2.
                BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(2), 3);
                BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(4), 2);
                BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(10), (ushort)entriesPerDirectory);
            }

            int directory = slot - entriesPerDirectory;
            if (directory >= 0)
            {
                // The next-directory offset of this directory, written over the tag and type.
                ulong next = directory + 1 < directoryCount ? (ulong)(slotStart + ((directory + 1) * entrySize) - countSize) : 0;
                if (bigTiff)
                {
                    BinaryPrimitives.WriteUInt64LittleEndian(entry, next);
                }
                else
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(entry, (uint)next);
                }
            }
        }

        return file;
    }
}
