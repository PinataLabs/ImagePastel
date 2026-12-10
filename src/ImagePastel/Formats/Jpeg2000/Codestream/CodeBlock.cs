// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// A code-block (T.800 B.7): a rectangle of one sub-band that tier-1 codes on its own. Tier-2 fills in what the
/// packet headers say about it and where its coded bytes are.
/// </summary>
internal sealed class CodeBlock
{
    private const int PieceBytes = 12;

    private CodeBlockPiece[] pieces = [];
    private int pieceCount;

    public CodeBlock(GridRectangle bounds) => this.Bounds = bounds;

    /// <summary>Gets the block's area in its sub-band's coordinates.</summary>
    public GridRectangle Bounds { get; }

    /// <summary>Gets or sets a value indicating whether a packet has included the block yet.</summary>
    public bool IsIncluded { get; set; }

    /// <summary>Gets or sets the number of most significant bit-planes that are all zero and not coded.</summary>
    public int ZeroBitPlanes { get; set; }

    /// <summary>Gets or sets <c>Lblock</c> (T.800 B.10.7.1): the base number of bits in a segment length.</summary>
    public int LengthBits { get; set; } = 3;

    /// <summary>Gets or sets the number of coding passes the packet headers have signalled so far.</summary>
    public int PassCount { get; set; }

    /// <summary>Gets the runs of coded bytes that tier-2 kept for the block, in coding pass order.</summary>
    public ReadOnlySpan<CodeBlockPiece> Pieces => this.pieces.AsSpan(0, this.pieceCount);

    public void AddPiece(CodeBlockPiece piece, MemoryBudget budget)
    {
        if (this.pieceCount == this.pieces.Length)
        {
            int capacity = Math.Max(1, this.pieces.Length * 2);
            budget.Charge((long)(capacity - this.pieces.Length) * PieceBytes);
            Array.Resize(ref this.pieces, capacity);
        }

        this.pieces[this.pieceCount++] = piece;
    }
}
