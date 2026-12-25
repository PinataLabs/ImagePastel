// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Formats.Jxl.Base;
using PinataLabs.ImagePastel.Formats.Jxl.Entropy;

namespace PinataLabs.ImagePastel.Formats.Jxl.Modular;

/// <summary>A flattened MA tree with what decoding a channel needs to know about it.</summary>
internal sealed class JxlChannelTree
{
    private const int YProperty = 2;

    // A tree has at most 256 properties.
    private const int MaxReferenceChannels = ((256 - JxlModularPredict.NumNonrefProperties) / JxlModularPredict.ExtraPropsPerChannel) + 1;

    // More samples than all channels of a frame have.
    private const long SharedSamples = 1L << 40;

    private readonly byte[] histograms;

    private HashSet<int> ySplits;

    private JxlChannelTree(JxlFlatDecisionNode[] nodes, byte[] contextMap, bool usesWeightedPredictor, long samples, bool isShared)
    {
        this.Nodes = nodes;
        this.UsesWeightedPredictor = usesWeightedPredictor;
        this.IsShared = isShared;
        this.histograms = SetHistograms(nodes, contextMap);
        this.References = new JxlReferenceProperties(RenumberReferences(nodes));
        this.DeepLookup = JxlDeepTreeLookup.Create(nodes, samples);
    }

    /// <summary>
    /// Gets the nodes. The <see cref="JxlFlatDecisionNode.ChildId"/> of a leaf is its histogram, and the reference
    /// properties are numbered as in <see cref="References"/>.
    /// </summary>
    public JxlFlatDecisionNode[] Nodes { get; }

    /// <summary>Gets a value indicating whether the tree uses the weighted predictor or its property.</summary>
    public bool UsesWeightedPredictor { get; }

    /// <summary>Gets a value indicating whether other channels use the tree too, so that it must not be changed.</summary>
    public bool IsShared { get; }

    /// <summary>Gets the faster lookup of a deep tree, or <see langword="null"/>.</summary>
    public JxlDeepTreeLookup DeepLookup { get; }

    /// <summary>Gets the properties that the tree takes from earlier channels, for the channel being decoded.</summary>
    public JxlReferenceProperties References { get; }

    /// <summary>Gets the values of the splits on y.</summary>
    public HashSet<int> YSplits => this.ySplits ??= FindYSplits(this.Nodes);

    /// <summary>Prepares a tree for one channel.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="contextMap">The histogram of each leaf.</param>
    /// <param name="channel">The index of the channel.</param>
    /// <param name="groupId">The id of its stream.</param>
    /// <param name="samples">The number of its samples.</param>
    /// <returns>The prepared tree.</returns>
    public static JxlChannelTree Create(List<JxlPropertyDecisionNode> tree, byte[] contextMap, int channel, int groupId, long samples)
    {
        JxlFlatDecisionNode[] nodes = JxlModularDecoder.FilterTree(tree, stackalloc int[] { channel, groupId }, out _, out bool useWp);
        return new JxlChannelTree(nodes, contextMap, useWp, samples, isShared: false);
    }

    /// <summary>
    /// Prepares a tree for any channel: the splits on the channel and the group stay in it. It may use more earlier
    /// channels, or the weighted predictor, where the tree of <see cref="Create"/> does not. That takes longer for each
    /// sample, and gives the same samples.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="contextMap">The histogram of each leaf.</param>
    /// <returns>The prepared tree.</returns>
    public static JxlChannelTree CreateShared(List<JxlPropertyDecisionNode> tree, byte[] contextMap)
    {
        JxlFlatDecisionNode[] nodes = JxlModularDecoder.FilterTree(tree, default, out _, out bool useWp);
        return new JxlChannelTree(nodes, contextMap, useWp, SharedSamples, isShared: true);
    }

    /// <summary>Returns whether every histogram of the tree has one value that costs no bits (<see cref="JxlAnsSymbolReader.IsFree"/>).</summary>
    /// <param name="reader">The symbol reader.</param>
    /// <param name="br">The bit reader.</param>
    /// <returns><see langword="true"/> if reading any number of values takes no bits.</returns>
    public bool HistogramsAreFree(JxlAnsSymbolReader reader, JxlBitReader br)
    {
        foreach (byte histogram in this.histograms)
        {
            if (!reader.IsFree(histogram, br))
            {
                return false;
            }
        }

        return true;
    }

    // From here on, tree lookup returns a *clustered* context ID. This avoids an extra memory lookup after tree traversal.
    private static byte[] SetHistograms(JxlFlatDecisionNode[] nodes, byte[] contextMap)
    {
        Span<bool> isUsed = stackalloc bool[byte.MaxValue + 1];
        isUsed.Clear();
        int count = 0;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Property0 == -1)
            {
                byte histogram = contextMap[nodes[i].ChildId];
                nodes[i].ChildId = histogram;
                count += isUsed[histogram] ? 0 : 1;
                isUsed[histogram] = true;
            }
        }

        byte[] histograms = new byte[count];
        for (int i = 0, next = 0; next < count; i++)
        {
            if (isUsed[i])
            {
                histograms[next++] = (byte)i;
            }
        }

        return histograms;
    }

    // Renumbers the reference properties in the order in which the tree has them. A tree can use one property of the 60th
    // earlier channel, and filling those of all 60 for each sample would cost far more than decoding it.
    private static int[] RenumberReferences(JxlFlatDecisionNode[] nodes)
    {
        List<int> used = new();
        Span<int> places = stackalloc int[MaxReferenceChannels * JxlModularPredict.ExtraPropsPerChannel];
        places.Fill(-1);
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Property0 >= 0)
            {
                nodes[i].Property0 = Renumber(nodes[i].Property0, places, used);
                nodes[i].Properties0 = (short)Renumber(nodes[i].Properties0, places, used);
                nodes[i].Properties1 = (short)Renumber(nodes[i].Properties1, places, used);
            }
        }

        return used.ToArray();

        static int Renumber(int property, Span<int> places, List<int> used)
        {
            int reference = property - JxlModularPredict.NumNonrefProperties;
            if (reference < 0)
            {
                return property;
            }

            if (places[reference] < 0)
            {
                places[reference] = used.Count;
                used.Add(reference);
            }

            return JxlModularPredict.NumNonrefProperties + places[reference];
        }
    }

    private static HashSet<int> FindYSplits(JxlFlatDecisionNode[] nodes)
    {
        HashSet<int> ySplits = new();
        foreach (ref readonly JxlFlatDecisionNode node in nodes.AsSpan())
        {
            if (node.Property0 >= 0)
            {
                Add(node.Property0, node.SplitVal0);
                Add(node.Properties0, node.SplitVals0);
                Add(node.Properties1, node.SplitVals1);
            }
        }

        return ySplits;

        void Add(int property, int splitVal)
        {
            if (property == YProperty)
            {
                ySplits.Add(splitVal);
            }
        }
    }
}
