// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jxl.Modular;

/// <summary>
/// An MA tree with the histograms of its leaves. It prepares the tree for each channel, or once for all channels that
/// are small.
/// </summary>
/// <remarks>
/// A departure from libjxl, which filters the tree for each channel of each group. Ten kilobytes can hold a tree of
/// thousands of nodes and hundreds of thousands of channels of a few samples, and filtering would then take far longer
/// than decoding.
/// </remarks>
internal sealed class JxlContextTree
{
    // Filtering takes about 100 ns for each node, and the shared tree up to about 50 ns more for each sample than a
    // tree made for the channel.
    private const long SamplesPerNode = 2;

    private readonly byte[] contextMap;
    private JxlChannelTree shared;
    private JxlClampedGradient clampedGradient;

    /// <summary>Initializes a new instance of the <see cref="JxlContextTree"/> class.</summary>
    /// <param name="nodes">The tree.</param>
    /// <param name="contextMap">The histogram of each leaf.</param>
    public JxlContextTree(List<JxlPropertyDecisionNode> nodes, byte[] contextMap)
    {
        this.Nodes = nodes;
        this.contextMap = contextMap;
    }

    /// <summary>Gets the nodes of the tree.</summary>
    public List<JxlPropertyDecisionNode> Nodes { get; }

    /// <summary>Returns the tree that decodes one channel.</summary>
    /// <param name="channel">The index of the channel.</param>
    /// <param name="groupId">The id of its stream.</param>
    /// <param name="samples">The number of its samples.</param>
    /// <returns>The prepared tree.</returns>
    public JxlChannelTree ForChannel(int channel, int groupId, long samples)
        => samples < SamplesPerNode * this.Nodes.Count
            ? this.shared ??= JxlChannelTree.CreateShared(this.Nodes, this.contextMap)
            : JxlChannelTree.Create(this.Nodes, this.contextMap, channel, groupId, samples);

    /// <summary>Returns whether the property W + N - NW is clamped in a channel. The shared tree does not tell.</summary>
    /// <param name="channel">The index of the channel.</param>
    /// <param name="groupId">The id of its stream.</param>
    /// <returns><see langword="true"/> if it is (<see cref="JxlClampedGradient"/>).</returns>
    public bool ClampsGradient(int channel, int groupId)
        => (this.clampedGradient ??= new JxlClampedGradient(this.Nodes)).Contains(channel, groupId);
}
