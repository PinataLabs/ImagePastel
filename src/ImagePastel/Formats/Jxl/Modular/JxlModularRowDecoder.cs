// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Jxl.Base;
using PinataLabs.ImagePastel.Formats.Jxl.Entropy;

namespace PinataLabs.ImagePastel.Formats.Jxl.Modular;

/// <summary>
/// Decodes the rows of one Modular channel sample by sample, with the results of
/// <see cref="JxlModularPredict.PredictTree"/>, which the encoder uses. This loop carries the neighbours from
/// sample to sample, and leaves out the work that the tree does not need.
/// </summary>
internal sealed class JxlModularRowDecoder
{
    // The most properties from earlier channels that are prepared for all samples of a tree that is not deep, and the least
    // samples of a block for it. Otherwise a lookup finds the few that it tests.
    private const int MaxPreparedReferences = 16;
    private const int MinPreparedSamples = 16;

    private readonly JxlFlatDecisionNode[] tree;
    private readonly JxlDeepTreeLookup deepTree;
    private readonly JxlWeightedState wpState;
    private readonly JxlAnsSymbolReader reader;
    private readonly JxlBitReader br;
    private readonly JxlReferenceProperties references;
    private readonly bool preparesReferences;
    private readonly bool valuesAreInLeaves;
    private readonly bool clampsGradient;

    /// <summary>Initializes a new instance of the <see cref="JxlModularRowDecoder"/> class.</summary>
    /// <param name="channelTree">The tree.</param>
    /// <param name="wpState">The weighted predictor's state, or <see langword="null"/> if the tree does not use it.</param>
    /// <param name="reader">The symbol reader.</param>
    /// <param name="br">The bit reader.</param>
    /// <param name="references">The properties from earlier channels, with the channel started.</param>
    /// <param name="histogramsAreFree">Whether every histogram of the tree has one value that costs no bits.</param>
    /// <param name="clampsGradient">Whether the property W + N - NW is clamped (<see cref="JxlClampedGradient"/>).</param>
    public JxlModularRowDecoder(JxlChannelTree channelTree, JxlWeightedState wpState, JxlAnsSymbolReader reader, JxlBitReader br, JxlReferenceProperties references, bool histogramsAreFree, bool clampsGradient)
    {
        JxlFlatDecisionNode[] tree = channelTree.Nodes;
        this.tree = tree;
        this.deepTree = channelTree.DeepLookup;
        this.wpState = wpState;
        this.reader = reader;
        this.br = br;
        this.references = references;
        this.preparesReferences = !clampsGradient && this.deepTree == null && references.CanPrepare && references.Count <= MaxPreparedReferences && references.Stride >= MinPreparedSamples;
        this.clampsGradient = clampsGradient;

        // The LZ77 window needs every value, so only a reader without one can be left out. The leaves of a shared tree
        // serve other readers too.
        this.valuesAreInLeaves = histogramsAreFree && !reader.HasLz77 && !channelTree.IsShared;
        if (!this.valuesAreInLeaves)
        {
            return;
        }

        for (int i = 0; i < tree.Length; i++)
        {
            if (tree[i].Property0 == -1)
            {
                uint value = reader.ReadHybridUintClustered((int)tree[i].ChildId, br);
                tree[i].PredictorOffset = MakePixel(value, tree[i].Multiplier, tree[i].PredictorOffset);
            }
        }
    }

    /// <summary>Starts a block of rows of the reference properties.</summary>
    public void StartBlock()
    {
        this.deepTree?.StartBlock(this.references);
        for (int p = 0; this.preparesReferences && p < this.references.Count; p++)
        {
            this.references.Prepare(p);
        }
    }

    /// <summary>Decodes a row, whose reference properties are started.</summary>
    /// <param name="y">The row index.</param>
    /// <param name="row">The row.</param>
    /// <param name="topRow">The row above, or empty for row 0.</param>
    /// <param name="topTopRow">The row two above, or empty for rows 0 and 1.</param>
    /// <param name="properties">The properties, set by <see cref="JxlModularPredict.InitPropsRow"/>.</param>
    public void DecodeRow(int y, Span<int> row, ReadOnlySpan<int> topRow, ReadOnlySpan<int> topTopRow, int[] properties)
    {
        if (this.clampsGradient)
        {
            this.DecodeClampedGradientRow(row, topRow, properties);
            return;
        }

        int w = row.Length;
        JxlFlatDecisionNode[] tree = this.tree;
        JxlDeepTreeLookup deepTree = this.deepTree;
        JxlWeightedState wpState = this.wpState;
        JxlReferenceProperties references = this.references;
        int[] referenceValues = references.Values;
        int referenceStride = references.Stride;
        int referenceStart = references.RowStart;
        bool findsReferences = references.Count > 0 && !this.preparesReferences;
        bool useProperties = tree.Length > 1;
        bool valuesAreInLeaves = this.valuesAreInLeaves;
        ref readonly JxlFlatDecisionNode leaf = ref tree[0];

        // The neighbours of the first sample.
        long left = y != 0 ? topRow[0] : 0;
        long leftleft = left;
        long topleft = left;
        long top = left;
        long topright = y != 0 && w > 1 ? topRow[1] : top;
        for (int x = 0; x < w; x++)
        {
            long toprightright;
            if (y != 0)
            {
                toprightright = x + 2 < w ? topRow[x + 2] : topright;
            }
            else
            {
                topleft = left;
                top = left;
                topright = left;
                toprightright = left;
            }

            long toptop = y > 1 ? topTopRow[x] : top;
            if (useProperties)
            {
                unchecked
                {
                    properties[15] = 0;
                    properties[3] = x;
                    properties[4] = (int)(top > 0 ? top : -top);
                    properties[5] = (int)(left > 0 ? left : -left);
                    properties[6] = (int)top;
                    properties[7] = (int)left;
                    properties[8] = (int)(left - properties[9]); // the local gradient of the last sample
                    properties[9] = (int)(left + top - topleft);
                    properties[10] = (int)(left - topleft);
                    properties[11] = (int)(topleft - top);
                    properties[12] = (int)(top - topright);
                    properties[13] = (int)(top - toptop);
                    properties[14] = (int)(left - leftleft);
                }
            }

            long wpPred = 0;
            if (wpState != null)
            {
                wpPred = wpState.Predict(useProperties, x, y, w, top, left, topright, topleft, toptop, properties, JxlModularPredict.WPProp);
            }

            if (useProperties)
            {
                if (deepTree != null)
                {
                    leaf = ref tree[deepTree.Lookup(properties, x)];
                }
                else if (findsReferences)
                {
                    leaf = ref LookupReferences(tree, properties, this.references, x);
                }
                else
                {
                    for (int p = JxlModularPredict.NumNonrefProperties, i = referenceStart + x; p < properties.Length; p++, i += referenceStride)
                    {
                        properties[p] = referenceValues[i];
                    }

                    leaf = ref JxlModularPredict.Lookup(tree, properties);
                }
            }

            long guess = leaf.PredictorOffset + JxlModularPredict.PredictOne(leaf.Predictor, left, top, toptop, topleft, topright, leftleft, toprightright, wpPred);
            int value = valuesAreInLeaves
                ? unchecked((int)guess)
                : MakePixel(this.reader.ReadHybridUintClustered((int)leaf.ChildId, this.br), leaf.Multiplier, guess);
            row[x] = value;
            wpState?.UpdateErrors(value, x, y, w);

            leftleft = x == 0 ? value : left;
            left = value;
            topleft = top;
            top = topright;
            topright = toprightright;
        }
    }

    // Such a channel reaches only splits on the clamped property, and leaves with the gradient predictor. If other channels
    // use the tree too, a lookup may read more properties, but they do not change the leaf, so those of any sample do. Nor
    // does the state of the weighted predictor matter.
    private void DecodeClampedGradientRow(Span<int> row, ReadOnlySpan<int> topRow, int[] properties)
    {
        JxlFlatDecisionNode[] tree = this.tree;
        JxlDeepTreeLookup deepTree = this.deepTree;
        bool valuesAreInLeaves = this.valuesAreInLeaves;
        int left = topRow.IsEmpty ? 0 : topRow[0];
        int topleft = left;
        for (int x = 0; x < row.Length; x++)
        {
            int top = left;
            if (topRow.IsEmpty)
            {
                topleft = left;
            }
            else
            {
                top = topRow[x];
            }

            properties[JxlModularPredict.GradientProp] = JxlClampedGradient.Clamp((long)left + top - topleft);
            ref readonly JxlFlatDecisionNode leaf = ref tree[0];
            if (deepTree != null)
            {
                leaf = ref tree[deepTree.Lookup(properties, x)];
            }
            else
            {
                leaf = ref JxlModularPredict.Lookup(tree, properties);
            }

            long guess = leaf.PredictorOffset + (long)JxlModularPredict.ClampedGradient(left, top, topleft);
            left = valuesAreInLeaves
                ? unchecked((int)guess)
                : MakePixel(this.reader.ReadHybridUintClustered((int)leaf.ChildId, this.br), leaf.Multiplier, guess);
            row[x] = left;
            topleft = top;
        }
    }

    // JxlModularPredict.Lookup, which reads a reference property only when a split tests it.
    private static ref readonly JxlFlatDecisionNode LookupReferences(JxlFlatDecisionNode[] nodes, int[] properties, JxlReferenceProperties references, int x)
    {
        uint pos = 0;
        while (true)
        {
            ref readonly JxlFlatDecisionNode node = ref nodes[pos];
            if (node.Property0 < 0)
            {
                return ref node;
            }

            pos = node.ChildId + (Value(node.Property0) <= node.SplitVal0
                ? 2u | (Value(node.Properties1) <= node.SplitVals1 ? 1u : 0u)
                : Value(node.Properties0) <= node.SplitVals0 ? 1u : 0u);
        }

        int Value(int property)
        {
            int reference = property - JxlModularPredict.NumNonrefProperties;
            return reference < 0 ? properties[property] : references.Get(reference, x);
        }
    }

    private static int MakePixel(uint v, int multiplier, long offset)
    {
        long val = JxlBits.UnpackSigned(v);

        // if it overflows, it overflows, and we have a problem anyway
        return unchecked((int)((val * multiplier) + offset));
    }
}
