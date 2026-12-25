// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.
// Ported from libjxl (https://github.com/libjxl/libjxl) at commit ef67fde2:
// lib/jxl/modular/encoding/encoding.h and lib/jxl/modular/encoding/encoding.cc (GroupHeader, FilterTree,
// DecodeModularChannelMAANS, ValidateChannelDimensions, ModularDecode, ModularGenericDecompress).
// Copyright (c) the JPEG XL Project Authors. BSD 3-Clause License; see THIRD-PARTY-NOTICES.TXT.

using System;
using System.Collections.Generic;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jxl.Base;
using PinataLabs.ImagePastel.Formats.Jxl.Entropy;
using PinataLabs.ImagePastel.Formats.Jxl.Fields;
using PinataLabs.ImagePastel.Formats.Jxl.Modular.Transforms;
using static PinataLabs.ImagePastel.Formats.Jxl.Fields.JxlU32Distr;

namespace PinataLabs.ImagePastel.Formats.Jxl.Modular;

/// <summary>
/// Decodes Modular sub-streams. Only libjxl's general path is ported, not its four fast paths (single leaf, fjxl
/// gradient RLE, gradient-only and weighted-only lookup tables). The gradient-only one also gives other samples than the
/// general path if W + N - NW does not fit in 32 bits, and files depend on it (<see cref="JxlClampedGradient"/>).
/// </summary>
internal static class JxlModularDecoder
{
    // A deliberate departure from libjxl, which takes as many as can be coded, 273. A transform takes a few
    // bits, and its undo a pass over the channels it covers. Each Modular stream is counted on its own: the
    // global stream of a frame, and each stream of a group. A squeeze is one transform, whatever the number of
    // its steps: each step halves a side of its channels, which bounds them. IsUncountedChannelPalette leaves
    // out the palettes that an encoder may make for each channel, so the number of channels does not matter.
    private const int MaxTransforms = 32;

    // Of these, the palettes that may predict samples (IsDeltaPalette), counted in the same way. The undo of one
    // takes about ten times as long as that of another transform, and libjxl's encoder makes at most one.
    private const int MaxDeltaPalettes = 4;

    // A deliberate departure from libjxl. All palettes of a stream may have as many samples (their colours and delta
    // entries, for each of their channels) as its channels have before the transforms, and this many more. The
    // symbols of a palette may take no bits, and a colour that no sample uses is of little use to an encoder.
    // cjxl still writes one such colour at effort 1, and up to 171 samples too many in the lossy palettes of tiny
    // images. Another encoder may write the same 1,024 colours for four channels in every stream, however small.
    private const int MaxExtraPaletteSamples = 4096;

    /// <summary>
    /// Decodes a Modular sub-stream into <paramref name="image"/>, whose channels are sized beforehand.
    /// Throws <see cref="InvalidImageContentException"/> for invalid or truncated data.
    /// </summary>
    /// <param name="br">The reader.</param>
    /// <param name="image">The image to fill.</param>
    /// <param name="header">The header to fill, or <see langword="null"/> for a local one.</param>
    /// <param name="groupId">The stream id, which is a static property of the MA tree.</param>
    /// <param name="options">The channel limits.</param>
    /// <param name="undoTransforms">Whether to undo the transforms after decoding.</param>
    /// <param name="tree">The global tree, or <see langword="null"/>.</param>
    /// <param name="code">The global histograms, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">
    /// The cancellation token, checked per transform, per squeeze step and per channel. libjxl has no
    /// cancellation (#293).
    /// </param>
    public static void ModularGenericDecompress(
        JxlBitReader br,
        JxlModularImage image,
        JxlGroupHeader header,
        int groupId,
        JxlModularOptions options,
        bool undoTransforms,
        JxlContextTree tree,
        JxlAnsCode code,
        CancellationToken cancellationToken)
    {
        List<(int W, int H)> reqSizes = new(image.Channel.Count);
        foreach (JxlModularChannel c in image.Channel)
        {
            reqSizes.Add((c.W, c.H));
        }

        header ??= new JxlGroupHeader();
        ModularDecode(br, image, header, groupId, options, tree, code, cancellationToken);
        if (undoTransforms)
        {
            image.UndoTransforms(header.WpHeader, cancellationToken);
        }

        if (image.Error)
        {
            JxlThrowHelper.ThrowInvalidImageContentException("Corrupt file. Aborting.");
        }

        if (undoTransforms)
        {
            bool sameSizes = image.Channel.Count == reqSizes.Count;
            for (int c = 0; sameSizes && c < reqSizes.Count; c++)
            {
                sameSizes = reqSizes[c].W == image.Channel[c].W && reqSizes[c].H == image.Channel[c].H;
            }

            if (!sameSizes)
            {
                JxlThrowHelper.ThrowInvalidImageContentException("Undoing transforms changed the channel sizes");
            }
        }
    }

    /// <summary>
    /// Specialises the global tree for one channel and group: splits on the static properties
    /// (channel, group id) are resolved now, and the remaining tree is flattened so a lookup step
    /// descends two levels. The encoder uses it too, as libjxl's does.
    /// </summary>
    /// <param name="globalTree">The tree.</param>
    /// <param name="staticProps">The channel and the group id, or empty to leave the splits on them in the tree.</param>
    /// <param name="numProps">The number of properties the tree uses, rounded up to whole reference channels.</param>
    /// <param name="useWp">Whether the tree uses the weighted predictor or its property.</param>
    /// <returns>The flattened tree. Each leaf's <see cref="JxlFlatDecisionNode.ChildId"/> is its leaf id, not yet clustered.</returns>
    public static JxlFlatDecisionNode[] FilterTree(
        List<JxlPropertyDecisionNode> globalTree,
        ReadOnlySpan<int> staticProps,
        out int numProps,
        out bool useWp)
    {
        numProps = 0;
        bool hasWp = false;
        List<JxlFlatDecisionNode> output = new();
        Queue<int> nodes = new();
        nodes.Enqueue(0);

        // Produces a trimmed and flattened tree by doing a BFS visit of the original tree, ignoring
        // branches that are known to be false and proceeding two levels at a time to collapse nodes
        // in a flatter tree; if an inner parent node has a leaf as a child, the leaf is duplicated
        // and an implicit fake node is added. This allows to reduce the number of branches when
        // traversing the resulting flat tree.
        while (nodes.Count > 0)
        {
            int cur = nodes.Dequeue();

            // Skip nodes that we can decide now, by jumping directly to their children.
            cur = SkipStaticSplits(globalTree, staticProps, cur);
            JxlFlatDecisionNode flat = default;
            JxlPropertyDecisionNode node = globalTree[cur];
            if (node.Property == -1)
            {
                flat.Property0 = -1;
                flat.ChildId = node.LChild;
                flat.Predictor = node.Predictor;

                // libjxl's union stores the offset as 32 bits and the multiplier as signed 32 bits.
                flat.PredictorOffset = unchecked((int)node.PredictorOffset);
                flat.Multiplier = unchecked((int)node.Multiplier);
                hasWp |= node.Predictor == JxlPredictor.Weighted;
                output.Add(flat);
                continue;
            }

            flat.ChildId = (uint)(output.Count + nodes.Count + 1);

            flat.Property0 = node.Property;
            numProps = Math.Max(flat.Property0 + 1, numProps);
            flat.SplitVal0 = node.SplitVal;

            for (int i = 0; i < 2; i++)
            {
                int curChild = SkipStaticSplits(globalTree, staticProps, (int)(i == 0 ? node.LChild : node.RChild));
                JxlPropertyDecisionNode child = globalTree[curChild];
                short property;
                int splitVal;

                // We ended up in a leaf, add a placeholder decision and two copies of the leaf.
                if (child.Property == -1)
                {
                    property = 0;
                    splitVal = 0;
                    nodes.Enqueue(curChild);
                    nodes.Enqueue(curChild);
                }
                else
                {
                    property = child.Property;
                    splitVal = child.SplitVal;
                    nodes.Enqueue((int)child.LChild);
                    nodes.Enqueue((int)child.RChild);
                    numProps = Math.Max(property + 1, numProps);
                }

                if (i == 0)
                {
                    flat.Properties0 = property;
                    flat.SplitVals0 = splitVal;
                }
                else
                {
                    flat.Properties1 = property;
                    flat.SplitVals1 = splitVal;
                }
            }

            hasWp |= flat.Properties0 == JxlModularPredict.WPProp || flat.Properties1 == JxlModularPredict.WPProp || flat.Property0 == JxlModularPredict.WPProp;
            output.Add(flat);
        }

        if (numProps > JxlModularPredict.NumNonrefProperties)
        {
            numProps = ((int)JxlBits.DivCeil(numProps - JxlModularPredict.NumNonrefProperties, JxlModularPredict.ExtraPropsPerChannel) * JxlModularPredict.ExtraPropsPerChannel) + JxlModularPredict.NumNonrefProperties;
        }
        else
        {
            numProps = JxlModularPredict.NumNonrefProperties;
        }

        useWp = hasWp;
        return output.ToArray();
    }

    private static void ValidateChannelDimensions(JxlModularImage image, JxlModularOptions options)
    {
        int nbChannels = image.Channel.Count;
        foreach (bool isDc in stackalloc bool[] { true, false })
        {
            long groupDim = options.GroupDim * (isDc ? 8 : 1);
            int c = image.NbMetaChannels;
            for (; c < nbChannels; c++)
            {
                JxlModularChannel ch = image.Channel[c];
                if (ch.W > options.GroupDim || ch.H > options.GroupDim)
                {
                    break;
                }
            }

            for (; c < nbChannels; c++)
            {
                JxlModularChannel ch = image.Channel[c];
                if (ch.W == 0 || ch.H == 0)
                {
                    continue; // skip empty
                }

                bool isDcChannel = Math.Min(ch.HShift, ch.VShift) >= 3;
                if (isDcChannel != isDc)
                {
                    continue;
                }

                int shift = Math.Max(ch.HShift, ch.VShift);
                long tileDim = shift >= 63 ? 0 : groupDim >> shift;
                if (tileDim == 0)
                {
                    JxlThrowHelper.ThrowInvalidImageContentException("Inconsistent transforms");
                }
            }
        }
    }

    // Whether the undo of a transform is a palette's that predicts samples (JxlPalette.InvPalette). With a
    // predictor, it does so without delta entries too, as an index below zero selects a built-in one.
    private static bool IsDeltaPalette(JxlTransform transform)
        => transform.Id == JxlTransformId.Palette && (transform.NbDeltas != 0 || transform.Predictor != JxlPredictor.Zero);

    // Whether a transform is left out of MaxTransforms: a palette of one channel, as libjxl's encoder makes for
    // each channel whose values are few. Its undo is one look-up for each sample. All the palettes left out may
    // cover as many samples as the stream has, which is one palette for each channel, and each may have a colour
    // for each sample. The rest count, and so do those of a channel without samples, which would otherwise take
    // nothing from the allowance.
    private static bool IsUncountedChannelPalette(JxlModularImage image, JxlTransform transform, ref long samplesLeft)
    {
        if (transform.Id != JxlTransformId.Palette || transform.NumC != 1 || IsDeltaPalette(transform) || transform.BeginC >= image.Channel.Count)
        {
            return false;
        }

        JxlModularChannel channel = image.Channel[(int)transform.BeginC];
        long samples = (long)channel.W * channel.H;
        if (samples == 0 || samples > samplesLeft || transform.NbColors > samples)
        {
            return false;
        }

        samplesLeft -= samples;
        return true;
    }

    private static void ModularDecode(
        JxlBitReader br,
        JxlModularImage image,
        JxlGroupHeader header,
        int groupId,
        JxlModularOptions options,
        JxlContextTree globalTree,
        JxlAnsCode globalCode,
        CancellationToken cancellationToken)
    {
        if (image.Channel.Count == 0)
        {
            return;
        }

        // Decode transforms.
        JxlBundle.Read(br, header);
        br.EnsureAllReadsWithinBounds("ModularDecode");

        image.Transform = new List<JxlTransform>(header.Transforms);
        long channelPaletteSamplesLeft = 0;
        foreach (JxlModularChannel channel in image.Channel)
        {
            channelPaletteSamplesLeft += (long)channel.W * channel.H;
        }

        long paletteSamplesLeft = channelPaletteSamplesLeft + MaxExtraPaletteSamples;
        int countedTransforms = 0;
        int deltaPalettes = 0;
        foreach (JxlTransform transform in image.Transform)
        {
            if (IsDeltaPalette(transform) && ++deltaPalettes > MaxDeltaPalettes)
            {
                JxlThrowHelper.ThrowInvalidImageContentException($"A Modular stream has more than {MaxDeltaPalettes} delta palettes");
            }

            if (!IsUncountedChannelPalette(image, transform, ref channelPaletteSamplesLeft) && ++countedTransforms > MaxTransforms)
            {
                JxlThrowHelper.ThrowInvalidImageContentException($"A Modular stream has more than {MaxTransforms} transforms");
            }

            if (transform.Id == JxlTransformId.Palette)
            {
                // At most 2^31, so that the difference cannot overflow.
                paletteSamplesLeft -= ((long)transform.NbColors + transform.NbDeltas) * transform.NumC;
                if (paletteSamplesLeft < 0)
                {
                    JxlThrowHelper.ThrowInvalidImageContentException($"The palettes of a Modular stream have more than {MaxExtraPaletteSamples} samples over those of its channels");
                }
            }

            transform.MetaApply(image, cancellationToken);
        }

        if (image.Error)
        {
            JxlThrowHelper.ThrowInvalidImageContentException("Corrupt file. Aborting.");
        }

        ValidateChannelDimensions(image, options);

        int nbChannels = image.Channel.Count;

        int numChans = 0;
        int distanceMultiplier = 0;
        for (int i = 0; i < nbChannels; i++)
        {
            JxlModularChannel channel = image.Channel[i];
            if (i >= image.NbMetaChannels && (channel.W > options.MaxChanSize || channel.H > options.MaxChanSize))
            {
                break;
            }

            if (channel.W == 0 || channel.H == 0)
            {
                continue; // skip empty channels
            }

            if (channel.W > distanceMultiplier)
            {
                distanceMultiplier = channel.W;
            }

            numChans++;
        }

        if (numChans == 0)
        {
            return;
        }

        // Read tree.
        JxlContextTree tree;
        JxlAnsCode code;
        if (!header.UseGlobalTree)
        {
            long maxTreeSize = 1024;
            for (int i = 0; i < nbChannels; i++)
            {
                JxlModularChannel channel = image.Channel[i];
                if (i >= image.NbMetaChannels && (channel.W > options.MaxChanSize || channel.H > options.MaxChanSize))
                {
                    break;
                }

                long pixels = (long)channel.W * channel.H;
                maxTreeSize += pixels;
            }

            maxTreeSize = Math.Min(1 << 20, maxTreeSize);
            List<JxlPropertyDecisionNode> nodes = JxlMaTree.DecodeTree(br, maxTreeSize);
            code = new JxlAnsCode();
            tree = new JxlContextTree(nodes, JxlEntropyDecoder.DecodeHistograms(br, (nodes.Count + 1) / 2, code));
        }
        else
        {
            if (globalTree == null || globalCode == null || globalTree.Nodes.Count == 0)
            {
                JxlThrowHelper.ThrowInvalidImageContentException("No global tree available but one was requested");
            }

            tree = globalTree;
            code = globalCode;
        }

        // Read channels.
        JxlAnsSymbolReader reader = new(code, br, distanceMultiplier);
        JxlEarlierChannels channels = new(image);
        for (int nextChannel = 0; nextChannel < nbChannels; nextChannel++)
        {
            JxlModularChannel channel = image.Channel[nextChannel];
            if (nextChannel >= image.NbMetaChannels && (channel.W > options.MaxChanSize || channel.H > options.MaxChanSize))
            {
                break;
            }

            if (channel.W == 0 || channel.H == 0)
            {
                continue; // skip empty channels
            }

            cancellationToken.ThrowIfCancellationRequested();
            DecodeModularChannelMaAns(br, reader, tree, header.WpHeader, nextChannel, groupId, channels);

            // Truncated group.
            br.EnsureAllReadsWithinBounds("ModularDecode");
        }

        if (!reader.CheckAnsFinalState)
        {
            JxlThrowHelper.ThrowInvalidImageContentException("ANS decode final state failed");
        }
    }

    private static int SkipStaticSplits(List<JxlPropertyDecisionNode> tree, ReadOnlySpan<int> staticProps, int cur)
    {
        while (!staticProps.IsEmpty && tree[cur].Property < JxlModularPredict.NumStaticProperties && tree[cur].Property != -1)
        {
            cur = (int)(staticProps[tree[cur].Property] > tree[cur].SplitVal ? tree[cur].LChild : tree[cur].RChild);
        }

        return cur;
    }

    // libjxl's "slow track" (no weighted predictor) and "slowest track" (with it): the general path.
    // Returns the number of rows whose samples were decoded; the others were copied from the row above.
    internal static int DecodeModularChannelMaAns(
        JxlBitReader br,
        JxlAnsSymbolReader reader,
        JxlContextTree contextTree,
        JxlWeightedHeader wpHeader,
        int chan,
        int groupId,
        JxlEarlierChannels channels)
    {
        JxlModularChannel channel = channels.Image.Channel[chan];
        if (channel.W == 0 || channel.H == 0)
        {
            return 0;
        }

        int w = channel.W;
        JxlChannelTree tree = contextTree.ForChannel(chan, groupId, (long)w * channel.H);
        bool histogramsAreFree = tree.HistogramsAreFree(reader, br);
        JxlReferenceProperties references = tree.References;
        bool hasReferences = references.Count > 0;
        if (hasReferences)
        {
            references.StartChannel(channels, chan);
        }

        int[] properties = new int[JxlModularPredict.NumNonrefProperties + references.Count];
        JxlWeightedState wpState = tree.UsesWeightedPredictor ? new JxlWeightedState(wpHeader, w) : null;
        JxlRepeatedRows repeatedRows = histogramsAreFree || reader.HasLz77 ? new JxlRepeatedRows(tree.YSplits, wpState, w) : null;
        JxlModularRowDecoder rowDecoder = new(tree, wpState, reader, br, references, histogramsAreFree, contextTree.ClampsGradient(chan, groupId));
        int decodedRows = 0;
        bool startsBlock = false;
        for (int y = 0; y < channel.H; y++)
        {
            Span<int> p = channel.Row(y);
            ReadOnlySpan<int> top = y > 0 ? channel.Row(y - 1) : Span<int>.Empty;
            ReadOnlySpan<int> topTop = y > 1 ? channel.Row(y - 2) : Span<int>.Empty;
            JxlModularPredict.InitPropsRow(properties, chan, groupId, y);
            startsBlock |= hasReferences && references.StartRow(y);

            if (repeatedRows != null)
            {
                if (repeatedRows.HasInputsOfRowAbove(y, references) && reader.TryRepeat(w, histogramsAreFree))
                {
                    top.CopyTo(p);
                    repeatedRows.RowDone(y, p, top, copied: true);
                    continue;
                }

                repeatedRows.BeforeDecodedRow(y);
            }

            // A block whose rows are all copied needs no properties.
            if (startsBlock)
            {
                rowDecoder.StartBlock();
                startsBlock = false;
            }

            decodedRows++;
            rowDecoder.DecodeRow(y, p, top, topTop, properties);
            repeatedRows?.RowDone(y, p, top, copied: false);
        }

        return decodedRows;
    }
}
