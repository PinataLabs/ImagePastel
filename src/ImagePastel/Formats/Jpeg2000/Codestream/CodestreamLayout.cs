// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// The marker segments of a codestream (T.800 Annex A): SIZ, the main header's coding parameters, and each
/// tile's tile-parts.
/// </summary>
internal sealed class CodestreamLayout
{
    private CodestreamLayout(ImageSize size)
    {
        this.Size = size;
        this.Tiles = new TileParts[size.TileCount];
    }

    public ImageSize Size { get; }

    public CodingParameters Main { get; } = new();

    /// <summary>Gets the tile-parts of each tile. A tile that the codestream holds no tile-part for is <see langword="null"/>.</summary>
    public TileParts[] Tiles { get; }

    /// <summary>Reads SOC and SIZ, which must open the codestream.</summary>
    public static ImageSize ReadImageSize(ref BigEndianReader reader)
    {
        if (reader.Remaining < 4 || reader.ReadUInt16() != Markers.Soc || reader.ReadUInt16() != Markers.Siz)
        {
            throw new InvalidImageContentException("The JPEG 2000 codestream does not start with the SOC and SIZ markers.");
        }

        return ImageSize.Read(ref reader);
    }

    /// <summary>Reads the rest of the main header and every tile-part header. The reader is just past SIZ.</summary>
    public static CodestreamLayout Read(ref BigEndianReader reader, ImageSize size)
    {
        CodestreamLayout layout = new(size);
        PackedHeaderStream packedHeaders = layout.ReadMainHeader(ref reader);
        while (reader.Remaining >= 2)
        {
            int marker = reader.ReadUInt16();
            if (marker == Markers.Eoc)
            {
                break;
            }

            if (marker != Markers.Sot)
            {
                throw new InvalidImageContentException("The JPEG 2000 codestream holds something other than a tile-part after a tile-part.");
            }

            layout.ReadTilePart(ref reader, packedHeaders);
        }

        return layout;
    }

    private static ReadOnlySpan<byte> ReadSegment(ref BigEndianReader reader)
    {
        int length = reader.ReadUInt16();
        if (length < 2)
        {
            throw new InvalidImageContentException("A JPEG 2000 marker segment declares a length below 2.");
        }

        return reader.ReadBytes(length - 2);
    }

    // T.800 Table A.1: the markers FF30 to FF3F stand alone, with no length and no parameters.
    private static bool HasSegment(int marker) => marker is < 0xFF30 or > 0xFF3F;

    private static void RequireMarker(int marker)
    {
        if (marker < 0xFF00)
        {
            throw new InvalidImageContentException("The JPEG 2000 codestream holds something other than a marker where a marker must be.");
        }
    }

    private PackedHeaderStream ReadMainHeader(ref BigEndianReader reader)
    {
        List<(int Index, byte[] Data)> packedHeaderSegments = null;
        while (reader.Remaining >= 2)
        {
            int marker = reader.ReadUInt16();
            RequireMarker(marker);
            if (marker is Markers.Sot or Markers.Eoc)
            {
                reader.Position -= 2;
                break;
            }

            if (marker == Markers.Cap)
            {
                throw new NotSupportedException("JPEG 2000 codestreams with extended capabilities (CAP), such as High-Throughput JPEG 2000, are not supported.");
            }

            if (!HasSegment(marker))
            {
                continue;
            }

            ReadOnlySpan<byte> segment = ReadSegment(ref reader);
            if (marker == Markers.Ppm)
            {
                (packedHeaderSegments ??= []).Add(ReadIndexedSegment(segment));
            }
            else
            {
                this.Main.TryRead(marker, segment, this.Size.Components.Length);
            }
        }

        if (this.Main.Style is null || this.Main.DefaultQuantization is null)
        {
            throw new InvalidImageContentException("The JPEG 2000 main header lacks the COD or the QCD marker segment.");
        }

        return packedHeaderSegments is null ? null : new PackedHeaderStream(Concatenate(packedHeaderSegments));
    }

    private void ReadTilePart(ref BigEndianReader reader, PackedHeaderStream mainPackedHeaders)
    {
        int start = reader.Position - 2;
        ReadOnlySpan<byte> startOfTile = ReadSegment(ref reader);
        if (startOfTile.Length != 8)
        {
            throw new InvalidImageContentException("The JPEG 2000 SOT marker segment has an invalid length.");
        }

        BigEndianReader fields = new(startOfTile);
        int tileIndex = fields.ReadUInt16();
        uint tilePartLength = fields.ReadUInt32();
        if (tileIndex >= this.Tiles.Length)
        {
            throw new InvalidImageContentException("A JPEG 2000 tile-part names a tile outside the tile grid.");
        }

        TileParts tile = this.Tiles[tileIndex] ??= new TileParts();
        if (mainPackedHeaders is not null)
        {
            tile.AddPackedHeaders(mainPackedHeaders.NextTilePart());
        }

        List<(int Index, byte[] Data)> packedHeaderSegments = null;
        while (true)
        {
            int marker = reader.ReadUInt16();
            RequireMarker(marker);
            if (marker == Markers.Sod)
            {
                break;
            }

            if (!HasSegment(marker))
            {
                continue;
            }

            ReadOnlySpan<byte> segment = ReadSegment(ref reader);
            if (marker == Markers.Ppt)
            {
                (packedHeaderSegments ??= []).Add(ReadIndexedSegment(segment));
            }
            else
            {
                tile.Parameters.TryRead(marker, segment, this.Size.Components.Length);
            }
        }

        if (packedHeaderSegments is not null && mainPackedHeaders is null)
        {
            tile.AddPackedHeaders(new ArraySegment<byte>(Concatenate(packedHeaderSegments)));
        }

        // T.800 A.4.2: a Psot of 0 means the tile-part runs to the end of the codestream.
        long end = tilePartLength == 0 ? reader.Length : start + (long)tilePartLength;
        if (end < reader.Position)
        {
            throw new InvalidImageContentException("A JPEG 2000 tile-part is shorter than its own header.");
        }

        // A tile-part that runs past the end is a truncated codestream, which decodes as far as it goes.
        int bodyEnd = (int)Math.Min(end, reader.Length);
        if (tilePartLength == 0 && bodyEnd - 2 >= reader.Position && reader.IsMarkerAt(bodyEnd - 2, Markers.Eoc))
        {
            bodyEnd -= 2;
        }

        tile.Bodies.Add((reader.Position, bodyEnd - reader.Position));
        reader.Position = bodyEnd;
    }

    private static (int Index, byte[] Data) ReadIndexedSegment(ReadOnlySpan<byte> segment)
    {
        if (segment.IsEmpty)
        {
            throw new InvalidImageContentException("A JPEG 2000 packed packet header marker segment is empty.");
        }

        return (segment[0], segment.Slice(1).ToArray());
    }

    /// <summary>Joins PPM or PPT segments in the order of their index (T.800 A.7.4, A.7.5).</summary>
    private static byte[] Concatenate(List<(int Index, byte[] Data)> segments)
    {
        segments.Sort((a, b) => a.Index.CompareTo(b.Index));
        int length = 0;
        foreach ((int _, byte[] data) in segments)
        {
            length += data.Length;
        }

        byte[] joined = new byte[length];
        int offset = 0;
        foreach ((int _, byte[] data) in segments)
        {
            data.CopyTo(joined, offset);
            offset += data.Length;
        }

        return joined;
    }

    /// <summary>The joined PPM segments: for each tile-part in codestream order, a length and that many bytes of packet headers.</summary>
    private sealed class PackedHeaderStream
    {
        private readonly byte[] data;
        private int position;

        public PackedHeaderStream(byte[] data) => this.data = data;

        public ArraySegment<byte> NextTilePart()
        {
            if (this.data.Length - this.position < 4)
            {
                this.position = this.data.Length;
                return new ArraySegment<byte>(this.data, this.position, 0);
            }

            BigEndianReader reader = new(this.data.AsSpan(this.position, 4));
            long length = Math.Min(reader.ReadUInt32(), this.data.Length - this.position - 4);
            ArraySegment<byte> headers = new(this.data, this.position + 4, (int)length);
            this.position += 4 + (int)length;
            return headers;
        }
    }
}
