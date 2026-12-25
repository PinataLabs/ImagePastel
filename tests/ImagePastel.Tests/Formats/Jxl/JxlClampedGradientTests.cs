// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jxl.Entropy;
using PinataLabs.ImagePastel.Formats.Jxl.Modular;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>Which channels clamp W + N - NW, against the tree that is left for each once its static splits are resolved.</summary>
[Trait("Format", "Jxl")]
public class JxlClampedGradientTests
{
    private const int ChannelProperty = 0;
    private const int GroupProperty = 1;

    [Theory]
    [InlineData(0L, 0)]
    [InlineData(8191L, 8191)]
    [InlineData(8192L, 8191)]
    [InlineData(1L << 32, 8191)]
    [InlineData(-8192L, -8192)]
    [InlineData(-8193L, -8192)]
    [InlineData(-3L << 31, -8192)]
    public void Clamp_LimitsTheRange(long gradient, int expected) => Assert.Equal(expected, JxlClampedGradient.Clamp(gradient));

    [Fact]
    public void Contains_RandomTrees_IsWhatTheTreeOfTheChannelSays()
    {
        Random random = new(508);
        int[] counts = new int[2];
        int mixedTrees = 0;
        for (int i = 0; i < 3000; i++)
        {
            // Some trees are large and tell many groups apart.
            int groups = i % 10 == 0 ? 300 : 12;
            List<JxlPropertyDecisionNode> tree = RandomTree(random, random.Next(1, 3 * groups), groups, random.Next(3) * 0.03);
            JxlClampedGradient clamped = new(tree);
            HashSet<bool> answers = new();
            for (int j = 0; j < 100; j++)
            {
                // Most groups come several times in a row, as in a file.
                int group = random.Next(5) == 0 ? random.Next(groups) : j / 10;
                int channel = random.Next(12);
                bool expected = IsClamped(tree, 0, channel, group);
                Assert.Equal(expected, clamped.Contains(channel, group));
                counts[expected ? 1 : 0]++;
                answers.Add(expected);
            }

            mixedTrees += answers.Count - 1;
        }

        Assert.True(counts.Min() > 20_000 && mixedTrees > 300, $"{counts[0]} wrapped, {counts[1]} clamped, {mixedTrees} trees with both.");
    }

    // W + N - NW of the last sample is -20,000. A clamped one is above the split, so it has the other context.
    [Theory]
    [InlineData(-8193, 0)]
    [InlineData(-8194, 1)]
    public void Encoder_UsesTheContextOfTheDecoder(int splitVal, int context)
    {
        List<JxlPropertyDecisionNode> tree = JxlModularEncoder.TokenizeTree(
            new() { new(JxlModularPredict.GradientProp, splitVal, 1, 2, JxlPredictor.Zero, 0, 1), Leaf(JxlPredictor.Gradient), Leaf(JxlPredictor.Gradient) },
            new List<JxlToken>());
        using JxlModularImage image = JxlModularImage.Create(Configuration.Default.MemoryAllocator, 2, 2, 16, 1);
        image.Channel[0].Row(0)[0] = 20_000;
        List<JxlToken> tokens = new();

        JxlModularEncoder.ModularCompress(image, new JxlModularOptions(), 0, tree, new JxlClampedGradient(tree), new JxlGroupHeader(), tokens, CancellationToken.None);

        Assert.Equal(4, tokens.Count);
        Assert.Equal((uint)context, tokens[3].Context);
    }

    private static bool IsClamped(List<JxlPropertyDecisionNode> tree, int index, int channel, int group)
    {
        JxlPropertyDecisionNode node = tree[index];
        switch (node.Property)
        {
            case -1:
                return node.Predictor == JxlPredictor.Gradient && node.PredictorOffset == 0 && node.Multiplier == 1;
            case ChannelProperty:
            case GroupProperty:
                bool isAbove = (node.Property == ChannelProperty ? channel : group) > node.SplitVal;
                return IsClamped(tree, (int)(isAbove ? node.LChild : node.RChild), channel, group);
            case JxlModularPredict.GradientProp:
                return node.SplitVal is >= -8193 and <= 8190
                    && IsClamped(tree, (int)node.LChild, channel, group)
                    && IsClamped(tree, (int)node.RChild, channel, group);
            default:
                return false;
        }
    }

    // Breadth first, with a gradient split at the root. The chance that a node rules out the clamping is oddOdds.
    private static List<JxlPropertyDecisionNode> RandomTree(Random random, int splits, int groups, double oddOdds)
    {
        List<JxlPropertyDecisionNode> tree = new();
        Queue<int> pending = new(new[] { splits });
        while (pending.Count > 0)
        {
            int count = pending.Dequeue() - 1;
            bool isOdd = random.NextDouble() < oddOdds;
            if (count < 0)
            {
                tree.Add(random.Next(3) switch
                {
                    0 when isOdd => Leaf(JxlPredictor.Left),
                    1 when isOdd => new(-1, 0, 0, 0, JxlPredictor.Gradient, 1, 1),
                    2 when isOdd => new(-1, 0, 0, 0, JxlPredictor.Gradient, 0, 2),
                    _ => Leaf(JxlPredictor.Gradient),
                });
                continue;
            }

            int property = tree.Count == 0 ? JxlModularPredict.GradientProp : random.Next(5) switch { 0 or 1 => ChannelProperty, 2 => GroupProperty, _ => JxlModularPredict.GradientProp };
            int splitVal = property < JxlModularPredict.NumStaticProperties ? random.Next(property == GroupProperty ? groups : 12) : random.Next(-8193, 8191);
            if (isOdd)
            {
                (property, splitVal) = random.Next(3) switch { 0 => (property, splitVal), 1 => (JxlModularPredict.GradientProp, random.Next(2) == 0 ? 8191 : -8194), _ => (JxlModularPredict.WPProp, 0) };
            }

            uint child = (uint)(tree.Count + pending.Count + 1);
            tree.Add(new(property, splitVal, child, child + 1, JxlPredictor.Zero, 0, 1));
            int above = random.Next(count + 1);
            pending.Enqueue(above);
            pending.Enqueue(count - above);
        }

        return tree;
    }

    private static JxlPropertyDecisionNode Leaf(JxlPredictor predictor) => new(-1, 0, 0, 0, predictor, 0, 1);
}
