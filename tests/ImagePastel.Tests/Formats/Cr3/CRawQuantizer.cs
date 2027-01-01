// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

/// <summary>
/// The quantizer of a written C-RAW image: one parameter for each band, which is codec version 0x100, or a map and how
/// each band scales it, which is version 0x200. The numbers in the comments are the entries of docs/cr3/crx.md.
/// </summary>
internal sealed record CRawQuantizer(IReadOnlyList<int> Parameters, IReadOnlyList<(int Scale, int Offset)> Bands, int[][] Map)
{
    private static readonly int[] StepsTimes64 = [40, 45, 51, 57, 64, 72];

    /// <summary>
    /// Gets the quantizer of version 0x100 that keeps every coefficient.
    /// </summary>
    public static CRawQuantizer None { get; } = Fixed(4, 4, 4, 4, 4, 4, 4, 4, 4, 4);

    /// <summary>
    /// Gets the quantizer of the samples of version 0x100.
    /// </summary>
    public static CRawQuantizer Camera { get; } = Fixed(4, 4, 4, 4, 16, 16, 22, 26, 26, 32);

    public bool HasMap => this.Map is not null;

    public static CRawQuantizer Fixed(params int[] parameters) => new(parameters, null, null);

    /// <summary>
    /// Makes a quantizer of version 0x200 with the scales of the samples.
    /// </summary>
    /// <param name="map">The quantizer parameters, each less 4.</param>
    public static CRawQuantizer CameraWithMap(int[][] map)
        => new(null, [(0, 1), (0, 1), (0, 1), (0, 1), (4, 0), (4, 0), (8, 0), (8, 0), (8, 0), (16, 0)], map);

    /// <summary>
    /// Makes a map of the size that an image needs (entry 52).
    /// </summary>
    public static int[][] CreateMap(int width, int height, Func<int, int, int> value)
        => Enumerable.Range(0, ((height / 2) + 1) / 2)
            .Select(y => Enumerable.Range(0, ((((width / 2) + 1) / 2) + 3) / 4).Select(x => value(x, y)).ToArray())
            .ToArray();

    // Entries 50 and 56 to 60.
    public int GetStep(int band, int x, int y)
    {
        if (!this.HasMap)
        {
            return StepOf(this.Parameters[band]);
        }

        int level = band == 0 ? 3 : 3 - ((band - 1) / 3);
        int rows = 1 << (level - 1);
        int column = x * rows / 4;
        int mean = Enumerable.Range(y * rows, rows).Sum(row => this.Map[Math.Min(row, this.Map.Length - 1)][column]) >> (level - 1);
        (int scale, int offset) = this.Bands[band];
        return (int)Math.Max(1, ((long)StepOf(mean + 4) * scale / 8) + offset);
    }

    private static int StepOf(int parameter) => (int)(((long)StepsTimes64[parameter % 6] << (parameter / 6)) / 64);
}
