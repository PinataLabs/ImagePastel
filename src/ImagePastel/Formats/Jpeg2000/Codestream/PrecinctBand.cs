// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Formats.Jpeg2000.Tier2;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>The code-blocks of one sub-band that lie in one precinct, and the two tag trees that packet headers code them with.</summary>
internal sealed class PrecinctBand
{
    public PrecinctBand(Subband band, CodeBlock[] blocks, int blocksWide)
    {
        this.Band = band;
        this.Blocks = blocks;
        this.BlocksWide = blocksWide;
        if (blocks.Length > 0)
        {
            int blocksHigh = blocks.Length / blocksWide;
            this.Inclusion = new TagTree(blocksWide, blocksHigh);
            this.ZeroBitPlanes = new TagTree(blocksWide, blocksHigh);
        }
    }

    public Subband Band { get; }

    /// <summary>Gets the code-blocks in raster order.</summary>
    public CodeBlock[] Blocks { get; }

    public int BlocksWide { get; }

    /// <summary>Gets the tree of the first layer that includes each code-block.</summary>
    public TagTree Inclusion { get; }

    /// <summary>Gets the tree of each code-block's number of zero bit-planes.</summary>
    public TagTree ZeroBitPlanes { get; }
}
