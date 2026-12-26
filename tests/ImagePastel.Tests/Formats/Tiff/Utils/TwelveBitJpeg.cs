// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;

/// <summary>
/// Writes 12-bit extended sequential JPEG files (SOF1) whose 8x8 blocks each hold one sample value, without loss.
/// </summary>
internal static class TwelveBitJpeg
{
    public static byte[] Encode(int components, int width, int height, Func<int, int, int, int> blockSample)
    {
        byte[] ids = Enumerable.Range(1, components).Select(i => (byte)i).ToArray();
        var jpeg = new List<byte> { 0xFF, 0xD8 };

        // With a quantization step of 8, a sample is 2048 plus the DC coefficient.
        AddSegment(jpeg, 0xDB, Enumerable.Repeat((byte)8, 64).Prepend((byte)0));
        AddSegment(jpeg, 0xC1, new byte[] { 12, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, (byte)components }.Concat(ids.SelectMany(id => new byte[] { id, 0x11, 0 })));

        // Each table has the symbols 0 to 12 as 4-bit codes of the same value.
        foreach (byte table in new byte[] { 0x00, 0x10 })
        {
            AddSegment(jpeg, 0xC4, new byte[] { table, 0, 0, 0, 13, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }.Concat(Enumerable.Range(0, 13).Select(i => (byte)i)));
        }

        AddSegment(jpeg, 0xDA, new[] { (byte)components }.Concat(ids.SelectMany(id => new byte[] { id, 0 })).Concat(new byte[] { 0, 63, 0 }));

        var bits = new List<bool>();
        int[] previous = new int[components];
        for (int row = 0; row < (height + 7) / 8; row++)
        {
            for (int column = 0; column < (width + 7) / 8; column++)
            {
                for (int c = 0; c < components; c++)
                {
                    int dc = blockSample(c, column, row) - 2048;
                    int difference = dc - previous[c];
                    previous[c] = dc;
                    int category = 0;
                    while (Math.Abs(difference) >> category != 0)
                    {
                        category++;
                    }

                    AddBits(bits, category, 4);
                    AddBits(bits, difference < 0 ? difference - 1 : difference, category);

                    // End of block
                    AddBits(bits, 0, 4);
                }
            }
        }

        while (bits.Count % 8 != 0)
        {
            bits.Add(true);
        }

        for (int i = 0; i < bits.Count; i += 8)
        {
            byte value = (byte)Enumerable.Range(0, 8).Sum(b => bits[i + b] ? 0x80 >> b : 0);
            jpeg.Add(value);
            if (value == 0xFF)
            {
                jpeg.Add(0);
            }
        }

        jpeg.Add(0xFF);
        jpeg.Add(0xD9);
        return jpeg.ToArray();
    }

    private static void AddBits(List<bool> bits, int value, int count)
    {
        for (int i = count - 1; i >= 0; i--)
        {
            bits.Add(((value >> i) & 1) != 0);
        }
    }

    private static void AddSegment(List<byte> jpeg, byte marker, IEnumerable<byte> content)
    {
        byte[] bytes = content.ToArray();
        int length = bytes.Length + 2;
        jpeg.AddRange(new byte[] { 0xFF, marker, (byte)(length >> 8), (byte)length });
        jpeg.AddRange(bytes);
    }
}
