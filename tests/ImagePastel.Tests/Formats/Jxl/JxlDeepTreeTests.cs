// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jxl.Modular;
using PinataLabs.ImagePastel.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>The lookup of deep MA trees must find the leaves that walking the tree finds.</summary>
[Trait("Format", "Jxl")]
public class JxlDeepTreeTests
{
    private const int GroupId = 5;

    [Theory]
    [InlineData(8, false)]
    [InlineData(200, true)]
    [InlineData(2000, true)]
    public void IsDeep_ChainOfSplits_OnlyIfItIsLong(int splits, bool deep)
    {
        JxlFlatDecisionNode[] tree = RandomTree(new Random(1), splits, chainOdds: 1, properties: 1);

        Assert.Equal(deep, JxlDeepTree.IsDeep(tree));
    }

    [Theory]
    [InlineData(1, 0.98)]
    [InlineData(2, 0.98)]
    [InlineData(JxlModularPredict.NumNonrefProperties + 8, 0.98)]
    [InlineData(JxlModularPredict.NumNonrefProperties + 8, 0.9)]
    [InlineData(4, 1.0)]
    public void Lookup_RandomDeepTree_FindsTheLeafOfAPlainLookup(int properties, double chainOdds)
    {
        const int References = 10;
        Random random = new(properties);
        int deepTrees = 0;
        int preparedPaths = 0;
        for (int i = 0; i < 40; i++)
        {
            JxlFlatDecisionNode[] tree = RandomTree(random, random.Next(200, 1200), chainOdds, properties);
            if (!JxlDeepTree.IsDeep(tree))
            {
                continue;
            }

            const int Width = 50;
            const int Height = 40;
            JxlDeepTree deepTree = JxlDeepTree.Create(tree);
            JxlDeepTreeLookup lookup = JxlDeepTreeLookup.Create(tree, Width * Height);
            deepTrees++;

            // Near the split values of a randomly chosen split, as most of the range is outside them.
            int Value() => random.Next(4) == 0 ? random.Next(-3000, 3000) : tree[random.Next(tree.Length)].SplitVal0 + random.Next(-1, 2);
            using JxlModularImage image = CreateImage(Width, Height, References + 1, Value);

            // The sample of each channel before the last, from the first one on.
            JxlReferenceProperties references = new(Enumerable.Range(0, References).Select(c => ((References - 1 - c) * JxlModularPredict.ExtraPropsPerChannel) + 1).ToArray());
            references.StartChannel(new JxlEarlierChannels(image), References);
            int[] values = new int[JxlModularPredict.NumNonrefProperties];
            int[] allValues = new int[JxlModularPredict.NumNonrefProperties + References];
            values[1] = GroupId;
            for (int y = 0; y < Height; y++)
            {
                if (references.StartRow(y))
                {
                    deepTree.StartBlock(references);
                    lookup.StartBlock(references);
                    preparedPaths += deepTree.PreparedPaths;
                }

                for (int x = 0; x < Width; x++)
                {
                    for (int p = JxlModularPredict.NumStaticProperties; p < values.Length; p++)
                    {
                        values[p] = Value();
                    }

                    values.CopyTo(allValues, 0);
                    for (int c = 0; c < References; c++)
                    {
                        allValues[values.Length + c] = image.Channel[c].Row(y)[x];
                    }

                    uint expected = JxlModularPredict.Lookup(tree, allValues).ChildId;
                    Assert.Equal(expected, tree[deepTree.Lookup(values, x)].ChildId);
                    Assert.Equal(expected, tree[lookup.Lookup(values, x)].ChildId);
                }
            }
        }

        Assert.True(deepTrees > 30, $"Only {deepTrees} trees were deep.");
        Assert.Equal(properties > JxlModularPredict.NumNonrefProperties - JxlModularPredict.NumStaticProperties, preparedPaths > 100);
    }

    // The tree for all channels, with the splits on the channel and the group left in it, against one filtered for each.
    [Theory]
    [InlineData(1.0)]
    [InlineData(0.98)]
    [InlineData(0.9)]
    [InlineData(0.5)]
    public void SharedTree_RandomChannelsAndGroups_FindsTheLeafOfTheFilteredTree(double chainOdds)
    {
        Random random = new(7);
        int[] values = new int[64];
        HashSet<int> leaves = new();
        int deepTrees = 0;
        for (int i = 0; i < 40; i++)
        {
            List<JxlPropertyDecisionNode> splits = RandomSplits(random, random.Next(200, 1200), chainOdds, 0, JxlModularPredict.NumNonrefProperties);
            JxlFlatDecisionNode[] shared = JxlModularDecoder.FilterTree(splits, default, out _, out _);
            JxlDeepTree deepTree = JxlDeepTree.Create(shared);
            deepTrees += JxlDeepTree.IsDeep(shared) ? 1 : 0;
            for (int j = 0; j < 40; j++)
            {
                values[0] = splits[random.Next(splits.Count)].SplitVal + random.Next(-1, 2);
                values[1] = splits[random.Next(splits.Count)].SplitVal + random.Next(-1, 2);
                JxlFlatDecisionNode[] filtered = JxlModularDecoder.FilterTree(splits, values.AsSpan(0, 2), out _, out _);
                for (int k = 0; k < 50; k++)
                {
                    for (int p = 2; p < values.Length; p++)
                    {
                        values[p] = random.Next(4) == 0 ? random.Next(-3000, 3000) : splits[random.Next(splits.Count)].SplitVal + random.Next(-1, 2);
                    }

                    uint expected = JxlModularPredict.Lookup(filtered, values).ChildId;
                    Assert.Equal(expected, JxlModularPredict.Lookup(shared, values).ChildId);
                    Assert.Equal(expected, shared[deepTree.Lookup(values, 0)].ChildId);
                    leaves.Add((int)expected);
                }
            }
        }

        Assert.True(leaves.Count > 20, $"Only {leaves.Count} leaves were found.");
        Assert.True(deepTrees > 20 || chainOdds < 0.9, $"Only {deepTrees} trees were deep.");
    }

    [Fact]
    public void ContextTree_SharesOneTreeAmongSmallChannelsOnly()
    {
        List<JxlPropertyDecisionNode> splits = RandomSplits(new Random(1), 200, 1, 0, 8);
        JxlContextTree tree = new(splits, new byte[splits.Count]);

        JxlChannelTree small = tree.ForChannel(0, GroupId, 1);

        Assert.True(small.IsShared);
        Assert.Same(small, tree.ForChannel(3, GroupId + 1, 100));
        Assert.False(tree.ForChannel(0, GroupId, 100 * splits.Count).IsShared);
        Assert.NotSame(tree.ForChannel(0, GroupId, 100 * splits.Count), tree.ForChannel(0, GroupId, 100 * splits.Count));
    }

    // A small channel, or one whose samples leave the tree near its root, must not pay for the faster lookup.
    [Theory]
    [InlineData(1, true, false)]
    [InlineData(79, true, false)]
    [InlineData(81, true, false)]
    [InlineData(1024, true, true)]
    [InlineData(100_000, false, false)]
    public void DeepTreeLookup_IsBuiltOnlyIfTheChannelMakesUpForIt(int samples, bool deepSamples, bool built)
    {
        // Each split of property 2 above 0 leads on from the values above it.
        List<JxlPropertyDecisionNode> splits = new();
        const int Levels = 1000;
        for (uint i = 0; i < Levels; i++)
        {
            splits.Add(new(JxlModularPredict.NumStaticProperties, (int)i, (2 * i) + 2, (2 * i) + 1, JxlPredictor.Zero, 0, 1));
            splits.Add(new(-1, 0, i, 0, JxlPredictor.Zero, 0, 1));
        }

        splits.Add(new(-1, 0, Levels, 0, JxlPredictor.Zero, 0, 1));
        JxlFlatDecisionNode[] tree = JxlModularDecoder.FilterTree(splits, new[] { 0, GroupId }, out _, out _);
        JxlDeepTreeLookup lookup = JxlDeepTreeLookup.Create(tree, samples);
        int[] values = new int[64];
        values[JxlModularPredict.NumStaticProperties] = deepSamples ? int.MaxValue : 0;

        for (int i = 0; i < samples; i++)
        {
            lookup?.Lookup(values, 0);
        }

        Assert.Equal(built, lookup?.IsBuilt ?? false);
    }

    // The exits of every path for a palette of a million colours would take far more memory than the palette.
    [Theory]
    [InlineData(1024, 4, 1024)]
    [InlineData(1 << 21, 2, 1024)]
    [InlineData(100_000, 0, 1)]
    public void StartBlock_WideChannel_PreparesOnlyAsManyPathsAsMayTakeMemory(int width, int prepared, int limitMegabytes)
    {
        // A sample of zeros leaves path i, which is the larger subtree, at its first split. Each is on another property.
        const int Paths = 4;
        List<JxlPropertyDecisionNode> splits = new();
        for (int i = 0; i < Paths; i++)
        {
            int chain = 100 << (Paths - i);
            uint next = (uint)(splits.Count + (2 * chain) + 2);
            splits.Add(new(JxlModularPredict.NumNonrefProperties + i, 0, (uint)splits.Count + 1, next, JxlPredictor.Zero, 0, 1));
            for (int j = 0; j < chain; j++)
            {
                uint child = (uint)splits.Count + 1;
                splits.Add(new(JxlModularPredict.NumNonrefProperties + i, j + 1, child + 1, child, JxlPredictor.Zero, 0, 1));
                splits.Add(new(-1, 0, 0, 0, JxlPredictor.Left, 0, 1));
            }

            splits.Add(new(-1, 0, 0, 0, JxlPredictor.Left, 0, 1));
        }

        splits.Add(new(-1, 0, 0, 0, JxlPredictor.Zero, 0, 1));
        JxlFlatDecisionNode[] tree = JxlModularDecoder.FilterTree(splits, new[] { 0, GroupId }, out _, out _);
        JxlDeepTree deepTree = JxlDeepTree.Create(tree);
        JxlReferenceProperties references = new(new[] { 0, 1, 2, 3 });
        using JxlModularImage image = JxlModularImage.Create(MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = limitMegabytes }), width, 2, 8, 1);
        references.StartChannel(new JxlEarlierChannels(image), 0);
        int[] properties = new int[JxlModularPredict.NumNonrefProperties];
        for (int y = 0; y < 2; y++)
        {
            Assert.True(references.StartRow(y));
            deepTree.StartBlock(references);
            Assert.Equal(y == 0 ? 0 : prepared, deepTree.PreparedPaths);
            for (int x = 0; x < width; x++)
            {
                if (tree[deepTree.Lookup(properties, x)].Predictor != JxlPredictor.Zero)
                {
                    Assert.Fail($"Sample {x} of row {y} has the wrong leaf.");
                }
            }
        }

        Assert.Equal(prepared > 0, references.Values.Length > 0);
    }

    private static JxlModularImage CreateImage(int width, int height, int channels, Func<int> value)
    {
        JxlModularImage image = JxlModularImage.Create(Configuration.Default.MemoryAllocator, width, height, 8, channels);
        foreach (JxlModularChannel channel in image.Channel)
        {
            for (int y = 0; y < height; y++)
            {
                foreach (ref int sample in channel.Row(y))
                {
                    sample = value();
                }
            }
        }

        return image;
    }

    private static JxlFlatDecisionNode[] RandomTree(Random random, int splits, double chainOdds, int properties)
        => JxlModularDecoder.FilterTree(RandomSplits(random, splits, chainOdds, JxlModularPredict.NumStaticProperties, properties), new[] { 0, GroupId }, out _, out _);

    // A valid tree: every split narrows the range of its property. The chance that only one child of a split is split again is chainOdds.
    private static List<JxlPropertyDecisionNode> RandomSplits(Random random, int splits, double chainOdds, int firstProperty, int properties)
    {
        List<JxlPropertyDecisionNode> tree = new();
        Queue<(int Splits, Dictionary<int, (int First, int Last)> Ranges)> pending = new();
        pending.Enqueue((splits, new Dictionary<int, (int First, int Last)>()));
        uint leaves = 0;
        while (pending.Count > 0)
        {
            (int count, Dictionary<int, (int First, int Last)> ranges) = pending.Dequeue();
            int property = firstProperty + random.Next(properties);
            (int first, int last) = ranges.TryGetValue(property, out (int First, int Last) range) ? range : (-3000, 3000);
            if (count == 0 || first == last)
            {
                tree.Add(new(-1, 0, leaves++, 0, JxlPredictor.Zero, 0, 1));
                continue;
            }

            // Near one end of the range, so that a chain can be long.
            int splitVal = random.Next(2) == 0 ? Math.Min(first + random.Next(3), last - 1) : Math.Max(last - 1 - random.Next(3), first);
            uint firstChild = (uint)(tree.Count + pending.Count + 1);
            tree.Add(new(property, splitVal, firstChild, firstChild + 1, JxlPredictor.Zero, 0, 1));

            Dictionary<int, (int First, int Last)> above = new(ranges) { [property] = (splitVal + 1, last) };
            Dictionary<int, (int First, int Last)> notAbove = new(ranges) { [property] = (first, splitVal) };
            int aboveCount = random.NextDouble() < chainOdds
                ? (last - splitVal > splitVal - first ? count - 1 : 0)
                : random.Next(count);
            pending.Enqueue((aboveCount, above));
            pending.Enqueue((count - 1 - aboveCount, notAbove));
        }

        return tree;
    }
}
