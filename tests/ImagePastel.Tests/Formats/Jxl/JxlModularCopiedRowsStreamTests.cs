// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jxl.Base;
using PinataLabs.ImagePastel.Formats.Jxl.Entropy;
using PinataLabs.ImagePastel.Formats.Jxl.Modular;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>
/// Decodes streams of several Modular channels, which share one symbol reader and its LZ77 window, and compares each
/// with a decode that reads every sample. The copies of the streams end inside rows, at row ends and at channel ends.
/// </summary>
[Trait("Format", "Jxl")]
public class JxlModularCopiedRowsStreamTests
{
    private const int GroupId = 21;
    private const int YProperty = 2;

    // The histograms: values of 8 bits that can start copies, single symbols that take no bits, and distances.
    private const int ValuesCluster = 0;
    private const int FreeClusters = 2;
    private const int DistancesCluster = 1 + FreeClusters;

    // A copy that starts in channel 0 ends at the end of row 3 of channel 1, whose own histogram gives only zeros.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(17)]
    public void Decode_CopyFromTheChannelBeforeEndsAtARowEnd_ReadsTheRestFromTheHistogram(int extraValues)
    {
        const int Side = 16;
        const int CopiedRows = 4;
        Node tree = Node.Split(0, 0, Node.Leaf(1, JxlPredictor.Zero), Node.Leaf(ValuesCluster, JxlPredictor.Zero));
        StreamWriter stream = new(tree, new[] { 0, 1 });
        stream.Value(10);
        stream.Copy((Side * Side) - 1 + (CopiedRows * Side) + extraValues, 1);
        using JxlModularImage image = CreateImage(Side, Side, 2);

        Decode(stream.ToArray(), tree, image, plain: false);

        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                Assert.Equal((y * Side) + x < (CopiedRows * Side) + extraValues ? 5 : 0, image.Channel[1].Row(y)[x]);
            }
        }
    }

    [Theory]
    [InlineData(1, 1500)]
    public void Decode_RandomStreams_GivesTheSamplesOfAPlainDecode(int seed, int streams)
    {
        int copiedRows = 0;
        for (int i = 0; i < streams; i++)
        {
            Random random = new((seed * 1_000_003) + i);
            int width = random.Next(4) == 0 ? random.Next(1, 4) : random.Next(1, 24);
            int height = random.Next(1, 40);
            int channels = random.Next(2, 5);
            byte[] data = RandomStream(random, width, height, channels, out Node tree);

            using JxlModularImage expected = CreateImage(width, height, channels);
            using JxlModularImage actual = CreateImage(width, height, channels);
            long expectedBits = Decode(data, tree, expected, plain: true).Bits;
            (long bits, int decodedRows) = Decode(data, tree, actual, plain: false);

            for (int c = 0; c < channels; c++)
            {
                for (int y = 0; y < height; y++)
                {
                    Assert.True(expected.Channel[c].Row(y).SequenceEqual(actual.Channel[c].Row(y)), $"Seed {seed}, stream {i}: row {y} of channel {c} differs ({width}x{height}).");
                }
            }

            Assert.Equal(expectedBits, bits);

            // The same with the tree that small channels share.
            using JxlModularImage shared = CreateImage(width, height, channels);
            Assert.Equal(expectedBits, Decode(data, tree, shared, plain: false, unreachableNodes: 10_000).Bits);
            for (int c = 0; c < channels; c++)
            {
                for (int y = 0; y < height; y++)
                {
                    Assert.True(expected.Channel[c].Row(y).SequenceEqual(shared.Channel[c].Row(y)), $"Seed {seed}, stream {i}: row {y} of channel {c} differs with a shared tree ({width}x{height}).");
                }
            }

            copiedRows += (channels * height) - decodedRows;
        }

        Assert.True(copiedRows > 10 * streams, $"Only {copiedRows} rows were copied.");
    }

    // A tree can test one property of each of 40 earlier channels. Preparing all four of each cost more than decoding.
    [Fact]
    public void Decode_TreeTestsOnePropertyOfEachEarlierChannel_PreparesOnlyThose()
    {
        const int Width = 1024;
        const int Channels = 41;
        Node tree = Node.Leaf(1, JxlPredictor.Zero);
        for (int i = 0; i < Channels - 1; i++)
        {
            tree = Node.Split(JxlModularPredict.NumNonrefProperties + (i * JxlModularPredict.ExtraPropsPerChannel), 0, Node.Leaf(1, JxlPredictor.Zero), tree);
        }

        List<JxlPropertyDecisionNode> nodes = tree.Flatten(out int leaves);
        JxlBitReader br = new(new StreamWriter(tree, new[] { 0, 0 }).ToArray());
        JxlAnsCode code = new();
        JxlContextTree contextTree = new(nodes, JxlEntropyDecoder.DecodeHistograms(br, leaves, code));
        JxlAnsSymbolReader reader = new(code, br, Width);
        using JxlModularImage image = CreateImage(Width, 4, Channels);

        long before = GC.GetAllocatedBytesForCurrentThread();
        JxlModularDecoder.DecodeModularChannelMaAns(br, reader, contextTree, new JxlWeightedHeader(), Channels - 1, GroupId, new JxlEarlierChannels(image));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // The values of the row and of the one above it, for one property of each channel.
        const int TestedValues = 2 * Width * (Channels - 1) * sizeof(int);
        Assert.InRange(allocated, 0, TestedValues * 5 / 4);
    }

    // 60 earlier channels have 240 properties. A walk down a balanced tree tests eight, so preparing all of them for each
    // sample of a small channel took far longer than decoding it.
    [Theory]
    [InlineData(1, 128)]
    [InlineData(2, 128)]
    [InlineData(8, 128)]
    public void Decode_NarrowChannelsAndTreeTestsAllReferences_PreparesFewValues(int width, int height)
    {
        const int Channels = 100;
        const int Properties = 60 * JxlModularPredict.ExtraPropsPerChannel;
        Random random = new(1);
        int[] order = Enumerable.Range(0, Properties).OrderBy(_ => random.Next()).ToArray();
        Node Balanced(int first, int end)
        {
            int middle = (first + end) / 2;
            return first == end
                ? Node.Leaf(1, JxlPredictor.Gradient, random.Next(-1, 6))
                : Node.Split(JxlModularPredict.NumNonrefProperties + order[middle], random.Next(8), Balanced(first, middle), Balanced(middle + 1, end));
        }

        Node tree = Balanced(0, Properties);
        List<JxlPropertyDecisionNode> nodes = tree.Flatten(out int leaves);
        nodes.AddRange(Enumerable.Repeat(nodes[nodes.Count - 1], width * height));
        JxlBitReader br = new(new StreamWriter(tree, new[] { 0, 0 }).ToArray());
        JxlAnsCode code = new();
        JxlContextTree contextTree = new(nodes, JxlEntropyDecoder.DecodeHistograms(br, leaves, code));
        JxlAnsSymbolReader reader = new(code, br, width);
        using JxlModularImage image = CreateImage(width, height, Channels);
        JxlEarlierChannels channels = new(image);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int c = 0; c < Channels; c++)
        {
            JxlModularDecoder.DecodeModularChannelMaAns(br, reader, contextTree, new JxlWeightedHeader(), c, GroupId, channels);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // One block of values for the shared tree, not one for each channel.
        Assert.InRange(allocated, 0, 2_000_000);
        Assert.InRange(contextTree.ForChannel(0, GroupId, 1).References.PreparedValues, 1, 16L * Channels * width * height);
    }

    // The rows of the first 60 channels differ, and the differences to their gradients do not. So a later channel, whose rows
    // are all equal, had to look at every row of all of them. What it finds depends only on those channels.
    [Theory]
    [InlineData(1, 128)]
    [InlineData(3, 128)]
    [InlineData(16, 100)]
    [InlineData(40, 100)]
    public void Decode_ConstantChannelsAfterRamps_ComparesEachEarlierRowOnce(int width, int height)
    {
        const int Ramps = 60;
        const int Channels = 180;
        Node tree = Node.Leaf(1, JxlPredictor.Zero, 2);
        for (int i = 0; i < Ramps; i++)
        {
            tree = Node.Split(JxlModularPredict.NumNonrefProperties + (i * JxlModularPredict.ExtraPropsPerChannel) + 2, 100, Node.Leaf(1, JxlPredictor.Zero, 3), tree);
            tree = Node.Split(JxlModularPredict.NumNonrefProperties + (i * JxlModularPredict.ExtraPropsPerChannel) + 3, 100, Node.Leaf(1, JxlPredictor.Zero, 3), tree);
        }

        tree = Node.Split(0, Ramps - 1, tree, Node.Leaf(1, JxlPredictor.Top, 1));
        List<JxlPropertyDecisionNode> nodes = tree.Flatten(out int leaves);
        nodes.AddRange(Enumerable.Repeat(nodes[nodes.Count - 1], width * height));
        JxlBitReader br = new(new StreamWriter(tree, new[] { 0, 0 }).ToArray());
        JxlAnsCode code = new();
        JxlContextTree contextTree = new(nodes, JxlEntropyDecoder.DecodeHistograms(br, leaves, code));
        JxlAnsSymbolReader reader = new(code, br, width);
        using JxlModularImage image = CreateImage(width, height, Channels);
        JxlEarlierChannels channels = new(image);

        int decodedRows = 0;
        for (int c = 0; c < Channels; c++)
        {
            decodedRows += JxlModularDecoder.DecodeModularChannelMaAns(br, reader, contextTree, new JxlWeightedHeader(), c, GroupId, channels);
        }

        Assert.InRange(decodedRows, Ramps * height, (Ramps * height) + (4 * (Channels - Ramps)));

        // The tree tests two kinds of property.
        Assert.InRange(contextTree.ForChannel(0, GroupId, 1).References.ComparedRows, 1, 2L * Channels * height);
    }

    private static byte[] RandomStream(Random random, int width, int height, int channels, out Node tree)
    {
        // Each channel reads single symbols only, or values with copies only, or both. Only the first two let the
        // writer know which sample a value lands on.
        int[] kinds = Enumerable.Range(0, channels).Select(_ => random.Next(5) switch { 0 => 2, < 3 => 1, _ => 0 }).ToArray();
        tree = RandomSubtree(random, kinds[0], random.Next(4));
        for (int c = 1; c < channels; c++)
        {
            tree = Node.Split(0, c - 1, RandomSubtree(random, kinds[c], random.Next(4)), tree);
        }

        StreamWriter stream = new(tree, Enumerable.Range(0, FreeClusters).Select(_ => random.Next(3) == 0 ? random.Next(8) : 0).ToArray());
        int samples = width * height;
        int position = 0;
        int alphabet = random.Next(1, 4);
        while (position < channels * samples)
        {
            int channel = position / samples;
            if (kinds[channel] == 1)
            {
                position = (channel + 1) * samples;
                continue;
            }

            for (int values = random.Next(1, 4); values > 0 && position < (channel + 1) * samples; values--)
            {
                stream.Value(random.Next(8) == 0 ? random.Next(30) : random.Next(alphabet));
                position++;
            }

            if (position == (channel + 1) * samples)
            {
                continue;
            }

            // An end at a row end or a channel end, there or further on, or anywhere.
            int end = random.Next(5) switch
            {
                0 => ((position / width) + 1 + random.Next(2 * height)) * width,
                1 => ((position / samples) + 1 + random.Next(2)) * samples,
                2 => ((((position / samples) + 1) * height) + random.Next(1, 9)) * width,
                3 => position + random.Next(3, 4 * width),
                _ => position + random.Next(3, 3 * samples),
            };
            end = Math.Max(end + (random.Next(5) == 0 ? random.Next(-1, 2) : 0), position + StreamWriter.MinLength);

            // Codes below 120 are distances of a few samples and rows; the others are the distance itself, plus 119.
            int distance = random.Next(4) switch
            {
                0 => 1,
                1 => 0,
                2 => random.Next(120),
                _ => 119 + (width * random.Next(1, 4)) + random.Next(2),
            };
            stream.Copy(end - position, distance);
            position = end;
        }

        return stream.ToArray();
    }

    private static Node RandomSubtree(Random random, int kind, int splits)
        => RandomSubtree(random, kind, splits, isGradientOnly: random.Next(3) == 0);

    // One that tests only the gradient, with plain gradient leaves, clamps it.
    private static Node RandomSubtree(Random random, int kind, int splits, bool isGradientOnly)
    {
        if (splits == 0)
        {
            int cluster = kind == 1 || (kind == 2 && random.Next(2) == 0) ? 1 + random.Next(FreeClusters) : ValuesCluster;
            if (isGradientOnly)
            {
                return Node.Leaf(cluster, JxlPredictor.Gradient);
            }

            JxlPredictor predictor = random.Next(3) == 0 ? JxlPredictor.Zero : random.Next(4) == 0 ? JxlPredictor.Weighted : (JxlPredictor)random.Next(JxlModularPredict.NumModularPredictors);
            return Node.Leaf(cluster, predictor, random.Next(4) == 0 ? random.Next(-2, 3) : 0, (uint)random.Next(1, 3));
        }

        int property = isGradientOnly ? JxlModularPredict.GradientProp : random.Next(5) switch
        {
            0 => YProperty,
            1 => YProperty + 1,
            2 => JxlModularPredict.WPProp,
            3 => JxlModularPredict.NumNonrefProperties + random.Next(3 * JxlModularPredict.ExtraPropsPerChannel),
            _ => random.Next(4, JxlModularPredict.WPProp),
        };
        int splitVal = property is YProperty or YProperty + 1 ? random.Next(30) : random.Next(-3, 4);
        int above = random.Next(splits);
        return Node.Split(property, splitVal, RandomSubtree(random, kind, above, isGradientOnly), RandomSubtree(random, kind, splits - 1 - above, isGradientOnly));
    }

    private static (long Bits, int DecodedRows) Decode(byte[] data, Node root, JxlModularImage image, bool plain, int unreachableNodes = 0)
    {
        List<JxlPropertyDecisionNode> tree = root.Flatten(out int leaves);
        tree.AddRange(Enumerable.Repeat(tree[tree.Count - 1], unreachableNodes));
        JxlBitReader br = new(data);
        JxlAnsCode code = new();
        byte[] contextMap = JxlEntropyDecoder.DecodeHistograms(br, leaves, code);
        JxlAnsSymbolReader reader = new(code, br, image.Channel[0].W);
        JxlContextTree contextTree = new(tree, contextMap);
        JxlEarlierChannels channels = new(image);
        int decodedRows = 0;
        for (int c = 0; c < image.Channel.Count; c++)
        {
            if (plain)
            {
                PlainDecode(br, reader, contextMap, tree, c, image);
            }
            else
            {
                decodedRows += JxlModularDecoder.DecodeModularChannelMaAns(br, reader, contextTree, new JxlWeightedHeader(), c, GroupId, channels);
            }
        }

        return (br.TotalBitsConsumed, decodedRows);
    }

    private static void PlainDecode(JxlBitReader br, JxlAnsSymbolReader reader, byte[] contextMap, List<JxlPropertyDecisionNode> tree, int c, JxlModularImage image)
    {
        JxlModularChannel channel = image.Channel[c];
        JxlFlatDecisionNode[] flat = JxlModularDecoder.FilterTree(tree, new[] { c, GroupId }, out int numProps, out bool useWp);
        bool clampsGradient = new JxlClampedGradient(tree).Contains(c, GroupId);
        int[] properties = new int[numProps];
        int numExtraProps = numProps - JxlModularPredict.NumNonrefProperties;
        int[] references = new int[numExtraProps * channel.W];
        JxlWeightedState wpState = useWp ? new JxlWeightedState(new JxlWeightedHeader(), channel.W) : null;
        for (int y = 0; y < channel.H; y++)
        {
            Span<int> row = channel.Row(y);
            ReadOnlySpan<int> top = y > 0 ? channel.Row(y - 1) : default;
            ReadOnlySpan<int> topTop = y > 1 ? channel.Row(y - 2) : default;
            JxlModularPredict.InitPropsRow(properties, c, GroupId, y);
            JxlModularPredict.PrecomputeReferences(channel, y, image, c, references, numExtraProps);
            for (int x = 0; x < channel.W; x++)
            {
                JxlPredictionResult prediction = JxlModularPredict.PredictTree(properties, channel.W, row, top, topTop, x, y, flat, references, numExtraProps, wpState, clampsGradient);
                uint value = reader.ReadHybridUintClustered(contextMap[prediction.Context], br);
                row[x] = unchecked((int)((JxlBits.UnpackSigned(value) * (long)prediction.Multiplier) + prediction.Guess));
                wpState?.UpdateErrors(row[x], x, y, channel.W);
            }
        }
    }

    private static JxlModularImage CreateImage(int width, int height, int channels)
        => JxlModularImage.Create(Configuration.Default.MemoryAllocator, width, height, 8, channels);

    // A node of an MA tree. A leaf names the histogram that its context uses.
    private sealed class Node
    {
        public int Property { get; private init; } = -1;

        public int SplitVal { get; private init; }

        public Node Above { get; private init; }

        public Node NotAbove { get; private init; }

        public int Cluster { get; private init; }

        public JxlPredictor Predictor { get; private init; }

        public int Offset { get; private init; }

        public uint Multiplier { get; private init; }

        public static Node Leaf(int cluster, JxlPredictor predictor, int offset = 0, uint multiplier = 1)
            => new() { Cluster = cluster, Predictor = predictor, Offset = offset, Multiplier = multiplier };

        public static Node Split(int property, int splitVal, Node above, Node notAbove)
            => new() { Property = property, SplitVal = splitVal, Above = above, NotAbove = notAbove };

        // The nodes breadth first, as the decoder numbers them, with one context per leaf.
        public List<JxlPropertyDecisionNode> Flatten(out int leaves)
        {
            List<JxlPropertyDecisionNode> tree = new();
            leaves = 0;
            foreach ((Node node, int firstChild) in this.BreadthFirst())
            {
                tree.Add(node.Property < 0
                    ? new(-1, 0, (uint)leaves++, 0, node.Predictor, node.Offset, node.Multiplier)
                    : new(node.Property, node.SplitVal, (uint)firstChild, (uint)firstChild + 1, JxlPredictor.Zero, 0, 1));
            }

            return tree;
        }

        public int[] LeafClusters() => this.BreadthFirst().Where(n => n.Node.Property < 0).Select(n => n.Node.Cluster).ToArray();

        private IEnumerable<(Node Node, int FirstChild)> BreadthFirst()
        {
            Queue<Node> pending = new(new[] { this });
            for (int i = 0; pending.Count > 0; i++)
            {
                Node node = pending.Dequeue();
                yield return (node, i + 1 + pending.Count);
                if (node.Property >= 0)
                {
                    pending.Enqueue(node.Above);
                    pending.Enqueue(node.NotAbove);
                }
            }
        }
    }

    // Writes prefix codes: 8 bits for each value or length, 5 for each distance, and none for the single symbols.
    private sealed class StreamWriter
    {
        public const int MinLength = 3;

        private const int MinSymbol = 224;
        private const int ValueBits = 8;
        private const int DistanceBits = 5;

        private static readonly int[] CodeLengthCodeOrder = { 1, 2, 3, 4, 0, 5, 17, 6, 16, 7, 8, 9, 10, 11, 12, 13, 14, 15 };

        private readonly JxlTestBitWriter writer = new();

        // freeSymbols: the single symbol, below 8, of each free histogram.
        public StreamWriter(Node tree, int[] freeSymbols)
        {
            JxlTestBitWriter w = this.writer;
            w.Bit(true).Write(2, 0).Write(2, 0).Write(4, 0); // LZ77 from symbol 224, lengths from 3, split exponent 0

            // The map must name every histogram, so only those in use are written.
            int[] contexts = tree.LeafClusters().Append(DistancesCluster).ToArray();
            int[] clusters = contexts.Distinct().OrderBy(cluster => cluster).ToArray();
            w.Bit(true).Write(2, 2); // simple context map, 2 bits per entry
            foreach (int cluster in contexts)
            {
                w.Write(2, (ulong)Array.IndexOf(clusters, cluster));
            }

            w.Bit(true); // prefix codes
            foreach (int cluster in clusters)
            {
                if (IsFree(cluster))
                {
                    w.Write(4, 3).Write(2, 0).Write(2, 0); // split exponent 3, so that symbols below 8 have no raw bits
                }
                else
                {
                    w.Write(4, 0); // split exponent 0
                }
            }

            foreach (int cluster in clusters)
            {
                WriteAlphabetSize(w, IsFree(cluster) ? freeSymbols[cluster - 1] + 1 : 1 << CodeBits(cluster));
            }

            foreach (int cluster in clusters)
            {
                if (!IsFree(cluster))
                {
                    WriteFlatCode(w, CodeBits(cluster));
                }
                else if (freeSymbols[cluster - 1] > 0)
                {
                    int symbol = freeSymbols[cluster - 1];
                    w.Write(2, 1).Write(2, 0).Write(JxlBits.FloorLog2Nonzero((uint)symbol) + 1, (ulong)symbol); // a simple code of one symbol
                }
            }
        }

        public void Value(int value) => this.Write(value, 0, ValueBits);

        public void Copy(int length, int distanceCode)
        {
            this.Write(length - MinLength, MinSymbol, ValueBits);
            this.Write(distanceCode, 0, DistanceBits);
        }

        // Zeros after the end are values of 0, for the samples that the writer did not count.
        public byte[] ToArray() => this.writer.ToArray().Concat(new byte[1 << 14]).ToArray();

        private static bool IsFree(int cluster) => cluster is > ValuesCluster and < DistancesCluster;

        private static int CodeBits(int cluster) => cluster == ValuesCluster ? ValueBits : DistanceBits;

        private static void WriteAlphabetSize(JxlTestBitWriter w, int size)
        {
            if (size == 1)
            {
                w.Bit(false);
                return;
            }

            int bits = JxlBits.FloorLog2Nonzero((uint)(size - 1));
            w.Bit(true).Write(4, (ulong)bits).Write(bits, (ulong)(size - 1 - (1 << bits)));
        }

        // Every symbol of the alphabet has a code of this length.
        private static void WriteFlatCode(JxlTestBitWriter w, int length)
        {
            w.Write(2, 0);
            foreach (int codeLength in CodeLengthCodeOrder)
            {
                w.Write(2, codeLength == length ? 1UL : 0UL);
            }
        }

        private void Write(int value, int firstToken, int codeBits)
        {
            int rawBits = value == 0 ? 0 : JxlBits.FloorLog2Nonzero((uint)value);
            int token = firstToken + (value == 0 ? 0 : rawBits + 1);
            for (int i = codeBits - 1; i >= 0; i--)
            {
                this.writer.Bit(((token >> i) & 1) != 0);
            }

            this.writer.Write(rawBits, (ulong)value - (value == 0 ? 0UL : 1UL << rawBits));
        }
    }
}
