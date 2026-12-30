// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;

namespace PinataLabs.ImagePastel.Formats;

/// <summary>
/// Reads Photoshop image resource blocks, which JPEG files hold in APP13 segments and PNG files in raw profiles.
/// </summary>
internal static class PhotoshopImageResources
{
    /// <summary>
    /// The ID of the resource that holds IPTC data.
    /// </summary>
    public const ushort Iptc = 0x0404;

    /// <summary>
    /// The ID of the resource that holds an ICC profile.
    /// </summary>
    public const ushort Icc = 0x040F;

    /// <summary>
    /// The ID of the resource that holds an XMP packet.
    /// </summary>
    public const ushort Xmp = 0x0424;

    /// <summary>
    /// Reads the first block and moves <paramref name="blocks"/> to the block after it.
    /// </summary>
    /// <param name="blocks">The image resource blocks.</param>
    /// <param name="id">The ID of the resource.</param>
    /// <param name="data">The data of the resource.</param>
    /// <returns>False if there is no further block, or it is damaged.</returns>
    public static bool TryReadNext(ref ReadOnlySpan<byte> blocks, out ushort id, out ReadOnlySpan<byte> data)
    {
        id = 0;
        data = default;

        // A block is the 8BIM marker, a two byte ID, the name, the data size in four bytes and the data.
        if (blocks.Length <= 12 || !ProfileResolver.IsProfile(blocks, ProfileResolver.AdobeImageResourceBlockMarker))
        {
            return false;
        }

        int dataSizeIndex = 6 + ReadNameLength(blocks.Slice(6));
        if (blocks.Length < dataSizeIndex + 4)
        {
            return false;
        }

        int dataSize = BinaryPrimitives.ReadInt32BigEndian(blocks.Slice(dataSizeIndex));
        ReadOnlySpan<byte> remaining = blocks.Slice(dataSizeIndex + 4);
        if (dataSize < 0 || dataSize > remaining.Length)
        {
            return false;
        }

        id = BinaryPrimitives.ReadUInt16BigEndian(blocks.Slice(4));
        data = remaining.Slice(0, dataSize);
        blocks = remaining.Slice(dataSize);

        // Odd data has a pad byte that the data size does not count. Some writers may leave it out.
        if ((dataSize & 1) != 0
            && blocks.Length > 0
            && !ProfileResolver.IsProfile(blocks, ProfileResolver.AdobeImageResourceBlockMarker))
        {
            blocks = blocks.Slice(1);
        }

        return true;
    }

    /// <summary>
    /// Reads the size of the name of a block: a Pascal string (padded to make size even).
    /// </summary>
    /// <param name="name">The span starting at the length byte of the name.</param>
    /// <returns>The size of the name, with its length byte and padding.</returns>
    private static int ReadNameLength(ReadOnlySpan<byte> name) => (name[0] + 2) & ~1;
}
