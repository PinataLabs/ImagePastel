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
/// The rows that the Modular decoder copies instead of decoding: they must hold what decoding every sample gives,
/// and a flat channel must need only a few decoded rows, as its size costs no bytes.
/// </summary>
[Trait("Format", "Jxl")]
public class JxlRepeatedRowsTests
{
    private const int GroupId = 21;
    private const int YProperty = 2;
    private const int EarlierChannels = 4;
    private const int ReferenceProperty = JxlModularPredict.NumNonrefProperties;

    [Theory]
    [InlineData((int)JxlPredictor.Zero)]
    [InlineData((int)JxlPredictor.Gradient)]
    [InlineData((int)JxlPredictor.Weighted)]
    [InlineData((int)JxlPredictor.Average4)]
    public void Decode_FlatChannelWithFreeSymbols_DecodesAFewRows(int predictor)
    {
        const int Side = 256;
        List<JxlPropertyDecisionNode> tree = new() { Leaf(0, (JxlPredictor)predictor) };
        using JxlModularImage image = CreateImage(Side, Side, 1);

        int decodedRows = Decode(FreeValues(new[] { 0 }), tree, 0, image);

        Assert.InRange(decodedRows, 1, 8);
        for (int y = 0; y < Side; y++)
        {
            Assert.Equal(-1, image.Channel[0].Row(y).IndexOfAnyExcept(0));
        }
    }

    // One value, then a copy from distance 1 of the rest of the channel.
    [Fact]
    public void Decode_FlatChannelOfOneLz77Run_DecodesAFewRows()
    {
        const int Side = 256;
        List<JxlPropertyDecisionNode> tree = new() { Leaf(0, JxlPredictor.Zero) };
        using JxlModularImage image = CreateImage(Side, Side, 1);
        Lz77Stream stream = new(1);
        stream.Value(10);
        stream.Copy((Side * Side) - 1, 1);

        int decodedRows = Decode(stream.ToArray(), tree, 0, image);

        Assert.InRange(decodedRows, 1, 8);
        for (int y = 0; y < Side; y++)
        {
            Assert.Equal(-1, image.Channel[0].Row(y).IndexOfAnyExcept(JxlBits.UnpackSigned(10)));
        }
    }

    // A row split on y ends one flat part and starts another.
    [Fact]
    public void Decode_SplitOnY_StartsAgainAtTheSplit()
    {
        const int Side = 64;
        List<JxlPropertyDecisionNode> tree = new()
        {
            new(YProperty, 30, 1, 2, JxlPredictor.Zero, 0, 1),
            Leaf(0, JxlPredictor.Zero, 5),
            Leaf(1, JxlPredictor.Zero, -7),
        };
        using JxlModularImage image = CreateImage(Side, Side, 1);

        int decodedRows = Decode(FreeValues(new[] { 0, 0 }), tree, 0, image);

        Assert.InRange(decodedRows, 2, 16);
        for (int y = 0; y < Side; y++)
        {
            Assert.Equal(-1, image.Channel[0].Row(y).IndexOfAnyExcept(y > 30 ? 5 : -7));
        }
    }

    // After copied rows the weighted predictor needs the errors of the row above, which decoding the copies would have left.
    [Theory]
    [InlineData(40)]
    [InlineData(41)]
    public void Decode_WeightedPredictorAfterCopiedRows_GivesTheSamplesOfAPlainDecode(int lastFlatRow)
    {
        const int XProperty = 3;
        List<JxlPropertyDecisionNode> tree = new()
        {
            new(YProperty, lastFlatRow, 1, 2, JxlPredictor.Zero, 0, 1),
            Leaf(0, JxlPredictor.Weighted, 3),
            new(XProperty, 7, 3, 4, JxlPredictor.Zero, 0, 1),
            Leaf(1, JxlPredictor.Zero, 50),
            Leaf(2, JxlPredictor.Zero, -90),
        };

        int copiedRows = AssertSameAsPlainDecode(FreeValues(new int[3]), tree, new Random(3), "tree", 32, 60);

        Assert.InRange(copiedRows, 20, 30);
    }

    [Fact]
    public void Decode_RandomTreesOfFreeSymbols_GivesTheSamplesOfAPlainDecode()
    {
        Random random = new(1);
        int copiedRows = 0;
        for (int i = 0; i < 400; i++)
        {
            List<JxlPropertyDecisionNode> tree = RandomTree(random, out int leaves);
            int[] values = Enumerable.Range(0, leaves).Select(_ => random.Next(3) == 0 ? random.Next(4) : 0).ToArray();

            copiedRows += AssertSameAsPlainDecode(FreeValues(values), tree, random, $"tree {i}");
        }

        Assert.True(copiedRows > 1000, $"Only {copiedRows} rows were copied.");
    }

    [Fact]
    public void Decode_RandomLz77Runs_GivesTheSamplesOfAPlainDecode()
    {
        Random random = new(2);
        int copiedRows = 0;
        for (int i = 0; i < 400; i++)
        {
            List<JxlPropertyDecisionNode> tree = RandomTree(random, out int leaves);
            Lz77Stream stream = new(leaves);
            for (int written = 0; written < 40 * 60;)
            {
                int values = random.Next(1, 4);
                for (int v = 0; v < values; v++)
                {
                    stream.Value(random.Next(3));
                }

                int length = random.Next(3, random.Next(2) == 0 ? 40 : 1500);
                stream.Copy(length, random.Next(2) == 0 ? 1 : random.Next(200));
                written += values + length;
            }

            copiedRows += AssertSameAsPlainDecode(stream.ToArray(), tree, random, $"stream {i}");
        }

        Assert.True(copiedRows > 1000, $"Only {copiedRows} rows were copied.");
    }

    // Decodes a channel after others whose rows partly repeat, as the tree may refer to them. Returns the copied rows.
    private static int AssertSameAsPlainDecode(byte[] stream, List<JxlPropertyDecisionNode> tree, Random random, string what)
        => AssertSameAsPlainDecode(stream, tree, random, what, random.Next(1, 40), random.Next(1, 60));

    private static int AssertSameAsPlainDecode(byte[] stream, List<JxlPropertyDecisionNode> tree, Random random, string what, int width, int height)
    {
        using JxlModularImage actual = CreateImage(width, height, EarlierChannels + 1);
        using JxlModularImage expected = CreateImage(width, height, EarlierChannels + 1);
        for (int c = 0; c < EarlierChannels; c++)
        {
            for (int y = 0; y < height; y++)
            {
                Span<int> row = actual.Channel[c].Row(y);
                for (int x = 0; x < width; x++)
                {
                    row[x] = y > 0 && y % 13 != 0 ? actual.Channel[c].Row(y - 1)[x] : random.Next(-3, 4);
                }

                row.CopyTo(expected.Channel[c].Row(y));
            }
        }

        JxlBitReader actualReader = new(stream);
        JxlBitReader expectedReader = new(stream);
        int decodedRows = Decode(actualReader, tree, EarlierChannels, actual);
        PlainDecode(expectedReader, tree, expected);

        for (int y = 0; y < height; y++)
        {
            Assert.True(expected.Channel[EarlierChannels].Row(y).SequenceEqual(actual.Channel[EarlierChannels].Row(y)), $"{what}: row {y} of {width}x{height} differs.");
        }

        Assert.Equal(expectedReader.TotalBitsConsumed, actualReader.TotalBitsConsumed);
        return height - decodedRows;
    }

    private static int Decode(byte[] stream, List<JxlPropertyDecisionNode> tree, int channel, JxlModularImage image)
        => Decode(new JxlBitReader(stream), tree, channel, image);

    private static int Decode(JxlBitReader br, List<JxlPropertyDecisionNode> tree, int channel, JxlModularImage image)
    {
        JxlAnsCode code = new();
        byte[] contextMap = JxlEntropyDecoder.DecodeHistograms(br, (tree.Count + 1) / 2, code);
        JxlAnsSymbolReader reader = new(code, br, image.Channel[channel].W);
        return JxlModularDecoder.DecodeModularChannelMaAns(br, reader, new JxlContextTree(tree, contextMap), new JxlWeightedHeader(), channel, GroupId, new JxlEarlierChannels(image));
    }

    // Decodes the last channel sample by sample.
    private static void PlainDecode(JxlBitReader br, List<JxlPropertyDecisionNode> tree, JxlModularImage image)
    {
        const int Channel = EarlierChannels;
        JxlAnsCode code = new();
        byte[] contextMap = JxlEntropyDecoder.DecodeHistograms(br, (tree.Count + 1) / 2, code);
        JxlModularChannel channel = image.Channel[Channel];
        JxlAnsSymbolReader reader = new(code, br, channel.W);
        JxlFlatDecisionNode[] flat = JxlModularDecoder.FilterTree(tree, new[] { Channel, GroupId }, out int numProps, out bool useWp);
        bool clampsGradient = new JxlClampedGradient(tree).Contains(Channel, GroupId);
        int[] properties = new int[numProps];
        int numExtraProps = numProps - JxlModularPredict.NumNonrefProperties;
        int[] references = new int[numExtraProps * channel.W];
        JxlWeightedState wpState = useWp ? new JxlWeightedState(new JxlWeightedHeader(), channel.W) : null;
        for (int y = 0; y < channel.H; y++)
        {
            Span<int> row = channel.Row(y);
            ReadOnlySpan<int> top = y > 0 ? channel.Row(y - 1) : default;
            ReadOnlySpan<int> topTop = y > 1 ? channel.Row(y - 2) : default;
            JxlModularPredict.InitPropsRow(properties, Channel, GroupId, y);
            if (numExtraProps > 0)
            {
                JxlModularPredict.PrecomputeReferences(channel, y, image, Channel, references, numExtraProps);
            }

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

    private static JxlPropertyDecisionNode Leaf(int id, JxlPredictor predictor, int offset = 0, uint multiplier = 1)
        => new(-1, 0, (uint)id, 0, predictor, offset, multiplier);

    // A tree of up to 7 leaves, in the breadth-first order of the decoder. Most leaves keep a flat area flat.
    private static List<JxlPropertyDecisionNode> RandomTree(Random random, out int leaves)
    {
        List<JxlPropertyDecisionNode> tree = new();
        int splits = random.Next(7);
        leaves = 0;
        for (int pending = 1; pending > 0; pending--)
        {
            if (splits > 0 && (pending == 1 || random.Next(2) == 0))
            {
                splits--;
                int property = random.Next(6) switch
                {
                    0 => YProperty,
                    1 => YProperty + 1,
                    2 => JxlModularPredict.WPProp,
                    3 => ReferenceProperty + random.Next((EarlierChannels + 1) * JxlModularPredict.ExtraPropsPerChannel), // or of a channel that does not exist
                    _ => random.Next(4, JxlModularPredict.WPProp),
                };
                int splitVal = property is YProperty or YProperty + 1 ? random.Next(30) : random.Next(-3, 4);
                uint firstChild = (uint)(tree.Count + pending);
                tree.Add(new(property, splitVal, firstChild, firstChild + 1, JxlPredictor.Zero, 0, 1));
                pending += 2;
            }
            else
            {
                tree.Add(Leaf(leaves++, (JxlPredictor)random.Next(JxlModularPredict.NumModularPredictors), random.Next(3) == 0 ? random.Next(-2, 3) : 0, (uint)random.Next(1, 3)));
            }
        }

        return tree;
    }

    // Prefix codes of one symbol each, which take no bits: every read of context c gives values[c].
    private static byte[] FreeValues(int[] values)
    {
        JxlTestBitWriter w = new();
        List<(int Context, long Value)> symbols = new();
        for (int c = 0; c < values.Length; c++)
        {
            symbols.Add((c, values[c] < 2 ? values[c] : 1));
        }

        if (values.Length == 1)
        {
            // One context has no context map.
            w.Bit(false).Bit(true).Write(4, 0);
            if (symbols[0].Value == 0)
            {
                w.Bit(false);
            }
            else
            {
                w.Bit(true).Write(4, 0).Write(2, 1).Write(2, 0).Write(1, 1);
            }

            return w.Write(32, 0).ToArray();
        }

        JxlTestEntropyValues.Write(w, Enumerable.Range(0, values.Length).ToArray(), symbols);
        return w.Write(32, 0).ToArray();
    }

    // A stream with LZ77 and prefix codes: 8 bits for each value or length, and 5 for each distance.
    private sealed class Lz77Stream
    {
        private const int MinSymbol = 224;
        private const int MinLength = 3;
        private const int ValueBits = 8;
        private const int DistanceBits = 5;

        private static readonly int[] CodeLengthCodeOrder = { 1, 2, 3, 4, 0, 5, 17, 6, 16, 7, 8, 9, 10, 11, 12, 13, 14, 15 };

        private readonly JxlTestBitWriter writer = new();

        public Lz77Stream(int contexts)
        {
            this.writer.Bit(true).Write(2, 0).Write(2, 0); // LZ77 from symbol 224, lengths from 3
            this.writer.Write(4, 0); // lengths: split exponent 0
            this.writer.Bit(true).Write(2, 1); // simple context map, 1 bit per entry
            this.writer.Bits(contexts, false).Bit(true); // the values on histogram 0, the distances on 1
            this.writer.Bit(true).Write(4, 0).Write(4, 0); // prefix codes, split exponent 0
            foreach (int bits in new[] { ValueBits, DistanceBits })
            {
                this.writer.Bit(true).Write(4, (ulong)bits - 1).Bits(bits - 1, true); // 2^bits symbols
            }

            foreach (int bits in new[] { ValueBits, DistanceBits })
            {
                // Every symbol has a code of this length.
                this.writer.Write(2, 0);
                foreach (int codeLength in CodeLengthCodeOrder)
                {
                    this.writer.Write(2, codeLength == bits ? 1UL : 0UL);
                }
            }
        }

        public void Value(int value) => this.Write(value, 0, ValueBits);

        public void Copy(int length, int distanceCode)
        {
            this.Write(length - MinLength, MinSymbol, ValueBits);
            this.Write(distanceCode, 0, DistanceBits);
        }

        public byte[] ToArray() => this.writer.Write(32, 0).ToArray();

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
