// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>Builds and edits codestream marker segments by hand, for the inputs that OpenJPEG cannot write.</summary>
internal static class Jpeg2000CodestreamBuilder
{
    public const int Soc = 0xFF4F;
    public const int Siz = 0xFF51;
    public const int Cod = 0xFF52;
    public const int Ppm = 0xFF60;
    public const int Ppt = 0xFF61;
    public const int Sot = 0xFF90;
    public const int Sop = 0xFF91;
    public const int Eph = 0xFF92;
    public const int Sod = 0xFF93;
    public const int Eoc = 0xFFD9;

    /// <summary>Builds SOC and a SIZ segment for 8-bit unsigned components with no subsampling and no offsets.</summary>
    public static byte[] StartAndSize(uint width, uint height, int components, uint tileWidth, uint tileHeight, int capabilities = 0)
    {
        byte[] bytes = new byte[4 + 38 + (3 * components)];
        Span<byte> span = bytes;
        BinaryPrimitives.WriteUInt16BigEndian(span, Soc);
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(2), Siz);
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(4), (ushort)(38 + (3 * components)));
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(6), (ushort)capabilities);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(8), width);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(12), height);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(24), tileWidth);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(28), tileHeight);
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(40), (ushort)components);
        for (int c = 0; c < components; c++)
        {
            span[42 + (3 * c)] = 7;
            span[43 + (3 * c)] = 1;
            span[44 + (3 * c)] = 1;
        }

        return bytes;
    }

    /// <summary>
    /// Lists the marker segments from SOC to the first SOD: each marker code with the offset of the code. The
    /// segment's length field follows the code, except for SOC and SOD.
    /// </summary>
    public static List<(int Marker, int Offset)> HeaderMarkers(ReadOnlySpan<byte> codestream)
    {
        List<(int Marker, int Offset)> markers = [(Soc, 0)];
        int position = 2;
        while (true)
        {
            int marker = BinaryPrimitives.ReadUInt16BigEndian(codestream.Slice(position));
            markers.Add((marker, position));
            if (marker == Sod)
            {
                return markers;
            }

            position += 2 + BinaryPrimitives.ReadUInt16BigEndian(codestream.Slice(position + 2));
        }
    }

    public static int OffsetOf(ReadOnlySpan<byte> codestream, int marker)
    {
        foreach ((int found, int offset) in HeaderMarkers(codestream))
        {
            if (found == marker)
            {
                return offset;
            }
        }

        throw new InvalidOperationException($"The codestream's headers hold no marker {marker:X4}.");
    }

    /// <summary>Builds a marker segment: the code, the length and the contents.</summary>
    public static byte[] Segment(int marker, ReadOnlySpan<byte> contents)
    {
        byte[] bytes = new byte[4 + contents.Length];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)marker);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2), (ushort)(2 + contents.Length));
        contents.CopyTo(bytes.AsSpan(4));
        return bytes;
    }
}
