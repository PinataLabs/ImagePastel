// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jxl.Modular;

/// <summary>
/// Looks up the leaves of a deep MA tree for one channel. It walks the tree for the first samples, and builds a
/// <see cref="JxlDeepTree"/> only if walks of that length for the rest of the channel would take longer. So a stream of
/// many small channels, or a tree whose deep parts are rarely reached, does not pay for one that it hardly uses.
/// </summary>
internal sealed class JxlDeepTreeLookup
{
    /// <summary>
    /// The steps of a walk that take as long as building the lookup takes for each node: a step takes about 5 ns,
    /// and a node 50 to 150 ns.
    /// </summary>
    public const int StepsPerNode = 20;

    // A step leads to one of four nodes, so a walk is at most a quarter of the nodes long, and fewer samples never
    // make up for the building.
    private const int MinChannelSamples = 4 * StepsPerNode;

    // The part of that cost that is walked first, to know the length of the walks.
    private const int TrialPart = 8;

    private readonly JxlFlatDecisionNode[] tree;
    private readonly long buildSteps;
    private readonly long channelSamples;
    private JxlDeepTree deepTree;
    private JxlReferenceProperties references;
    private long samples;
    private long steps;

    private JxlDeepTreeLookup(JxlFlatDecisionNode[] tree, long channelSamples)
    {
        this.tree = tree;
        this.channelSamples = channelSamples;
        this.buildSteps = (long)StepsPerNode * tree.Length;
    }

    /// <summary>Gets a value indicating whether the faster lookup was worth building.</summary>
    public bool IsBuilt => this.deepTree != null;

    /// <summary>Prepares the lookup of <paramref name="tree"/>, if it is deep.</summary>
    /// <param name="tree">The flattened tree, made from a valid tree.</param>
    /// <param name="channelSamples">The number of samples of the channel.</param>
    /// <returns>The lookup, or <see langword="null"/> if walking the tree is always fast enough.</returns>
    public static JxlDeepTreeLookup Create(JxlFlatDecisionNode[] tree, long channelSamples)
        => channelSamples >= MinChannelSamples && JxlDeepTree.IsDeep(tree) ? new JxlDeepTreeLookup(tree, channelSamples) : null;

    /// <summary>Starts a block of rows. A channel whose tree uses no reference properties has none.</summary>
    /// <param name="references">The reference properties, with the block started.</param>
    public void StartBlock(JxlReferenceProperties references)
    {
        this.references = references;
        this.deepTree?.StartBlock(references);
    }

    /// <summary>Looks up the leaf of a sample.</summary>
    /// <param name="properties">The properties of the sample. Those from earlier channels are not read.</param>
    /// <param name="x">The column of the sample.</param>
    /// <returns>The index of a leaf with the same content as the one that <see cref="JxlModularPredict.Lookup"/> finds.</returns>
    public int Lookup(int[] properties, int x) => this.deepTree != null ? this.deepTree.Lookup(properties, x) : this.Walk(properties, x);

    // JxlModularPredict.Lookup, with a count of its steps.
    private int Walk(int[] properties, int x)
    {
        JxlReferenceProperties references = this.references;
        JxlFlatDecisionNode[] nodes = this.tree;
        uint pos = 0;
        int count = 0;
        while (nodes[pos].Property0 >= 0)
        {
            ref readonly JxlFlatDecisionNode node = ref nodes[pos];
            bool p0 = Value(node.Property0) <= node.SplitVal0;
            uint off0 = Value(node.Properties0) <= node.SplitVals0 ? 1u : 0u;
            uint off1 = 2u | (Value(node.Properties1) <= node.SplitVals1 ? 1u : 0u);
            pos = node.ChildId + (p0 ? off1 : off0);
            count++;
        }

        this.samples++;
        this.steps += count;
        if (this.steps >= this.buildSteps / TrialPart)
        {
            long stepsPerSample = this.steps / this.samples;
            if (stepsPerSample < JxlDeepTree.MinSteps || (this.channelSamples - this.samples) * stepsPerSample < this.buildSteps)
            {
                return (int)pos;
            }

            this.deepTree = JxlDeepTree.Create(nodes);
            this.deepTree.StartBlock(references);
        }

        return (int)pos;

        int Value(int property)
        {
            int reference = property - JxlModularPredict.NumNonrefProperties;
            return reference < 0 ? properties[property] : references.Get(reference, x);
        }
    }
}
