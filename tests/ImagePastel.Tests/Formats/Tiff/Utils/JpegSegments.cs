// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;

/// <summary>
/// Splits a JPEG file into the parts that a TIFF stores in its JPEGTables entry and in its strips.
/// </summary>
internal static class JpegSegments
{
    /// <summary>
    /// Builds a JPEGTables value: SOI, then the DQT and DHT segments before the first SOS, then EOI.
    /// </summary>
    public static byte[] GetTables(byte[] jpeg)
    {
        var tables = new List<byte> { 0xFF, 0xD8 };
        Split(jpeg, tables, new List<byte>());
        tables.Add(0xFF);
        tables.Add(0xD9);
        return tables.ToArray();
    }

    /// <summary>
    /// Removes the DQT and DHT segments before the first SOS, as in a strip that relies on JPEGTables.
    /// </summary>
    public static byte[] RemoveTables(byte[] jpeg)
    {
        var rest = new List<byte> { 0xFF, 0xD8 };
        int scan = Split(jpeg, new List<byte>(), rest);
        rest.AddRange(jpeg.AsSpan(scan).ToArray());
        return rest.ToArray();
    }

    /// <summary>
    /// Reads the size from the frame header.
    /// </summary>
    public static (int Width, int Height) GetSize(byte[] jpeg)
    {
        int offset = FindFrame(jpeg);
        return (BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(offset + 7)), BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(offset + 5)));
    }

    /// <summary>
    /// Finds the SOF0, SOF1, SOF2 or SOF3 marker.
    /// </summary>
    public static int FindFrame(byte[] jpeg)
    {
        int offset = 2;
        while (jpeg[offset + 1] is not (>= 0xC0 and <= 0xC3))
        {
            offset += SegmentLength(jpeg, offset);
        }

        return offset;
    }

    private static int Split(byte[] jpeg, List<byte> tables, List<byte> rest)
    {
        int offset = 2;
        while (jpeg[offset + 1] != 0xDA)
        {
            int length = SegmentLength(jpeg, offset);
            (jpeg[offset + 1] is 0xDB or 0xC4 ? tables : rest).AddRange(jpeg.AsSpan(offset, length).ToArray());
            offset += length;
        }

        return offset;
    }

    private static int SegmentLength(byte[] jpeg, int offset) => 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(offset + 2));
}
