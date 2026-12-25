// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace PinataLabs.ImagePastel.Formats.Jxl.Modular;

/// <summary>
/// Looks up leaves in a deep MA tree without visiting every split above the leaf. A few kilobytes can hold a
/// tree of 2,000 levels, which each sample of the image would walk.
/// </summary>
/// <remarks>
/// A departure from libjxl, which walks the tree. The flattened tree is cut into paths: each goes from its first node to a
/// leaf, always into the child with more nodes. So a lookup changes path at most log2(nodes) times. On a path, the
/// splits on one property that lead on when it is above their value have rising values, and those that lead on when
/// it is not have falling values, as a split outside the range that is left makes the tree invalid. So the first
/// split at which a property leaves the path is found with a binary search, and the first of these over all
/// properties is where the lookup leaves the path. On a path that many samples take, the first split at which a property
/// from an earlier channel leaves it is found for a block of rows at once, as those properties are known beforehand.
/// </remarks>
internal sealed class JxlDeepTree
{
    /// <summary>The number of steps of <see cref="JxlModularPredict.Lookup"/>, of two levels each, from which a tree is deep.</summary>
    public const int MinSteps = 24;

    // The lookups of a path in a block from which it is prepared for the next one: this many, and this part of the samples.
    private const int MinPreparedLookups = 16;
    private const int PreparedPart = 8;

    // The lookups of a path in a block that leave it to each reference property whether to prepare it. Then all are.
    private const int SingleLookups = 8;

    // The most values, of 4 bytes, for the paths that are prepared at a time. Only a palette of many colours comes near it.
    private const int MaxPreparedValues = 1 << 22;

    private readonly Path[] paths;
    private readonly Bounds[] bounds;
    private readonly int[] splitVals;

    // For each split value, its position on its path.
    private readonly int[] positions;

    // For each path, the number of its lookups in this block of rows, and the first position at which a reference
    // property of each sample leaves it, or null if it is not known.
    private readonly int[] lookups;
    private readonly int[][] referenceExits;

    // The paths of this block and of the one before that have reference properties.
    private readonly List<int> usedPaths = new();
    private readonly List<int> preparedPaths = new();
    private readonly Stack<int[]> spareExits = new();
    private JxlReferenceProperties references;

    private JxlDeepTree(Path[] paths, Bounds[] bounds, int[] splitVals, int[] positions)
    {
        this.paths = paths;
        this.bounds = bounds;
        this.splitVals = splitVals;
        this.positions = positions;
        this.lookups = new int[paths.Length];
        this.referenceExits = new int[paths.Length][];
    }

    private enum Side
    {
        /// <summary>The first split of a flattened node, or a leaf.</summary>
        Both,

        /// <summary>The split of the child that is taken above the first split's value.</summary>
        Above,

        /// <summary>The split of the other child.</summary>
        NotAbove,
    }

    /// <summary>Gets the number of paths whose reference properties were looked up for the whole block.</summary>
    public int PreparedPaths => this.preparedPaths.Count;

    /// <summary>Returns whether <paramref name="tree"/> has a leaf at least <see cref="MinSteps"/> steps down.</summary>
    /// <param name="tree">The flattened tree.</param>
    /// <returns><see langword="true"/> if it has.</returns>
    public static bool IsDeep(JxlFlatDecisionNode[] tree)
    {
        if (tree.Length <= 4 * MinSteps)
        {
            return false;
        }

        // Children come after their parent.
        int[] steps = new int[tree.Length];
        for (int i = 0; i < tree.Length; i++)
        {
            if (steps[i] >= MinSteps)
            {
                return true;
            }

            if (tree[i].Property0 >= 0)
            {
                steps.AsSpan((int)tree[i].ChildId, 4).Fill(steps[i] + 1);
            }
        }

        return false;
    }

    /// <summary>Prepares the lookup of <paramref name="tree"/>.</summary>
    /// <param name="tree">The flattened tree, made from a valid tree.</param>
    /// <returns>The lookup.</returns>
    public static JxlDeepTree Create(JxlFlatDecisionNode[] tree)
    {
        int[] sizes = SubtreeSizes(tree);
        List<Path> paths = new();
        List<Bounds> bounds = new();
        List<int> splitVals = new();
        List<int> positions = new();
        List<Split> starts = new() { new Split(0, Side.Both) };
        List<(long Key, int SplitVal)> splits = new();
        for (int i = 0; i < starts.Count; i++)
        {
            // Walk the path, and queue the child off it at each split.
            splits.Clear();
            Split split = starts[i];
            int firstExit = starts.Count;
            while (split.Side != Side.Both || tree[split.Node].Property0 >= 0)
            {
                (int property, int splitVal) = split.Condition(tree);
                Split above = split.Child(tree, above: true);
                Split notAbove = split.Child(tree, above: false);
                if (IsSameLeaf(tree, above, notAbove))
                {
                    // The flattened tree fills the place of a missing split with one between two copies of a leaf. Its value
                    // may break the order of the splits on its property.
                    split = above;
                    continue;
                }

                bool leadsAbove = above.Size(tree, sizes) >= notAbove.Size(tree, sizes);
                splits.Add((((((long)property << 1) | (leadsAbove ? 1L : 0L)) << 32) | (uint)splits.Count, splitVal));
                starts.Add(leadsAbove ? notAbove : above);
                split = leadsAbove ? above : notAbove;
            }

            // Group the splits by property and direction, in the order of the path.
            splits.Sort((a, b) => a.Key.CompareTo(b.Key));
            int firstBounds = bounds.Count;
            int firstReference = -1;
            for (int j = 0; j < splits.Count; j++)
            {
                long group = splits[j].Key >> 32;
                if (j == 0 || group != splits[j - 1].Key >> 32)
                {
                    if (firstReference < 0 && group >> 1 >= JxlModularPredict.NumNonrefProperties)
                    {
                        firstReference = bounds.Count;
                    }

                    bounds.Add(new Bounds((int)(group >> 1), (group & 1) != 0, splitVals.Count, splitVals.Count));
                }

                splitVals.Add(splits[j].SplitVal);
                positions.Add((int)(splits[j].Key & uint.MaxValue));
                Bounds last = bounds[bounds.Count - 1];
                bounds[bounds.Count - 1] = new Bounds(last.Property, last.IsLower, last.Start, splitVals.Count);
            }

            paths.Add(new Path(firstBounds, firstReference < 0 ? bounds.Count : firstReference, bounds.Count, firstExit, split.Node));
        }

        return new JxlDeepTree(paths.ToArray(), bounds.ToArray(), splitVals.ToArray(), positions.ToArray());
    }

    /// <summary>Starts a block of rows.</summary>
    /// <param name="references">The properties from earlier channels, with the block started, or <see langword="null"/> if the tree uses none.</param>
    public void StartBlock(JxlReferenceProperties references)
    {
        this.references = references;
        foreach (int path in this.preparedPaths)
        {
            this.spareExits.Push(this.referenceExits[path]);
            this.referenceExits[path] = null;
        }

        this.preparedPaths.Clear();
        foreach (int path in this.usedPaths)
        {
            // A path that few samples take is left to their lookups.
            if (this.lookups[path] >= MinPreparedLookups
                && references.CanPrepare
                && this.lookups[path] >= references.BlockSamples / PreparedPart
                && (this.preparedPaths.Count + 1L) * references.Stride <= MaxPreparedValues)
            {
                int[] exits = this.spareExits.Count > 0 ? this.spareExits.Pop() : null;
                if (exits == null || exits.Length < references.Stride)
                {
                    exits = new int[references.Stride];
                }

                this.FindReferenceExits(this.paths[path], exits);
                this.referenceExits[path] = exits;
                this.preparedPaths.Add(path);
            }

            this.lookups[path] = 0;
        }

        this.usedPaths.Clear();
    }

    /// <summary>Looks up the leaf of a sample.</summary>
    /// <param name="properties">The properties of the sample. Those from earlier channels are not read.</param>
    /// <param name="x">The column of the sample.</param>
    /// <returns>The index of a leaf with the same content as the one that <see cref="JxlModularPredict.Lookup"/> finds.</returns>
    public int Lookup(int[] properties, int x)
    {
        int[] splitVals = this.splitVals;
        int[] positions = this.positions;
        int pathIndex = 0;
        while (true)
        {
            ref readonly Path path = ref this.paths[pathIndex];
            int firstPosition = int.MaxValue;
            if (path.ReferencesStart < path.BoundsEnd)
            {
                int[] exits = this.referenceExits[pathIndex];
                int lookup = this.lookups[pathIndex]++;
                if (lookup == 0)
                {
                    this.usedPaths.Add(pathIndex);
                }

                firstPosition = exits != null ? exits[this.references.RowStart + x] : this.FindReferenceExit(path, lookup, x);
            }

            for (int i = path.BoundsStart; i < path.ReferencesStart; i++)
            {
                // FindExit, but a call for each property takes a quarter longer.
                Bounds b = this.bounds[i];
                int value = properties[b.Property];
                int low = b.Start;
                int high = b.End - 1;
                if (b.IsLower ? value > splitVals[high] : value <= splitVals[high])
                {
                    continue;
                }

                while (low < high)
                {
                    int middle = (low + high) >> 1;
                    if (b.IsLower ? value > splitVals[middle] : value <= splitVals[middle])
                    {
                        low = middle + 1;
                    }
                    else
                    {
                        high = middle;
                    }
                }

                if (positions[low] < firstPosition)
                {
                    firstPosition = positions[low];
                }
            }

            if (firstPosition == int.MaxValue)
            {
                return path.Leaf;
            }

            pathIndex = path.FirstExit + firstPosition;
        }
    }

    // Returns the first position at which a reference property of a sample leaves a path, or int.MaxValue.
    // The lookup is its number for the path in this block.
    private int FindReferenceExit(in Path path, int lookup, int x)
    {
        JxlReferenceProperties references = this.references;
        ReadOnlySpan<Bounds> tested = this.bounds.AsSpan(path.ReferencesStart, path.BoundsEnd - path.ReferencesStart);
        int firstPosition = int.MaxValue;
        if (lookup < SingleLookups || !references.CanPrepare)
        {
            foreach (ref readonly Bounds b in tested)
            {
                firstPosition = Math.Min(firstPosition, this.FindExit(b, references.Get(b.Property - JxlModularPredict.NumNonrefProperties, x)));
            }

            return firstPosition;
        }

        if (lookup == SingleLookups)
        {
            foreach (ref readonly Bounds b in tested)
            {
                references.Prepare(b.Property - JxlModularPredict.NumNonrefProperties);
            }
        }

        int[] values = references.Values;
        int stride = references.Stride;
        int sample = references.RowStart + x;
        foreach (ref readonly Bounds b in tested)
        {
            firstPosition = Math.Min(firstPosition, this.FindExit(b, values[((b.Property - JxlModularPredict.NumNonrefProperties) * stride) + sample]));
        }

        return firstPosition;
    }

    // Returns the position of the first split at which a value leaves the path, or int.MaxValue.
    private int FindExit(in Bounds b, int value)
    {
        int[] splitVals = this.splitVals;
        int low = b.Start;
        int high = b.End - 1;

        // The last split has the narrowest bound.
        if (b.IsLower ? value > splitVals[high] : value <= splitVals[high])
        {
            return int.MaxValue;
        }

        while (low < high)
        {
            int middle = (low + high) >> 1;
            if (b.IsLower ? value > splitVals[middle] : value <= splitVals[middle])
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return this.positions[low];
    }

    private void FindReferenceExits(in Path path, int[] exits)
    {
        Span<int> first = exits.AsSpan(0, this.references.BlockSamples);
        first.Fill(int.MaxValue);
        for (int i = path.ReferencesStart; i < path.BoundsEnd; i++)
        {
            ref readonly Bounds b = ref this.bounds[i];
            int reference = b.Property - JxlModularPredict.NumNonrefProperties;
            this.references.Prepare(reference);
            ReadOnlySpan<int> values = this.references.Values.AsSpan(reference * this.references.Stride, first.Length);
            int firstSplit = this.positions[b.Start];
            Vector<int> last = new(this.splitVals[b.End - 1]);
            ReadOnlySpan<Vector<int>> vectors = MemoryMarshal.Cast<int, Vector<int>>(values);
            int x = 0;
            for (int k = 0; k < vectors.Length; k++, x += Vector<int>.Count)
            {
                Vector<int> v = vectors[k];
                if (b.IsLower ? Vector.GreaterThanAll(v, last) : Vector.LessThanOrEqualAll(v, last))
                {
                    continue;
                }

                for (int j = x; j < x + Vector<int>.Count; j++)
                {
                    if (first[j] > firstSplit)
                    {
                        first[j] = Math.Min(first[j], this.FindExit(b, values[j]));
                    }
                }
            }

            for (; x < values.Length; x++)
            {
                first[x] = Math.Min(first[x], this.FindExit(b, values[x]));
            }
        }
    }

    private static bool IsSameLeaf(JxlFlatDecisionNode[] tree, Split a, Split b)
    {
        ref readonly JxlFlatDecisionNode x = ref tree[a.Node];
        ref readonly JxlFlatDecisionNode y = ref tree[b.Node];
        return a.Side == Side.Both && b.Side == Side.Both && x.Property0 == -1 && y.Property0 == -1
            && x.ChildId == y.ChildId && x.Predictor == y.Predictor && x.PredictorOffset == y.PredictorOffset && x.Multiplier == y.Multiplier;
    }

    private static int[] SubtreeSizes(JxlFlatDecisionNode[] tree)
    {
        int[] sizes = new int[tree.Length];
        for (int i = tree.Length - 1; i >= 0; i--)
        {
            sizes[i] = 1;
            if (tree[i].Property0 >= 0)
            {
                foreach (int size in sizes.AsSpan((int)tree[i].ChildId, 4))
                {
                    sizes[i] += size;
                }
            }
        }

        return sizes;
    }

    private readonly struct Path
    {
        public Path(int boundsStart, int referencesStart, int boundsEnd, int firstExit, int leaf)
        {
            this.BoundsStart = boundsStart;
            this.ReferencesStart = referencesStart;
            this.BoundsEnd = boundsEnd;
            this.FirstExit = firstExit;
            this.Leaf = leaf;
        }

        public int BoundsStart { get; }

        /// <summary>Gets the index of the first bounds of a property from an earlier channel, which come last.</summary>
        public int ReferencesStart { get; }

        public int BoundsEnd { get; }

        /// <summary>Gets the path that starts at the child off this one at its first split. Those of the next splits follow.</summary>
        public int FirstExit { get; }

        public int Leaf { get; }
    }

    // The splits of a path on one property that lead on in the same direction.
    private readonly struct Bounds
    {
        public Bounds(int property, bool isLower, int start, int end)
        {
            this.Property = property;
            this.IsLower = isLower;
            this.Start = start;
            this.End = end;
        }

        public int Property { get; }

        /// <summary>Gets a value indicating whether the path goes on while the property is above the split values.</summary>
        public bool IsLower { get; }

        public int Start { get; }

        public int End { get; }
    }

    // One of the three splits of a flattened node.
    private readonly struct Split
    {
        public Split(int node, Side side)
        {
            this.Node = node;
            this.Side = side;
        }

        public int Node { get; }

        public Side Side { get; }

        public (int Property, int SplitVal) Condition(JxlFlatDecisionNode[] tree)
        {
            ref readonly JxlFlatDecisionNode node = ref tree[this.Node];
            return this.Side switch
            {
                Side.Above => (node.Properties0, node.SplitVals0),
                Side.NotAbove => (node.Properties1, node.SplitVals1),
                _ => (node.Property0, node.SplitVal0),
            };
        }

        public Split Child(JxlFlatDecisionNode[] tree, bool above)
        {
            int child = (int)tree[this.Node].ChildId + (above ? 0 : 1);
            return this.Side switch
            {
                Side.Above => new Split(child, Side.Both),
                Side.NotAbove => new Split(child + 2, Side.Both),
                _ => new Split(this.Node, above ? Side.Above : Side.NotAbove),
            };
        }

        public int Size(JxlFlatDecisionNode[] tree, int[] sizes)
            => this.Side == Side.Both
                ? sizes[this.Node]
                : this.Child(tree, above: true).Size(tree, sizes) + this.Child(tree, above: false).Size(tree, sizes);
    }
}
