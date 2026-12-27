// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;

namespace PinataLabs.ImagePastel.Fuzz;

/// <summary>
/// Says whether the decoder must know how an sRAW or mRAW file stores its colours. It reads the file on its own, so that
/// the oracle does not take the decoder's word for it.
/// </summary>
internal static class Cr2SRawLayouts
{
    private const ushort ColorData = 0x4001;
    private const int EntrySize = 12;

    // The ColorData versions with a row in build/cr2-sraw.md.
    private static ReadOnlySpan<ushort> KnownVersions => [3, 6, 7, 9, 10, 11, 12, 13, 15];

    /// <summary>
    /// Looks for a known version in the ColorData of the MakerNote.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="exif">The Exif profile that the decoder read from the file.</param>
    /// <returns>True if the file names a known layout, whether or not its other values are valid.</returns>
    public static bool IsKnown(ReadOnlySpan<byte> file, ExifProfile exif)
    {
        ReadOnlySpan<byte> makerNote = exif.GetValue(ExifTag.MakerNote).Value;
        int count = makerNote.Length < 2 ? 0 : BinaryPrimitives.ReadUInt16LittleEndian(makerNote);
        for (int position = 2; count > 0 && position + EntrySize <= makerNote.Length; count--, position += EntrySize)
        {
            ReadOnlySpan<byte> entry = makerNote.Slice(position, EntrySize);
            if (BinaryPrimitives.ReadUInt16LittleEndian(entry) != ColorData)
            {
                continue;
            }

            // The count is of 16-bit integers for SHORT, and of bytes for UNDEFINED. Values of up to four bytes lie in the
            // entry (TIFF 6.0, section 2).
            long count16 = BinaryPrimitives.ReadUInt16LittleEndian(entry[2..]) switch
            {
                3 => BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]),
                7 => BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]) / 2,
                _ => 0,
            };
            if (count16 == 0)
            {
                return false;
            }

            ReadOnlySpan<byte> first = count16 <= 2 ? entry[8..] : file[(int)BinaryPrimitives.ReadUInt32LittleEndian(entry[8..])..];
            return KnownVersions.Contains(BinaryPrimitives.ReadUInt16LittleEndian(first));
        }

        return false;
    }
}
