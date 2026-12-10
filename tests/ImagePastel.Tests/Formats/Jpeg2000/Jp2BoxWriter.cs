// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>Builds JP2 boxes by hand, so a test controls every length.</summary>
internal static class Jp2BoxWriter
{
    public static byte[] Box(string type, params byte[][] content)
    {
        byte[] body = Concat(content);
        byte[] box = new byte[8 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type, 0, 4, box, 4);
        body.CopyTo(box, 8);
        return box;
    }

    public static byte[] ExtendedLengthBox(string type, params byte[][] content)
    {
        byte[] body = Concat(content);
        byte[] box = new byte[16 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, 1);
        Encoding.ASCII.GetBytes(type, 0, 4, box, 4);
        BinaryPrimitives.WriteUInt64BigEndian(box.AsSpan(8), (ulong)box.Length);
        body.CopyTo(box, 16);
        return box;
    }

    public static byte[] ToEndBox(string type, params byte[][] content)
    {
        byte[] box = Box(type, content);
        BinaryPrimitives.WriteUInt32BigEndian(box, 0);
        return box;
    }

    public static byte[] Signature() => [0, 0, 0, 12, 0x6A, 0x50, 0x20, 0x20, 0x0D, 0x0A, 0x87, 0x0A];

    public static byte[] FileType() => Box("ftyp", Encoding.ASCII.GetBytes("jp2 "), U32(0), Encoding.ASCII.GetBytes("jp2 "));

    public static byte[] ImageHeader(int width, int height, int components, byte bitsPerComponent = 7)
        => Box("ihdr", U32(height), U32(width), U16(components), [bitsPerComponent, 7, 0, 0]);

    public static byte[] Header(params byte[][] boxes) => Box("jp2h", boxes);

    public static byte[] EnumeratedColor(uint colorSpace, sbyte precedence = 0)
        => Box("colr", [1, (byte)precedence, 0], U32((int)colorSpace));

    public static byte[] IccColor(byte method, byte[] profile) => Box("colr", [method, 0, 0], profile);

    public static byte[] Palette(int[] depths, bool[] signed, long[][] rows)
    {
        List<byte> bytes = [];
        bytes.AddRange(U16(rows.Length));
        bytes.Add((byte)depths.Length);
        for (int c = 0; c < depths.Length; c++)
        {
            bytes.Add((byte)((depths[c] - 1) | (signed[c] ? 0x80 : 0)));
        }

        foreach (long[] row in rows)
        {
            for (int c = 0; c < depths.Length; c++)
            {
                int n = (depths[c] + 7) / 8;
                for (int i = n - 1; i >= 0; i--)
                {
                    bytes.Add((byte)(row[c] >> (8 * i)));
                }
            }
        }

        return Box("pclr", bytes.ToArray());
    }

    public static byte[] ComponentMap(params (int Component, int Type, int Column)[] entries)
        => Box("cmap", entries.SelectMany(e => U16(e.Component).Concat(new[] { (byte)e.Type, (byte)e.Column })).ToArray());

    public static byte[] ChannelDefinition(params (int Channel, int Type, int Association)[] entries)
        => Box("cdef", U16(entries.Length), entries.SelectMany(e => U16(e.Channel).Concat(U16(e.Type)).Concat(U16(e.Association))).ToArray());

    public static byte[] Codestream(byte[] codestream) => Box("jp2c", codestream);

    public static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    public static byte[] U16(int v) => [(byte)(v >> 8), (byte)v];

    public static byte[] U32(int v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
}
