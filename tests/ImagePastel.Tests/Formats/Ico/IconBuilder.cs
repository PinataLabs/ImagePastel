// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;

namespace PinataLabs.ImagePastel.Tests.Formats.Ico;

/// <summary>
/// Writes icon and cursor files for the tests, valid or not.
/// </summary>
internal sealed class IconBuilder
{
    public const int DirectoryRecordOffset = 6;

    private readonly List<(byte Width, byte Height, ushort Field4, ushort Field6, byte[] Data)> entries = new();

    private readonly ushort fileType;

    public IconBuilder(ushort fileType = 1) => this.fileType = fileType;

    /// <summary>
    /// Adds an entry. The last two values are the planes and bits per pixel of an icon, or the hotspot of a cursor.
    /// </summary>
    public IconBuilder Add(int directoryWidth, int directoryHeight, byte[] data, int field4 = 1, int field6 = 32)
    {
        this.entries.Add(((byte)directoryWidth, (byte)directoryHeight, (ushort)field4, (ushort)field6, data));
        return this;
    }

    public byte[] Build()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write(this.fileType);
        writer.Write((ushort)this.entries.Count);

        int offset = 6 + (16 * this.entries.Count);
        foreach ((byte width, byte height, ushort field4, ushort field6, byte[] data) in this.entries)
        {
            writer.Write(width);
            writer.Write(height);
            writer.Write((ushort)0);
            writer.Write(field4);
            writer.Write(field6);
            writer.Write(data.Length);
            writer.Write(offset);
            offset += data.Length;
        }

        foreach ((_, _, _, _, byte[] data) in this.entries)
        {
            writer.Write(data);
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Creates the BMP data of an entry.
    /// </summary>
    /// <param name="width">The width.</param>
    /// <param name="height">The height of the image, without the mask.</param>
    /// <param name="bitsPerPixel">The bits per pixel.</param>
    /// <param name="pixel">Gives the raw value of a pixel, counted from the top left.</param>
    /// <param name="isMasked">Tells whether the mask bit of a pixel is set. Null leaves out the mask.</param>
    /// <param name="palette">The palette as 0x00RRGGBB values.</param>
    /// <param name="colorsUsed">The number of palette entries that the header gives.</param>
    /// <param name="topDown">Whether the first row in the file is the top one.</param>
    /// <param name="headerSize">The size of the header: 40, or 124 for a version 5 header.</param>
    /// <param name="bitFields">The red, green, blue and alpha masks, or null for uncompressed RGB.</param>
    public static byte[] Bmp(
        int width,
        int height,
        int bitsPerPixel,
        Func<int, int, uint> pixel,
        Func<int, int, bool> isMasked,
        uint[] palette = null,
        int colorsUsed = 0,
        bool topDown = false,
        int headerSize = 40,
        uint[] bitFields = null)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(headerSize);
        writer.Write(width);
        writer.Write(topDown ? -2 * height : 2 * height);
        writer.Write((ushort)1);
        writer.Write((ushort)bitsPerPixel);
        writer.Write(bitFields is null ? 0 : 3);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(colorsUsed);
        writer.Write(0);

        for (int i = 0; bitFields is not null && i < (headerSize == 40 ? 3 : 4); i++)
        {
            writer.Write(bitFields[i]);
        }

        while (headerSize > 40 && stream.Position < headerSize)
        {
            writer.Write((byte)0);
        }

        foreach (uint color in palette ?? Array.Empty<uint>())
        {
            writer.Write(color);
        }

        WriteRows(writer, width, height, bitsPerPixel, pixel, topDown);
        if (isMasked is not null)
        {
            WriteRows(writer, width, height, 1, (x, y) => isMasked(x, y) ? 1U : 0U, topDown);
        }

        return stream.ToArray();
    }

    private static void WriteRows(BinaryWriter writer, int width, int height, int bitsPerPixel, Func<int, int, uint> pixel, bool topDown)
    {
        byte[] row = new byte[((width * bitsPerPixel) + 31) / 32 * 4];
        for (int i = 0; i < height; i++)
        {
            Array.Clear(row, 0, row.Length);
            int y = topDown ? i : height - 1 - i;
            for (int x = 0; x < width; x++)
            {
                uint value = pixel(x, y);
                if (bitsPerPixel < 8)
                {
                    int bit = x * bitsPerPixel;
                    row[bit / 8] |= (byte)(value << (8 - bitsPerPixel - (bit % 8)));
                }
                else
                {
                    for (int b = 0; b < bitsPerPixel / 8; b++)
                    {
                        row[(x * bitsPerPixel / 8) + b] = (byte)(value >> (8 * b));
                    }
                }
            }

            writer.Write(row);
        }
    }
}
