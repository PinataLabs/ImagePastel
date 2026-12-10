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
    private readonly int height;

    private readonly int[] parents;
    private readonly int[] values;
    private readonly int[] lowerBounds;

    public TagTree(int width, int height)
    {
        this.width = width;
        this.height = height;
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
            bound = this.ReadNode(ref bits, node, Math.Max(bound, this.lowerBounds[node]), threshold);
        }

        return this.values[leaf] < threshold;
    }

    /// <summary>Gets the leaf's value. Call it only after <see cref="IsBelow"/> returned <see langword="true"/> for the leaf.</summary>
    public int Value(int x, int y) => this.values[(y * this.width) + x];

    /// <summary>Reads a node's bits until its value is known or its bound reaches <paramref name="threshold"/>.</summary>
    /// <param name="bits">The packet header's bits.</param>
    /// <param name="node">The node.</param>
    /// <param name="bound">The bound that the node's ancestors and its own earlier bits prove.</param>
    /// <param name="threshold">The threshold.</param>
    /// <returns>The node's new bound.</returns>
    private int ReadNode(ref PacketBitReader bits, int node, int bound, int threshold)
    {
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
        return bound;
    }

    /// <summary>
    /// A node waiting in the raster scan's queue. Nodes order by raster position, and at one position the
    /// coarser level comes first, so a parent is read before the children it bounds.
    /// </summary>
    private readonly struct PendingNode : IComparable<PendingNode>
    {
        private const int LevelBits = 5;

        private readonly long key;

        public PendingNode(long position, int level) => this.key = (position << LevelBits) | (uint)(MaxLevels - 1 - level);

        public long Position => this.key >> LevelBits;

        public int Level => MaxLevels - 1 - (int)(this.key & ((1 << LevelBits) - 1));

        public int CompareTo(PendingNode other) => this.key.CompareTo(other.key);
    }

    /// <summary>
    /// Finds every leaf of a tree whose value is below a threshold, in raster order. It reads the same bits in
    /// the same order as a call of <see cref="IsBelow"/> for each leaf in raster order.
    /// </summary>
    /// <remarks>
    /// A node whose bound reaches the threshold settles every leaf under it, and none of them reads a bit. The
    /// scan drops such a node without a visit to its leaves. When the thresholds of a tree's scans only grow,
    /// every node the scan does visit reads a bit, or has a known value and a descendant that reads one. The
    /// work is then in proportion to the bits read and the tree's depth, not to the number of leaves.
    /// </remarks>
    public sealed class RasterScan
    {
        private readonly int[] levelStarts = new int[MaxLevels];
        private readonly int[] levelWidths = new int[MaxLevels];

        private PendingNode[] pending = new PendingNode[64];
        private int pendingCount;
        private TagTree tree;
        private int threshold;

        /// <summary>Starts a scan.</summary>
        /// <param name="tree">The tree.</param>
        /// <param name="threshold">The threshold.</param>
        public void Begin(TagTree tree, int threshold)
        {
            this.tree = tree;
            this.threshold = threshold;
            int levels = 0;
            int start = 0;
            for (int w = tree.width, h = tree.height; ; w = (w + 1) >> 1, h = (h + 1) >> 1)
            {
                this.levelStarts[levels] = start;
                this.levelWidths[levels] = w;
                levels++;
                start += w * h;
                if (w == 1 && h == 1)
                {
                    break;
                }
            }

            this.pendingCount = 0;
            this.Push(0, levels - 1);
        }

        /// <summary>Moves to the next leaf whose value is below the threshold.</summary>
        /// <param name="bits">The packet header's bits.</param>
        /// <param name="leaf">The leaf's raster position.</param>
        /// <returns><see langword="false"/> when no leaf is left, or the bits ended.</returns>
        public bool TryNext(ref PacketBitReader bits, out int leaf)
        {
            TagTree tree = this.tree;
            while (this.pendingCount > 0 && !bits.IsExhausted)
            {
                PendingNode next = this.Pop();
                int level = next.Level;
                int position = (int)next.Position;
                int x = position % tree.width;
                int y = position / tree.width;
                int node = this.levelStarts[level] + ((y >> level) * this.levelWidths[level]) + (x >> level);
                int parent = tree.parents[node];
                int bound = Math.Max(parent < 0 ? 0 : tree.lowerBounds[parent], tree.lowerBounds[node]);
                tree.ReadNode(ref bits, node, bound, this.threshold);
                if (tree.values[node] == Unknown)
                {
                    continue;
                }

                if (level == 0)
                {
                    leaf = position;
                    return true;
                }

                long half = 1L << (level - 1);
                for (long childY = y; childY <= y + half && childY < tree.height; childY += half)
                {
                    for (long childX = x; childX <= x + half && childX < tree.width; childX += half)
                    {
                        this.Push((childY * tree.width) + childX, level - 1);
                    }
                }
            }

            leaf = -1;
            return false;
        }

        private void Push(long position, int level)
        {
            if (this.pendingCount == this.pending.Length)
            {
                Array.Resize(ref this.pending, this.pending.Length * 2);
            }

            PendingNode key = new(position, level);
            int i = this.pendingCount++;
            while (i > 0)
            {
                int above = (i - 1) >> 1;
                if (this.pending[above].CompareTo(key) <= 0)
                {
                    break;
                }

                this.pending[i] = this.pending[above];
                i = above;
            }

            this.pending[i] = key;
        }

        private PendingNode Pop()
        {
            PendingNode first = this.pending[0];
            PendingNode last = this.pending[--this.pendingCount];
            int i = 0;
            while (true)
            {
                int below = (2 * i) + 1;
                if (below >= this.pendingCount)
                {
                    break;
                }

                if (below + 1 < this.pendingCount && this.pending[below + 1].CompareTo(this.pending[below]) < 0)
                {
                    below++;
                }

                if (last.CompareTo(this.pending[below]) <= 0)
                {
                    break;
                }

                this.pending[i] = this.pending[below];
                i = below;
            }

            this.pending[i] = last;
            return first;
        }
    }
}
