// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

/// <summary>
/// Writes a C-RAW image from the rules in docs/cr3/crx.md, for synthetic tests and fuzz seeds. It keeps whole planes.
/// The numbers in the comments are the entries of that document.
/// </summary>
internal static class CRawWriter
{
    public const int BandCount = 10;

    private const int PlanesPerTile = 4;

    // How many samples of the other tile the transform of a tile sees. It stays even on each level.
    private const int TileMargin = 32;

    /// <summary>
    /// Codes a mosaic of 14-bit samples, row by row.
    /// </summary>
    public static byte[] Write(ushort[] samples, int width, int tileCount, CRawQuantizer quantizer)
    {
        int height = samples.Length / width;
        int planeWidth = width / 2;
        int tileWidth = planeWidth / tileCount;
        var planes = new List<int[][][]>();
        for (int tile = 0; tile < tileCount; tile++)
        {
            for (int plane = 0; plane < PlanesPerTile; plane++)
            {
                int[][] rows = Enumerable.Range(0, height / 2)
                    .Select(y => Enumerable.Range(0, planeWidth).Select(x => samples[(((2 * y) + (plane >> 1)) * width) + (2 * x) + (plane & 1)] - 8192).ToArray())
                    .ToArray();
                int[][][] bands = Transform(rows, tile * tileWidth, tileWidth);
                planes.Add(bands.Select((rows, band) => rows.Select((row, y) => row.Select((v, x) => v / quantizer.GetStep(band, x, y)).ToArray()).ToArray()).ToArray());
            }
        }

        return Write(planes, quantizer);
    }

    /// <summary>
    /// Codes planes of ten bands of quantized coefficients.
    /// </summary>
    public static byte[] Write(IReadOnlyList<int[][][]> planes, CRawQuantizer quantizer)
        => Assemble(planes.Select(p => p.Select((rows, band) => WriteBand(rows, band == 0)).ToArray()).ToList(), quantizer, quantizer.HasMap ? WriteMap(quantizer.Map) : null);

    /// <summary>
    /// Puts the headers in front of coded bands: entries 34 and 35.
    /// </summary>
    public static byte[] Assemble(IReadOnlyList<byte[][]> planes, CRawQuantizer quantizer, byte[] map)
    {
        var headers = new List<byte>();
        var data = new List<byte>();
        for (int plane = 0; plane < planes.Count; plane++)
        {
            int number = plane % PlanesPerTile;
            if (number == 0)
            {
                int length = planes.Skip(plane).Take(PlanesPerTile).Sum(p => p.Sum(b => CrxWriter.Padded(b.Length)));
                if (map is null)
                {
                    Add(0xFF010008, (uint)length, (uint)(plane / PlanesPerTile) << 16);
                }
                else
                {
                    Add(0xFF110010, (uint)(length + CrxWriter.Padded(map.Length)), 0x4000, (uint)map.Length, Padding(map) << 16);
                    AddData(map);
                }
            }

            Add(map is null ? 0xFF020008 : 0xFF120008, (uint)planes[plane].Sum(b => CrxWriter.Padded(b.Length)), ((uint)number << 28) | 0x08000000);
            for (int band = 0; band < planes[plane].Length; band++)
            {
                byte[] coded = planes[plane][band];
                uint length = (uint)CrxWriter.Padded(coded.Length);
                if (map is null)
                {
                    Add(0xFF030008, length, ((uint)band << 28) | ((uint)quantizer.Parameters[band] << 19) | Padding(coded));
                }
                else
                {
                    Add(0xFF130010, length, ((uint)band << 28) | (uint)quantizer.Bands[band].Scale, (uint)quantizer.Bands[band].Offset, Padding(coded) << 16);
                }

                AddData(coded);
            }
        }

        headers.AddRange(new byte[CrxWriter.Padded(headers.Count) - headers.Count]);
        return [.. headers, .. data];

        void Add(params uint[] fields)
        {
            byte[] bytes = new byte[4];
            foreach (uint field in fields)
            {
                BinaryPrimitives.WriteUInt32BigEndian(bytes, field);
                headers.AddRange(bytes);
            }
        }

        void AddData(byte[] coded)
        {
            data.AddRange(coded);
            data.AddRange(new byte[Padding(coded)]);
        }
    }

    public static int HeadersLength(int tileCount, bool hasMap)
        => CrxWriter.Padded(tileCount * (hasMap ? 20 + (4 * (12 + (BandCount * 20))) : 12 + (4 * (12 + (BandCount * 12)))));

    public static byte[] WriteMap(int[][] values)
        => CrxWriter.WritePredicted(values, 0, new CrxWriter.SymbolWriter(23, 8), hasRuns: false);

    public static byte[] WriteBand(int[][] rows, bool isLow)
    {
        var symbols = new CrxWriter.SymbolWriter(41, 21, 15);
        if (isLow)
        {
            return CrxWriter.WritePredicted(rows, 0, symbols, hasRuns: true);
        }

        // Entries 40 to 47.
        int width = rows[0].Length;
        int[] above = new int[width + 1];
        int[] parametersAbove = new int[width + 1];
        foreach (int[] row in rows)
        {
            int[] parameters = new int[width + 1];
            for (int x = 0; x < width; x++)
            {
                bool canRun = x < width - 1 && (x == 0 || row[x - 1] == 0) && above[x] == 0 && above[x + 1] == 0;
                if (canRun)
                {
                    int length = row.Skip(x).TakeWhile(v => v == 0).Count();
                    symbols.WriteRun(length, x + length == width);
                    x += length;
                    if (x == width)
                    {
                        break;
                    }
                }

                int symbol = CrxWriter.ToSymbol(row[x]) - (canRun ? 1 : 0);
                symbols.Write(symbol);
                symbols.Update(symbol);
                if (parametersAbove[x + 1] - symbols.K >= 2)
                {
                    symbols.K++;
                }

                parameters[x] = symbols.K;
            }

            above = [.. row, 0];
            parametersAbove = parameters;
        }

        return symbols.ToArray();
    }

    /// <summary>
    /// Gets the number of columns and rows of each band of a plane without other tiles (entry 36).
    /// </summary>
    public static (int Width, int Height)[] GetBandSizes(int width, int height)
    {
        var sizes = new (int Width, int Height)[BandCount];
        for (int first = 7; first > 0; first -= 3)
        {
            sizes[first] = (width / 2, (height + 1) / 2);
            sizes[first + 1] = ((width + 1) / 2, height / 2);
            sizes[first + 2] = (width / 2, height / 2);
            width = (width + 1) / 2;
            height = (height + 1) / 2;
        }

        sizes[0] = (width, height);
        return sizes;
    }

    /// <summary>
    /// Undoes the wavelet of a plane without other tiles: entries 61 to 63.
    /// </summary>
    /// <param name="bands">The coefficients, each multiplied by its step.</param>
    public static int[][] Synthesize(int[][][] bands)
    {
        int[][] low = bands[0];
        for (int first = 1; first < BandCount; first += 3)
        {
            int[][] top = low.Zip(bands[first], SynthesizeLine).ToArray();
            int[][] bottom = bands[first + 1].Zip(bands[first + 2], SynthesizeLine).ToArray();
            low = Transpose(Transpose(top).Zip(Transpose(bottom), SynthesizeLine).ToArray());
        }

        return low;
    }

    private static uint Padding(byte[] data) => (uint)(CrxWriter.Padded(data.Length) - data.Length);

    // T.800 (F-5) and (F-6).
    private static int[] SynthesizeLine(int[] low, int[] high)
    {
        int[] line = new int[low.Length + high.Length];
        for (int i = 0; i < line.Length; i++)
        {
            line[i] = i % 2 == 0 ? low[i / 2] : high[i / 2];
        }

        for (int i = 0; i < line.Length; i += 2)
        {
            line[i] = checked(line[i] - ((line[Mirror(i - 1)] + line[Mirror(i + 1)] + 2) >> 2));
        }

        for (int i = 1; i < line.Length; i += 2)
        {
            line[i] = checked(line[i] + ((line[i - 1] + line[Mirror(i + 1)]) >> 1));
        }

        return line;

        int Mirror(int i) => i < 0 ? -i : i < line.Length ? i : (2 * (line.Length - 1)) - i;
    }

    // The forward transform of SynthesizeLine, vertical and then horizontal. At a border with another tile it sees some
    // samples of that tile, and takes the columns that entries 37 and 38 add.
    private static int[][][] Transform(int[][] plane, int left, int width)
    {
        int margin = left > 0 ? Math.Min(TileMargin, left / 8 * 8) : 0;
        int right = left + width;
        bool hasRight = right < plane[0].Length;
        int end = Math.Min(right + TileMargin, plane[0].Length);
        int[][] low = plane.Select(r => r[(left - margin)..end]).ToArray();
        int count = hasRight ? width + 1 : width;
        int[][][] bands = new int[BandCount][][];
        for (int first = 7; first > 0; first -= 3)
        {
            (int[][] top, int[][] bottom) = AnalyzeColumns(low);
            (int[][] ll, int[][] hl) = AnalyzeRows(top);
            (int[][] lh, int[][] hh) = AnalyzeRows(bottom);
            margin /= 2;
            int lowCount = (count + 1) / 2;
            int highCount = (hasRight ? lowCount : count / 2) + (left > 0 ? 1 : 0);
            if (hasRight && first > 1)
            {
                lowCount |= 1;
            }

            bands[first] = Cut(hl, margin - (left > 0 ? 1 : 0), highCount);
            bands[first + 1] = Cut(lh, margin, lowCount);
            bands[first + 2] = Cut(hh, margin - (left > 0 ? 1 : 0), highCount);
            low = ll;
            count = lowCount;
        }

        bands[0] = Cut(low, margin, count);
        return bands;

        // A small tile to the right can end before the last column, which then can have any value.
        static int[][] Cut(int[][] rows, int start, int length)
            => rows.Select(r => Enumerable.Range(start, length).Select(x => x < r.Length ? r[x] : 0).ToArray()).ToArray();
    }

    private static (int[][] Low, int[][] High) AnalyzeRows(int[][] rows)
    {
        int[][] lines = rows.Select(AnalyzeLine).ToArray();
        return (lines.Select(l => l.Where((_, i) => i % 2 == 0).ToArray()).ToArray(), lines.Select(l => l.Where((_, i) => i % 2 == 1).ToArray()).ToArray());
    }

    private static (int[][] Low, int[][] High) AnalyzeColumns(int[][] rows)
    {
        int[][] lines = Transpose(Transpose(rows).Select(AnalyzeLine).ToArray());
        return (lines.Where((_, i) => i % 2 == 0).ToArray(), lines.Where((_, i) => i % 2 == 1).ToArray());
    }

    private static int[] AnalyzeLine(int[] samples)
    {
        int[] line = (int[])samples.Clone();
        for (int i = 1; i < line.Length; i += 2)
        {
            line[i] -= (line[i - 1] + line[i + 1 < line.Length ? i + 1 : i - 1]) >> 1;
        }

        for (int i = 0; i < line.Length; i += 2)
        {
            line[i] += (line[i > 0 ? i - 1 : 1] + line[i + 1 < line.Length ? i + 1 : i - 1] + 2) >> 2;
        }

        return line;
    }

    private static int[][] Transpose(int[][] rows)
        => Enumerable.Range(0, rows[0].Length).Select(x => rows.Select(r => r[x]).ToArray()).ToArray();
}
