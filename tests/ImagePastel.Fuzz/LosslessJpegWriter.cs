// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace PinataLabs.ImagePastel.Fuzz;

/// <summary>
/// Writes a one-scan lossless JPEG (ITU T.81 Annex H) with predictor 1, as Canon cameras do, with the Huffman tables and
/// precision of a sample's raw strip. A component with several samples in an MCU is predicted in coded order, as mRAW
/// files are (build/cr2-sraw.md).
/// </summary>
internal sealed class LosslessJpegWriter
{
    private const byte Sof3 = 0xC3;
    private const byte Dht = 0xC4;
    private const byte Soi = 0xD8;
    private const byte Eoi = 0xD9;
    private const byte Sos = 0xDA;

    private readonly List<(byte Marker, byte[] Body)> tables = [];

    private readonly Dictionary<int, (int Code, int Length)>[] codes = new Dictionary<int, (int, int)>[4];

    private readonly int precision;

    public LosslessJpegWriter(byte[] sample)
    {
        int position = 2;
        while (sample[position + 1] != Sos)
        {
            byte marker = sample[position + 1];
            int length = (sample[position + 2] << 8) | sample[position + 3];
            byte[] body = sample.AsSpan(position + 4, length - 2).ToArray();
            if (marker == Dht)
            {
                this.tables.Add((marker, body));
                this.ReadTables(body);
            }
            else if (marker == Sof3)
            {
                this.precision = body[0];
            }

            position += 2 + length;
        }
    }

    public byte[] Write(int width, int height, byte[] samplingFactors, Func<int, int, int, ushort> sample)
    {
        List<byte> jpeg = [0xFF, Soi];
        foreach ((byte marker, byte[] body) in this.tables)
        {
            AddSegment(jpeg, marker, body);
        }

        byte count = (byte)samplingFactors.Length;
        AddSegment(jpeg, Sof3, [(byte)this.precision, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, count, .. samplingFactors.SelectMany((f, i) => new byte[] { (byte)(i + 1), f, 0 })]);
        AddSegment(jpeg, Sos, [count, .. samplingFactors.SelectMany((_, i) => new byte[] { (byte)(i + 1), (byte)(TableOf(i, count) << 4) }), 1, 0, 0]);

        BitWriter bits = new(jpeg);
        int maxHorizontal = samplingFactors.Max(f => f >> 4);
        int maxVertical = samplingFactors.Max(f => f & 15);
        int[] rowStart = new int[count];
        Array.Fill(rowStart, 1 << (this.precision - 1));
        for (int row = 0; row < height / maxVertical; row++)
        {
            int[] predictions = [.. rowStart];
            for (int column = 0; column < width / maxHorizontal; column++)
            {
                for (int c = 0; c < count; c++)
                {
                    int h = samplingFactors[c] >> 4;
                    int v = samplingFactors[c] & 15;
                    for (int i = 0; i < h * v; i++)
                    {
                        int x = (column * h) + (i % h);
                        int y = (row * v) + (i / h);
                        int value = sample(c, x, y);
                        this.AddDifference(bits, TableOf(c, count), value - predictions[c]);
                        predictions[c] = value;
                        if (column == 0 && i == 0)
                        {
                            rowStart[c] = value;
                        }
                    }
                }
            }
        }

        bits.Flush();
        jpeg.AddRange([0xFF, Eoi]);
        return jpeg.ToArray();
    }

    // The samples give luma one table and both chroma components the other, and alternate the tables of a mosaic.
    private static int TableOf(int component, int count) => count == 3 ? Math.Min(component, 1) : component & 1;

    private static void AddSegment(List<byte> jpeg, byte marker, byte[] body)
    {
        int length = body.Length + 2;
        jpeg.AddRange([0xFF, marker, (byte)(length >> 8), (byte)length]);
        jpeg.AddRange(body);
    }

    // ITU T.81 B.2.4.2 and Annex C.
    private void ReadTables(byte[] body)
    {
        int position = 0;
        while (position < body.Length)
        {
            Dictionary<int, (int, int)> table = [];
            this.codes[body[position]] = table;
            int symbol = position + 17;
            int code = 0;
            for (int length = 1; length <= 16; length++)
            {
                for (int i = 0; i < body[position + length]; i++)
                {
                    table[body[symbol++]] = (code++, length);
                }

                code <<= 1;
            }

            position = symbol;
        }
    }

    // ITU T.81 H.1.2.2: the category is the bit length of the difference, and a negative one is stored less 1.
    private void AddDifference(BitWriter bits, int table, int difference)
    {
        int category = 32 - BitOperations.LeadingZeroCount((uint)Math.Abs(difference));
        (int code, int length) = this.codes[table][category];
        bits.Add(code, length);
        bits.Add(difference < 0 ? difference - 1 : difference, category);
    }

    private sealed class BitWriter(List<byte> output)
    {
        private int pending;
        private int pendingCount;

        public void Add(int value, int count)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                this.pending = (this.pending << 1) | ((value >> i) & 1);
                if (++this.pendingCount == 8)
                {
                    output.Add((byte)this.pending);
                    if (this.pending == 0xFF)
                    {
                        output.Add(0);
                    }

                    this.pending = 0;
                    this.pendingCount = 0;
                }
            }
        }

        public void Flush()
        {
            while (this.pendingCount != 0)
            {
                this.Add(1, 1);
            }
        }
    }
}
