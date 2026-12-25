// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Webp.Lossless;

/// <summary>
/// Huffman table group.
/// Includes special handling for the following cases:
///  - IsTrivialLiteral: one common literal base for RED/BLUE/ALPHA (not GREEN)
///  - IsTrivialCode: only 1 code (no bit is read from the bitstream)
/// The common literal base, if applicable, is stored in 'LiteralArb'.
/// </summary>
internal sealed class HTreeGroup
{
    public HTreeGroup(HuffmanCode[][] hTrees) => this.HTrees = hTrees;

    /// <summary>
    /// Gets the Huffman trees. This has a maximum of <see cref="WebpConstants.HuffmanCodesPerMetaCode" /> (5) entry's.
    /// </summary>
    public HuffmanCode[][] HTrees { get; }

    /// <summary>
    /// Gets or sets a value indicating whether huffman trees for Red, Blue and Alpha Symbols are trivial (have a single code).
    /// </summary>
    public bool IsTrivialLiteral { get; set; }

    /// <summary>
    /// Gets or sets a the literal argb value of the pixel.
    /// If IsTrivialLiteral is true, this is the ARGB value of the pixel, with Green channel being set to zero.
    /// </summary>
    public uint LiteralArb { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether there is only one code.
    /// </summary>
    public bool IsTrivialCode { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a symbol can use no bits. Such a symbol repeats until the group changes.
    /// </summary>
    public bool CanUseNoBits { get; set; }
}
