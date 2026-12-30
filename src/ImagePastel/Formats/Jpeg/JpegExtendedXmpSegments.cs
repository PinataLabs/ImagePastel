// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;

namespace PinataLabs.ImagePastel.Formats.Jpeg;

/// <summary>
/// The segments of a JPEG that hold extended XMP. After the marker, each one has the digest of the whole extended
/// part, the length of the whole part, the offset of this chunk, and the chunk.
/// </summary>
internal sealed class JpegExtendedXmpSegments
{
    /// <summary>
    /// The length of the fields between the marker and the chunk.
    /// </summary>
    public const int HeaderLength = ExtendedXmp.DigestLength + 4 + 4;

    private readonly List<byte[]> segments = new();

    /// <summary>
    /// Adds a segment.
    /// </summary>
    /// <param name="segment">The data after the marker, with at least <see cref="HeaderLength"/> bytes.</param>
    public void Add(byte[] segment) => this.segments.Add(segment);

    /// <summary>
    /// Merges the extended part that the standard part names into it.
    /// </summary>
    /// <param name="standard">The standard part.</param>
    /// <returns>
    /// The packet with all properties, or <paramref name="standard"/> if its extended part is absent, incomplete or not valid.
    /// </returns>
    public byte[] MergeInto(byte[] standard)
    {
        if (this.segments.Count == 0)
        {
            return standard;
        }

        string digest = ExtendedXmp.FindDigest(standard);
        return this.TryJoin(digest, out byte[] extended) && ExtendedXmp.TryMerge(standard, extended, out byte[] merged)
            ? merged
            : standard;
    }

    private static uint GetFullLength(byte[] segment)
        => BinaryPrimitives.ReadUInt32BigEndian(segment.AsSpan(ExtendedXmp.DigestLength));

    private static uint GetOffset(byte[] segment)
        => BinaryPrimitives.ReadUInt32BigEndian(segment.AsSpan(ExtendedXmp.DigestLength + 4));

    /// <summary>
    /// Joins the chunks with the given digest. The lengths and offsets in the file are only compared with the data that is
    /// present, so they never set the size of an allocation.
    /// </summary>
    private bool TryJoin(string digest, out byte[] extended)
    {
        extended = null;
        var chunks = new List<byte[]>();
        long length = 0;
        foreach (byte[] segment in this.segments
            .Where(x => Encoding.ASCII.GetString(x, 0, ExtendedXmp.DigestLength).Equals(digest, StringComparison.OrdinalIgnoreCase))
            .OrderBy(GetOffset))
        {
            uint offset = GetOffset(segment);
            int chunkLength = segment.Length - HeaderLength;
            if (offset + (long)chunkLength <= length)
            {
                // A repeat of data that is already present.
                continue;
            }

            if (offset != length)
            {
                return false;
            }

            chunks.Add(segment);
            length += chunkLength;
        }

        if (chunks.Count == 0 || length > XmpProfile.MaxDocumentSize || chunks.Exists(x => GetFullLength(x) != length))
        {
            return false;
        }

        extended = new byte[length];
        int position = 0;
        foreach (byte[] chunk in chunks)
        {
            chunk.AsSpan(HeaderLength).CopyTo(extended.AsSpan(position));
            position += chunk.Length - HeaderLength;
        }

        return true;
    }
}
