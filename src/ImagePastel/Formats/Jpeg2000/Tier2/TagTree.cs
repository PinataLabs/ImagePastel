// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Tier2;

/// <summary>
/// A tag tree (T.800 B.10.2): a quad tree over a grid of non-negative values, in which each node holds the
/// minimum of its children. A packet header codes, for one leaf, whether its value is below a threshold, and
/// spends bits only on what earlier queries did not already settle.
/// </summary>
internal sealed class TagTree
{
    private const int Unknown = int.MaxValue;
    private const int MaxLevels = 32;

    private readonly int width;

    // For each node: its parent, its value once known, and the bound that the bits read so far prove its value reaches.
    private readonly int[] parents;
    private readonly int[] values;
    private readonly int[] lowerBounds;

    public TagTree(int width, int height)
    {
        this.width = width;
        int nodes = 0;
        for (int w = width, h = height; ; w = (w + 1) >> 1, h = (h + 1) >> 1)
        {
            nodes += w * h;
            if (w == 1 && h == 1)
            {
                break;
            }
        }

        this.parents = new int[nodes];
        this.values = new int[nodes];
        this.lowerBounds = new int[nodes];
        this.values.AsSpan().Fill(Unknown);

        int levelStart = 0;
        for (int w = width, h = height; w > 1 || h > 1; w = (w + 1) >> 1, h = (h + 1) >> 1)
        {
            int parentStart = levelStart + (w * h);
            int parentWidth = (w + 1) >> 1;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    this.parents[levelStart + (y * w) + x] = parentStart + ((y >> 1) * parentWidth) + (x >> 1);
                }
            }

            levelStart = parentStart;
        }

        this.parents[nodes - 1] = -1;
    }

    /// <summary>Reads the bits that tell whether the leaf's value is below <paramref name="threshold"/>.</summary>
    public bool IsBelow(ref PacketBitReader bits, int x, int y, int threshold)
    {
        Span<int> path = stackalloc int[MaxLevels];
        int depth = 0;
        for (int node = (y * this.width) + x; node >= 0; node = this.parents[node])
        {
            path[depth++] = node;
        }

        // A child's value is at least its parent's, so the bound found for each node carries down to the next.
        int bound = 0;
        int leaf = path[0];
        while (depth > 0)
        {
            int node = path[--depth];
            bound = Math.Max(bound, this.lowerBounds[node]);
            while (bound < threshold && this.values[node] == Unknown)
            {
                if (bits.ReadBit() == 1)
                {
                    this.values[node] = bound;
                }
                else
                {
                    bound++;
                }
            }

            this.lowerBounds[node] = bound;
        }

        return this.values[leaf] < threshold;
    }

    /// <summary>Gets the leaf's value. Call it only after <see cref="IsBelow"/> returned <see langword="true"/> for the leaf.</summary>
    public int Value(int x, int y) => this.values[(y * this.width) + x];
}
