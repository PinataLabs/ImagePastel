// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jxl.Modular;

/// <summary>
/// Tells for which channels the property W + N - NW is clamped to a small range. For all others it wraps at 32 bits.
/// </summary>
/// <remarks>
/// <para>
/// It is clamped if, once the splits on the channel and the group are resolved, the tree splits only on that property,
/// with split values from <see cref="Min"/> - 1 to <see cref="Max"/> - 1, and every leaf is the plain gradient
/// predictor. The rule was found by decoding made-up files with djxl 0.12.0. It matters only if the sum does not fit
/// in 32 bits, as with float samples of 2.0 and more, or if a split value is <see cref="Min"/> - 1.
/// </para>
/// <para>
/// A small file can have hundreds of thousands of nodes and tens of thousands of streams, so the tree is not walked for
/// each channel. It is walked once, for the rectangles of channels and groups that reach a node that rules out the
/// clamping. A segment tree over the groups holds them, so the time for a channel grows only with the logarithm of
/// their number, whatever the order of the streams.
/// </para>
/// </remarks>
internal sealed class JxlClampedGradient
{
    /// <summary>The smallest value of the clamped property.</summary>
    public const int Min = -8192;

    /// <summary>The largest value of the clamped property.</summary>
    public const int Max = 8191;

    // Groups in one run reach the same areas. This is the first group of each run, in order. Null if none is clamped.
    private readonly int[] runs;

    // The segment tree: node 1 is the root, the children of node i are 2i and 2i + 1, and run r is node runs.Length + r.
    // The channels of node i that wrap are those from firstRange[i] to before firstRange[i + 1], in order and apart.
    private readonly int[] firstRange;
    private readonly (int First, int Last)[] ranges;

    // The nodes above the run of the last group that have ranges.
    private readonly List<int> path = new();
    private int pathGroup = -1;

    // The last answer, and the channels around the last one of that group that have the same answer.
    private bool isClamped;
    private int firstChannel;
    private int lastChannel;

    /// <summary>Initializes a new instance of the <see cref="JxlClampedGradient"/> class.</summary>
    /// <param name="tree">A valid tree.</param>
    public JxlClampedGradient(List<JxlPropertyDecisionNode> tree)
    {
        List<Area> wrapped = FindWrapped(tree);
        if (wrapped == null)
        {
            return;
        }

        wrapped.Sort((a, b) => a.FirstChannel.CompareTo(b.FirstChannel));
        this.runs = FindRuns(wrapped);

        // Count the ranges of each node, then store them. Both passes join the ranges that touch.
        int nodes = 2 * this.runs.Length;
        int[] next = new int[nodes];
        int[] last = new int[nodes];
        Array.Fill(last, -2);
        this.VisitNodes(wrapped, (node, area) =>
        {
            next[node] += area.FirstChannel - 1 > last[node] ? 1 : 0;
            last[node] = Math.Max(last[node], area.LastChannel);
        });

        this.firstRange = new int[nodes + 1];
        for (int i = 0; i < nodes; i++)
        {
            this.firstRange[i + 1] = this.firstRange[i] + next[i];
            next[i] = this.firstRange[i];
        }

        this.ranges = new (int First, int Last)[this.firstRange[nodes]];
        Array.Fill(last, -2);
        this.VisitNodes(wrapped, (node, area) =>
        {
            if (area.FirstChannel - 1 > last[node])
            {
                this.ranges[next[node]++].First = area.FirstChannel;
            }

            last[node] = Math.Max(last[node], area.LastChannel);
            this.ranges[next[node] - 1].Last = last[node];
        });
    }

    /// <summary>Clamps the property.</summary>
    /// <param name="gradient">W + N - NW.</param>
    /// <returns>The clamped value.</returns>
    public static int Clamp(long gradient) => (int)Math.Min(Math.Max(gradient, Min), Max);

    /// <summary>Returns whether the property is clamped in a channel. It is fastest for neighbouring channels of one group.</summary>
    /// <param name="channel">The index of the channel.</param>
    /// <param name="groupId">The id of its stream.</param>
    /// <returns><see langword="true"/> if it is.</returns>
    public bool Contains(int channel, int groupId)
    {
        if (this.runs == null)
        {
            return false;
        }

        if (groupId != this.pathGroup)
        {
            this.SelectGroup(groupId);
        }

        if (channel < this.firstChannel || channel > this.lastChannel)
        {
            this.SelectChannel(channel);
        }

        return this.isClamped;
    }

    // Returns null if all channels wrap.
    private static List<Area> FindWrapped(List<JxlPropertyDecisionNode> tree)
    {
        List<Area> wrapped = new();
        Stack<(int Node, Area Area)> pending = new();
        pending.Push((0, Area.All));
        bool testsGradient = false;
        while (pending.Count > 0)
        {
            (int index, Area area) = pending.Pop();
            JxlPropertyDecisionNode node = tree[index];
            if (node.Property is 0 or 1)
            {
                Push((int)node.LChild, area.Above(node.Property, node.SplitVal));
                Push((int)node.RChild, area.NotAbove(node.Property, node.SplitVal));
            }
            else if (node.Property == JxlModularPredict.GradientProp && node.SplitVal is >= Min - 1 and < Max)
            {
                testsGradient = true;
                Push((int)node.LChild, area);
                Push((int)node.RChild, area);
            }
            else if (node.Property != -1 || node.Predictor != JxlPredictor.Gradient || node.PredictorOffset != 0 || node.Multiplier != 1)
            {
                if (area.IsAll)
                {
                    return null;
                }

                wrapped.Add(area);
            }
        }

        return testsGradient ? wrapped : null;

        void Push(int node, Area area)
        {
            if (!area.IsEmpty)
            {
                pending.Push((node, area));
            }
        }
    }

    private static int[] FindRuns(List<Area> areas)
    {
        List<int> starts = new((2 * areas.Count) + 1) { 0 };
        foreach (Area area in areas)
        {
            starts.Add(area.FirstGroup);
            if (area.LastGroup != int.MaxValue)
            {
                starts.Add(area.LastGroup + 1);
            }
        }

        starts.Sort();
        int count = 1;
        for (int i = 1; i < starts.Count; i++)
        {
            if (starts[i] != starts[count - 1])
            {
                starts[count++] = starts[i];
            }
        }

        starts.RemoveRange(count, starts.Count - count);
        return starts.ToArray();
    }

    // Calls visit for the few nodes that together have the runs of the area, for each area.
    private void VisitNodes(List<Area> areas, Action<int, Area> visit)
    {
        int count = this.runs.Length;
        foreach (Area area in areas)
        {
            int left = count + Array.BinarySearch(this.runs, area.FirstGroup);
            int right = area.LastGroup == int.MaxValue ? 2 * count : count + Array.BinarySearch(this.runs, area.LastGroup + 1);
            for (; left < right; left >>= 1, right >>= 1)
            {
                if ((left & 1) != 0)
                {
                    visit(left++, area);
                }

                if ((right & 1) != 0)
                {
                    visit(--right, area);
                }
            }
        }
    }

    private void SelectGroup(int groupId)
    {
        this.pathGroup = groupId;
        this.lastChannel = -1;
        this.path.Clear();
        int run = Array.BinarySearch(this.runs, groupId);
        for (int node = this.runs.Length + (run < 0 ? ~run - 1 : run); node > 0; node >>= 1)
        {
            if (this.firstRange[node] != this.firstRange[node + 1])
            {
                this.path.Add(node);
            }
        }
    }

    private void SelectChannel(int channel)
    {
        this.isClamped = true;
        this.firstChannel = 0;
        this.lastChannel = int.MaxValue;
        foreach (int node in this.path)
        {
            // Find the first range that does not end before the channel.
            int low = this.firstRange[node];
            int high = this.firstRange[node + 1];
            while (low < high)
            {
                int middle = (low + high) >> 1;
                if (this.ranges[middle].Last < channel)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            if (low < this.firstRange[node + 1])
            {
                (int first, int last) = this.ranges[low];
                if (first <= channel)
                {
                    this.isClamped = false;
                    this.firstChannel = first;
                    this.lastChannel = last;
                    return;
                }

                this.lastChannel = Math.Min(this.lastChannel, first - 1);
            }

            if (low > this.firstRange[node])
            {
                this.firstChannel = Math.Max(this.firstChannel, this.ranges[low - 1].Last + 1);
            }
        }
    }

    // A rectangle of channels and groups.
    private readonly struct Area
    {
        public Area(int firstChannel, int lastChannel, int firstGroup, int lastGroup)
        {
            this.FirstChannel = firstChannel;
            this.LastChannel = lastChannel;
            this.FirstGroup = firstGroup;
            this.LastGroup = lastGroup;
        }

        public static Area All => new(0, int.MaxValue, 0, int.MaxValue);

        public int FirstChannel { get; }

        public int LastChannel { get; }

        public int FirstGroup { get; }

        public int LastGroup { get; }

        public bool IsAll => this.FirstChannel == 0 && this.LastChannel == int.MaxValue && this.FirstGroup == 0 && this.LastGroup == int.MaxValue;

        public bool IsEmpty => this.FirstChannel > this.LastChannel || this.FirstGroup > this.LastGroup;

        // A valid tree has no split at int.MaxValue, so the next value exists.
        public Area Above(int property, int splitVal)
            => property == 0
                ? new(Math.Max(this.FirstChannel, splitVal + 1), this.LastChannel, this.FirstGroup, this.LastGroup)
                : new(this.FirstChannel, this.LastChannel, Math.Max(this.FirstGroup, splitVal + 1), this.LastGroup);

        public Area NotAbove(int property, int splitVal)
            => property == 0
                ? new(this.FirstChannel, Math.Min(this.LastChannel, splitVal), this.FirstGroup, this.LastGroup)
                : new(this.FirstChannel, this.LastChannel, this.FirstGroup, Math.Min(this.LastGroup, splitVal));
    }
}
