// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jxl.Modular;
using PinataLabs.ImagePastel.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>The properties from earlier channels, found for a sample or prepared for a block of rows, must be those that the encoder finds for each row.</summary>
[Trait("Format", "Jxl")]
public class JxlReferencePropertiesTests
{
    // The property tests of a tree, in this order: channels 1 and 3 back, and one further back than there are channels.
    private static readonly int[] Tested = { 0, 1, 2, 3, 11, 10, 9, 8, 17, 18 };

    [Theory]
    [InlineData(1, 1)]
    [InlineData(300, 1)]
    [InlineData(1, 700)]
    [InlineData(2, 300)]
    [InlineData(7, 80)]
    [InlineData(85, 41)]
    [InlineData(128, 41)]
    [InlineData(255, 41)]
    [InlineData(256, 41)]
    [InlineData(300, 41)]
    public void Get_AllKindsOfProperty_GivesTheValuesOfPrecomputeReferences(int width, int height)
    {
        const int Channels = 4;
        const int Properties = 5 * JxlModularPredict.ExtraPropsPerChannel;
        Random random = new(width);
        using JxlModularImage image = JxlModularImage.Create(Configuration.Default.MemoryAllocator, width, height, 8, Channels);
        for (int y = 0; y < height; y++)
        {
            // Rows with equal properties need two equal rows above them, in all channels.
            bool isCopy = y > 0 && random.Next(4) != 0;
            for (int c = 0; c < Channels; c++)
            {
                Span<int> row = image.Channel[c].Row(y);
                if (isCopy)
                {
                    image.Channel[c].Row(y - 1).CopyTo(row);
                    continue;
                }

                foreach (ref int sample in row)
                {
                    sample = random.Next(6) switch
                    {
                        0 => int.MinValue + random.Next(2),
                        1 => int.MaxValue - random.Next(2),
                        2 => random.Next(int.MinValue, int.MaxValue),
                        _ => random.Next(-3, 4),
                    };
                }
            }
        }

        JxlReferenceProperties references = CreateTree().References;
        JxlReferenceProperties prepared = CreateTree().References;
        references.StartChannel(new JxlEarlierChannels(image), Channels - 1);
        prepared.StartChannel(new JxlEarlierChannels(image), Channels - 1);
        int[] expected = new int[Properties * width];
        int[] expectedAbove = new int[Properties * width];
        int end = 0;
        int equalRows = 0;

        Assert.Equal(Tested.Length, references.Count);
        for (int y = 0; y < height; y++)
        {
            Assert.Equal(y == end, references.StartRow(y));
            Assert.Equal(y == end, prepared.StartRow(y));
            if (y == end)
            {
                end += references.BlockSamples / width;
                for (int p = 0; p < Tested.Length; p++)
                {
                    prepared.Prepare(p);
                }
            }

            (expected, expectedAbove) = (expectedAbove, expected);
            JxlModularPredict.PrecomputeReferences(image.Channel[Channels - 1], y, image, Channels - 1, expected, Properties);
            bool equal = true;
            for (int p = 0; p < Tested.Length; p++)
            {
                for (int x = 0; x < width; x++)
                {
                    int value = expected[(x * Properties) + Tested[p]];
                    Assert.Equal(value, references.Get(p, x));
                    Assert.Equal(value, prepared.Values[(p * prepared.Stride) + prepared.RowStart + x]);
                    equal &= value == expectedAbove[(x * Properties) + Tested[p]];
                }
            }

            if (y > 0)
            {
                Assert.Equal(equal, references.EqualsRowAbove());
                equalRows += equal ? 1 : 0;
            }
        }

        Assert.Equal(height, end);
        Assert.True(equalRows > height / 4 || height == 1, $"Only {equalRows} rows were equal.");
    }

    // The differences to the sample above are -3,000,000,000 and 1,294,967,296, which are equal in 32 bits. Their absolute values are not.
    [Theory]
    [InlineData(new[] { 3 }, true)]
    [InlineData(new[] { 2 }, false)]
    [InlineData(new[] { 2, 3 }, false)]
    public void EqualsRowAbove_DifferencesThatWrapToTheSameValue_ComparesTheAbsoluteValues(int[] tested, bool expected)
    {
        using JxlModularImage image = JxlModularImage.Create(Configuration.Default.MemoryAllocator, 1, 3, 8, 2);
        image.Channel[0].Row(0)[0] = 1_500_000_000;
        image.Channel[0].Row(1)[0] = -1_500_000_000;
        image.Channel[0].Row(2)[0] = -205_032_704;
        JxlReferenceProperties references = new(tested);
        references.StartChannel(new JxlEarlierChannels(image), 1);
        for (int y = 0; y < 3; y++)
        {
            references.StartRow(y);
        }

        Assert.Equal(expected, references.EqualsRowAbove());
    }

    // The answers are kept for later channels. Here each asks for other rows and kinds than the one before, about samples that
    // are mostly those of the row above.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 300)]
    [InlineData(3, 130)]
    [InlineData(16, 128)]
    [InlineData(17, 129)]
    [InlineData(66, 70)]
    [InlineData(2200, 66)]
    public void EqualsRowAbove_LaterChannelsAskForOtherRowsAndKinds_ComparesTheValues(int width, int height)
    {
        const int Channels = 24;
        const int Properties = 3 * JxlModularPredict.ExtraPropsPerChannel;
        Random random = new(width);
        using JxlModularImage image = JxlModularImage.Create(Configuration.Default.MemoryAllocator, width, height, 8, Channels);
        for (int c = 0; c < Channels; c++)
        {
            int step = random.Next(3);
            int[] differences = random.Next(2) == 0 ? Enumerable.Range(0, width).Select(_ => random.Next(-3, 4)).ToArray() : null;
            for (int y = 0; y < height; y++)
            {
                Span<int> row = image.Channel[c].Row(y);
                if (differences != null)
                {
                    // Each row has these, but the samples of a column do not change by the same amount from row to row.
                    ReadOnlySpan<int> above = y > 0 ? image.Channel[c].Row(y - 1) : default;
                    for (int x = 0; x < width; x++)
                    {
                        int left = x > 0 ? row[x - 1] : 0;
                        row[x] = differences[x] + (y > 0 ? (int)JxlModularPredict.ClampedGradient(left, above[x], x > 0 ? above[x - 1] : 0) : left);
                    }

                    continue;
                }

                if (y > 0)
                {
                    image.Channel[c].Row(y - 1).CopyTo(row);
                }

                // A row on which all samples change by the same amount keeps its differences, but for the first one.
                foreach (ref int sample in row)
                {
                    sample += step;
                }

                if (random.Next(20) == 0)
                {
                    row[random.Next(4) == 0 ? random.Next(width) : width - 1] = random.Next(-2, 3);
                }
            }
        }

        JxlEarlierChannels channels = new(image);
        int[] expected = new int[Properties * width];
        int[] expectedAbove = new int[Properties * width];
        int[] results = new int[2];
        for (int c = 0; c < Channels; c++)
        {
            int[] tested = Enumerable.Range(0, Properties).Where(_ => random.Next(4) == 0).ToArray();
            JxlReferenceProperties references = new(tested);
            references.StartChannel(channels, c);
            for (int y = 0; y < height; y++)
            {
                references.StartRow(y);
                (expected, expectedAbove) = (expectedAbove, expected);
                JxlModularPredict.PrecomputeReferences(image.Channel[c], y, image, c, expected, Properties);
                if (y == 0 || random.Next(3) == 0)
                {
                    continue;
                }

                bool equal = Enumerable.Range(0, width).All(x => tested.All(p => expected[(x * Properties) + p] == expectedAbove[(x * Properties) + p]));
                Assert.Equal(equal, references.EqualsRowAbove());
                results[equal ? 1 : 0]++;
            }
        }

        Assert.True(height == 1 || (results[0] > height && results[1] > height), $"{results[1]} of {results.Sum()} rows were equal.");
    }

    // An earlier channel with another size or other shifts gives no properties.
    [Fact]
    public void FindSources_ChannelsOfSeveralShapes_GivesTheNearestOfTheSameShape()
    {
        const int Channels = 200;
        Random random = new(1);
        using JxlModularImage image = JxlModularImage.Create(Configuration.Default.MemoryAllocator, 4, 4, 8, Channels);
        foreach (JxlModularChannel channel in image.Channel)
        {
            channel.HShift = random.Next(2);
            channel.VShift = random.Next(2);
            channel.Shrink(random.Next(3, 5), random.Next(3, 5));
        }

        JxlEarlierChannels channels = new(image);
        JxlEarlierChannel[] sources = new JxlEarlierChannel[7];
        for (int c = 0; c < Channels; c += random.Next(1, 4))
        {
            JxlModularChannel channel = image.Channel[c];
            JxlModularChannel[] expected = image.Channel.Take(c).Reverse()
                .Where(o => o.W == channel.W && o.H == channel.H && o.HShift == channel.HShift && o.VShift == channel.VShift)
                .Concat(new JxlModularChannel[sources.Length]).Take(sources.Length).ToArray();

            channels.FindSources(c, sources);

            Assert.Equal(expected, sources.Select(s => s?.Channel));
        }
    }

    [Fact]
    public void Create_TreeWithoutReferenceProperties_HasNoValues()
    {
        List<JxlPropertyDecisionNode> leaf = new() { new(-1, 0, 0, 0, JxlPredictor.Zero, 0, 1) };
        using JxlModularImage image = JxlModularImage.Create(Configuration.Default.MemoryAllocator, 10, 10, 8, 2);

        JxlReferenceProperties references = JxlChannelTree.Create(leaf, new byte[1], 1, 0, 100).References;
        references.StartChannel(new JxlEarlierChannels(image), 1);

        Assert.Equal(0, references.Count);
        Assert.Empty(references.Values);
        Assert.False(references.StartRow(0));
        Assert.True(references.EqualsRowAbove());
    }

    // A tree can test 240 properties, of which each sample meets few.
    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(1000)]
    public void Get_FewSamplesOfABlock_PreparesNothing(int width)
    {
        using JxlModularImage image = JxlModularImage.Create(Configuration.Default.MemoryAllocator, width, 512, 8, 4);
        JxlReferenceProperties references = CreateTree().References;
        references.StartChannel(new JxlEarlierChannels(image), 3);
        for (int y = 0; y < 512; y++)
        {
            if (references.StartRow(y))
            {
                references.Get(y % references.Count, 0);
            }
        }

        Assert.Equal(0, references.PreparedValues);
        Assert.Empty(references.Values);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(1000)]
    public void Get_OnePropertyOfAllSamples_PreparesOnlyThat(int width)
    {
        using JxlModularImage image = JxlModularImage.Create(Configuration.Default.MemoryAllocator, width, 512, 8, 4);
        JxlReferenceProperties references = CreateTree().References;
        references.StartChannel(new JxlEarlierChannels(image), 3);
        for (int y = 0; y < 512; y++)
        {
            references.StartRow(y);
            for (int x = 0; x < width; x++)
            {
                references.Get(2, x);
            }
        }

        Assert.Equal(512 * width, references.PreparedValues);
    }

    // Small channels share a tree, and its properties. The first channel of a stream has no earlier ones.
    [Fact]
    public void StartChannel_FewerEarlierChannelsThanTheLastOne_GivesZeros()
    {
        using JxlModularImage image = JxlModularImage.Create(Configuration.Default.MemoryAllocator, 10, 10, 8, 4);
        image.Channel[2].Row(0).Fill(7);
        JxlReferenceProperties references = CreateTree().References;
        references.StartChannel(new JxlEarlierChannels(image), 3);
        references.StartRow(0);
        references.Prepare(1);
        Assert.Equal(7, references.Get(1, 0));

        references.StartChannel(new JxlEarlierChannels(image), 0);
        references.StartRow(0);

        Assert.Equal(0, references.Get(1, 0));
        references.Prepare(1);
        Assert.Equal(0, references.Get(1, 0));
    }

    // The values of a block would take more than the limit, so they are found one by one.
    [Fact]
    public void Get_BlockLargerThanTheAllocationLimit_PreparesNothing()
    {
        const int Width = 100_000;
        MemoryAllocator allocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 1 });
        using JxlModularImage image = JxlModularImage.Create(allocator, Width, 2, 8, 4);
        image.Channel[2].Row(1).Fill(7);
        JxlReferenceProperties references = CreateTree().References;
        references.StartChannel(new JxlEarlierChannels(image), 3);
        references.StartRow(0);
        references.StartRow(1);

        Assert.False(references.CanPrepare);
        for (int x = 0; x < Width; x++)
        {
            Assert.Equal(7, references.Get(1, x));
        }

        Assert.Empty(references.Values);
    }

    [Fact]
    public void CanPrepare_SizeOverflowsAnInt_IsFalse()
    {
        using JxlModularImage image = JxlModularImage.Create(Configuration.Default.MemoryAllocator, 1 << 20, 1, 8, 1);
        JxlReferenceProperties references = new(new int[4096]);

        references.StartChannel(new JxlEarlierChannels(image), 0);

        Assert.False(references.CanPrepare);
    }

    // A chain of splits, one on each property. Two of three splits of a flattened node are in the order of the chain.
    private static JxlChannelTree CreateTree()
    {
        List<JxlPropertyDecisionNode> nodes = new();
        for (int i = 0; i < Tested.Length; i++)
        {
            uint child = (2 * (uint)i) + 1;
            nodes.Add(new(JxlModularPredict.NumNonrefProperties + Tested[i], 0, child + 1, child, JxlPredictor.Zero, 0, 1));
            nodes.Add(new(-1, 0, (uint)i, 0, JxlPredictor.Zero, 0, 1));
        }

        nodes.Add(new(-1, 0, (uint)Tested.Length, 0, JxlPredictor.Zero, 0, 1));
        return JxlChannelTree.Create(nodes, new byte[Tested.Length + 1], 3, 0, 1);
    }
}
