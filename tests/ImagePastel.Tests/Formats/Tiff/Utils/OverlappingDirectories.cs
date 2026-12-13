// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;

/// <summary>
/// Builds little-endian TIFF directories that overlap: each starts 12 bytes after the one before, so it
/// shares all but one of its entries with the next. The first directory holds GPS IFD pointers to every
/// other one, so a reader that follows a GPS pointer to the first reads them all.
/// </summary>
internal static class OverlappingDirectories
{
    private const int EntrySize = 12;

    /// <summary>
    /// Builds the directories.
    /// </summary>
    /// <param name="offset">The offset in the file the block is written at.</param>
    /// <param name="directoryCount">The number of directories, at most 1000.</param>
    /// <param name="entriesPerDirectory">The number of entries each directory declares, at least twice the directory count.</param>
    /// <returns>The block of directories.</returns>
    public static byte[] Build(uint offset, int directoryCount, ushort entriesPerDirectory)
    {
        if (directoryCount is < 1 or > 1000 || entriesPerDirectory < 2 * directoryCount)
        {
            throw new ArgumentOutOfRangeException(nameof(directoryCount));
        }

        // Directory j starts at 12 * j and reads slots j to j + entriesPerDirectory - 1. Its count is the
        // last two bytes of slot j - 1, so every slot that a count overlaps holds entriesPerDirectory there.
        int slotCount = directoryCount + entriesPerDirectory - 1;
        byte[] block = new byte[2 + (slotCount * EntrySize) + 4];
        BinaryPrimitives.WriteUInt16LittleEndian(block, entriesPerDirectory);
        for (int slot = 0; slot < slotCount; slot++)
        {
            Span<byte> entry = block.AsSpan(2 + (slot * EntrySize), EntrySize);
            int pointer = slot - (directoryCount - 1) + 1;
            if (slot >= directoryCount - 1 && pointer < directoryCount)
            {
                // GPSIFDOffset, LONG, 1: the start of directory `pointer`.
                BinaryPrimitives.WriteUInt16LittleEndian(entry, 0x8825);
                BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(2), 4);
                BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(4), 1);
                BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(8), offset + (uint)(pointer * EntrySize));
            }
            else
            {
                // A private tag of two SHORTs, stored in the entry.
                BinaryPrimitives.WriteUInt16LittleEndian(entry, 0xC000);
                BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(2), 3);
                BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(4), 2);
                BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(8), (ushort)slot);
                BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(10), entriesPerDirectory);
            }
        }

        return block;
    }
}
