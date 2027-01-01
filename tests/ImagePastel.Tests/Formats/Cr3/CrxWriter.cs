// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

/// <summary>
/// Writes a lossless CRX image, and the codes that it shares with <see cref="CRawWriter"/>, from the rules in docs/cr3/crx.md, for synthetic tests and fuzz seeds. The numbers in
/// the comments are the entries of that document.
/// </summary>
internal static class CrxWriter
{
    private const int PlanesPerTile = 4;

    // Entries 25 to 27.
    private static readonly int[] RunBits =
        [0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    /// <summary>
    /// Codes a mosaic of 14-bit samples, row by row.
    /// </summary>
    public static byte[] Write(ushort[] samples, int width, int tileCount = 1)
    {
        int height = samples.Length / width;
        int tileWidth = width / tileCount;
        var planes = new List<byte[]>();
        for (int plane = 0; plane < tileCount * PlanesPerTile; plane++)
        {
            int left = (plane / PlanesPerTile * tileWidth) + (plane & 1);
            int top = (plane >> 1) & 1;
            int[][] rows = Enumerable.Range(0, height / 2)
                .Select(y => Enumerable.Range(0, tileWidth / 2).Select(x => (int)samples[((top + (2 * y)) * width) + left + (2 * x)]).ToArray())
                .ToArray();
            planes.Add(WritePlane(rows));
        }

        return Assemble(planes);
    }

    /// <summary>
    /// Puts the headers in front of coded planes: entries 1 to 3.
    /// </summary>
    public static byte[] Assemble(IReadOnlyList<byte[]> planes)
    {
        byte[] headers = new byte[HeadersLength(planes.Count / PlanesPerTile)];
        int at = 0;
        for (int plane = 0; plane < planes.Count; plane++)
        {
            int number = plane % PlanesPerTile;
            if (number == 0)
            {
                WriteHeader(0xFF010008, planes.Skip(plane).Take(PlanesPerTile).Sum(p => Padded(p.Length)), (uint)(plane / PlanesPerTile) << 16);
            }

            int length = Padded(planes[plane].Length);
            WriteHeader(0xFF020008, length, ((uint)number << 28) | 0x08000000);
            WriteHeader(0xFF030008, length, 0x00200000 | (uint)(length - planes[plane].Length));
        }

        return headers.Concat(planes.SelectMany(p => p.Concat(new byte[Padded(p.Length) - p.Length]))).ToArray();

        void WriteHeader(uint marker, int length, uint field)
        {
            BinaryPrimitives.WriteUInt32BigEndian(headers.AsSpan(at), marker);
            BinaryPrimitives.WriteInt32BigEndian(headers.AsSpan(at + 4), length);
            BinaryPrimitives.WriteUInt32BigEndian(headers.AsSpan(at + 8), field);
            at += 12;
        }
    }

    public static int HeadersLength(int tileCount) => Padded(tileCount * 108);

    public static byte[] WritePlane(int[][] rows) => WritePredicted(rows, 8192, new SymbolWriter(41, 21), hasRuns: true);

    /// <summary>
    /// Writes rows that are predicted from their neighbors: a lossless plane, or the LL band or the quantizer map of a
    /// C-RAW image.
    /// </summary>
    public static byte[] WritePredicted(int[][] rows, int aboveFirstRow, SymbolWriter symbols, bool hasRuns)
    {
        int[] above = Enumerable.Repeat(aboveFirstRow, rows[0].Length).ToArray();
        for (int y = 0; y < rows.Length; y++)
        {
            int[] row = rows[y];
            int last = row.Length - 1;
            for (int x = 0; x <= last; x++)
            {
                int b = above[x];
                int a = x > 0 ? row[x - 1] : b;
                int c = x > 0 ? above[x - 1] : b;
                int prediction = c >= Math.Max(a, b) ? Math.Min(a, b) : c <= Math.Min(a, b) ? Math.Max(a, b) : a + b - c;
                if (hasRuns && x < last && a == b && b == above[x + 1])
                {
                    int length = row.Skip(x).TakeWhile(v => v == a).Count();
                    symbols.WriteRun(length, x + length > last);
                    x += length;
                    if (x > last)
                    {
                        break;
                    }

                    b = above[x];
                    prediction = b;
                }

                int symbol = ToSymbol(row[x] - prediction);
                symbols.Write(symbol);
                symbols.Update(y == 0 || x == last ? symbol : (symbol / 2) + Math.Abs(above[x + 1] - b));
            }

            above = row;
        }

        return symbols.ToArray();
    }

    // Entry 8.
    public static int ToSymbol(int difference) => difference >= 0 ? 2 * difference : (-2 * difference) - 1;

    public static int Padded(int length) => (length + 7) / 8 * 8;

    /// <summary>
    /// Writes symbols and runs, and keeps K and the run index.
    /// </summary>
    internal sealed class SymbolWriter(int escapeZeros, int escapeBits, int maxParameter = int.MaxValue)
    {
        private readonly BitWriter bits = new();

        private int index;

        public int K { get; set; }

        // Entries 9 to 11.
        public void Write(int symbol)
        {
            if (symbol >> this.K >= escapeZeros)
            {
                this.bits.Write(1, escapeZeros + 1);
                this.bits.Write(symbol, escapeBits);
                return;
            }

            this.bits.Write(1, (symbol >> this.K) + 1);
            this.bits.Write(symbol & ((1 << this.K) - 1), this.K);
        }

        // Entry 17.
        public void Update(int estimate)
            => this.K = Math.Min(maxParameter, estimate < (1 << this.K) / 2 ? this.K - 1 : (estimate >> this.K) switch { < 3 => this.K, < 6 => this.K + 1, _ => this.K + 2 });

        // Entries 24, 28 and 29.
        public void WriteRun(int length, bool reachesTheEnd)
        {
            if (length == 0)
            {
                this.bits.Write(0, 1);
                return;
            }

            this.bits.Write(1, 1);
            int rest = length - 1;
            while (rest >= 1 << RunBits[this.index])
            {
                this.bits.Write(1, 1);
                rest -= 1 << RunBits[this.index];
                this.index = Math.Min(this.index + 1, 31);
            }

            if (!reachesTheEnd)
            {
                this.bits.Write(0, 1);
                this.bits.Write(rest, RunBits[this.index]);
                this.index = Math.Max(this.index - 1, 0);
            }
            else if (rest > 0)
            {
                this.bits.Write(1, 1);
            }
        }

        public byte[] ToArray() => this.bits.ToArray();
    }

    /// <summary>
    /// Writes bits, the highest first.
    /// </summary>
    internal sealed class BitWriter
    {
        private readonly List<byte> bytes = [];

        private int free;

        public void Write(int value, int count)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                if (this.free == 0)
                {
                    this.bytes.Add(0);
                    this.free = 8;
                }

                this.free--;
                this.bytes[^1] |= (byte)((i < 32 ? (value >> i) & 1 : 0) << this.free);
            }
        }

        public byte[] ToArray() => this.bytes.ToArray();
    }
}
