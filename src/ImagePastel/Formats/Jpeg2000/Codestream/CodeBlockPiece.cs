// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// The bytes that one packet adds to one codeword segment of a code-block, and the coding passes they hold. A
/// segment that is not terminated at a layer boundary continues in the next packet's piece.
/// </summary>
internal readonly struct CodeBlockPiece
{
    public CodeBlockPiece(int offset, int length, int passCount)
    {
        this.Offset = offset;
        this.Length = length;
        this.PassCount = passCount;
    }

    /// <summary>Gets the offset of the bytes in the tile's packet data.</summary>
    public int Offset { get; }

    public int Length { get; }

    public int PassCount { get; }
}
