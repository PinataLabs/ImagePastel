// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Tier1;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Tier2;

/// <summary>
/// Reads a tile's packets in order (T.800 B.9, B.10). A packet header says, for each code-block of one precinct,
/// whether the layer adds coding passes to it, how many, and how many bytes. The packet body then holds those bytes.
/// </summary>
internal ref struct PacketReader
{
    private const int SopSegmentLength = 6;
    private const int MaxLengthBits = 31;

    private readonly ReadOnlySpan<byte> body;
    private readonly ReadOnlySpan<byte> packedHeaders;
    private readonly bool headersArePacked;
    private readonly TileCodingStyle style;
    private readonly MemoryBudget budget;
    private readonly List<(CodeBlock Block, int PassCount, int Length)> contributions;
    private readonly TagTree.RasterScan inclusionScan;
    private int bodyPosition;
    private int headerPosition;

    /// <summary>Initializes a new instance of the <see cref="PacketReader"/> struct.</summary>
    /// <param name="body">The tile's tile-part data, joined.</param>
    /// <param name="packedHeaders">The tile's packet headers from PPM or PPT, joined.</param>
    /// <param name="headersArePacked">Whether the packet headers are in <paramref name="packedHeaders"/> and not in <paramref name="body"/>.</param>
    /// <param name="style">The tile's coding style.</param>
    /// <param name="budget">The memory budget.</param>
    public PacketReader(ReadOnlySpan<byte> body, ReadOnlySpan<byte> packedHeaders, bool headersArePacked, TileCodingStyle style, MemoryBudget budget)
    {
        this.body = body;
        this.packedHeaders = packedHeaders;
        this.headersArePacked = headersArePacked;
        this.style = style;
        this.budget = budget;
        this.contributions = [];
        this.inclusionScan = new TagTree.RasterScan();
        this.bodyPosition = 0;
        this.headerPosition = 0;
    }

    /// <summary>Reads the next packet, which holds <paramref name="layer"/> of <paramref name="precinct"/>.</summary>
    /// <param name="precinct">The precinct.</param>
    /// <param name="layer">The layer.</param>
    /// <param name="blockStyle">The code-block style of the precinct's tile-component.</param>
    /// <param name="keepData">Whether to record where the code-blocks' bytes are. It is <see langword="false"/> for a discarded resolution level.</param>
    /// <returns><see langword="false"/> if the data ended inside the packet. No packet can be read after that.</returns>
    public bool TryRead(Precinct precinct, int layer, CodeBlockStyle blockStyle, bool keepData)
    {
        if (this.style.UsesSopMarkers && IsMarker(this.body, this.bodyPosition, Markers.Sop))
        {
            this.bodyPosition = Math.Min(this.body.Length, this.bodyPosition + SopSegmentLength);
        }

        ReadOnlySpan<byte> header = this.headersArePacked ? this.packedHeaders.Slice(this.headerPosition) : this.body.Slice(this.bodyPosition);
        if (header.IsEmpty)
        {
            return false;
        }

        PacketBitReader bits = new(header);
        this.contributions.Clear();
        if (bits.ReadBit() == 1)
        {
            foreach (PrecinctBand band in precinct.Bands)
            {
                if (!this.TryReadBand(ref bits, band, layer, blockStyle))
                {
                    return false;
                }
            }
        }

        if (bits.IsExhausted)
        {
            return false;
        }

        bits.Align();
        int headerLength = bits.Position;
        if (this.style.UsesEphMarkers && IsMarker(header, headerLength, Markers.Eph))
        {
            headerLength += 2;
        }

        if (this.headersArePacked)
        {
            this.headerPosition += headerLength;
        }
        else
        {
            this.bodyPosition += headerLength;
        }

        foreach ((CodeBlock block, int passCount, int length) in this.contributions)
        {
            int available = Math.Min(length, this.body.Length - this.bodyPosition);
            if (keepData)
            {
                block.AddPiece(new CodeBlockPiece(this.bodyPosition, available, passCount), this.budget);
            }

            this.bodyPosition += available;
            if (available < length)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsMarker(ReadOnlySpan<byte> data, int position, int marker)
        => position + 2 <= data.Length && ((data[position] << 8) | data[position + 1]) == marker;

    /// <summary>Reads the number of coding passes a code-block gains (T.800 Table B.4).</summary>
    private static int ReadPassCount(ref PacketBitReader bits)
    {
        if (bits.ReadBit() == 0)
        {
            return 1;
        }

        if (bits.ReadBit() == 0)
        {
            return 2;
        }

        int value = bits.ReadBits(2);
        if (value != 3)
        {
            return 3 + value;
        }

        value = bits.ReadBits(5);
        return value != 31 ? 6 + value : 37 + bits.ReadBits(7);
    }

    private readonly bool TryReadBand(ref PacketBitReader bits, PrecinctBand band, int layer, CodeBlockStyle blockStyle)
    {
        if (band.Blocks.Length == 0)
        {
            return true;
        }

        // T.800 B.10.4: a block no packet has included yet codes its first layer in the inclusion tag tree. The
        // scan yields the blocks whose first layer is this one or an earlier one, and passes over the others
        // without a visit to each, so that a packet costs time for its bits and not for the precinct's size.
        this.inclusionScan.Begin(band.Inclusion, layer + 1);
        while (this.inclusionScan.TryNext(ref bits, out int i))
        {
            CodeBlock block = band.Blocks[i];
            if (block.IsIncluded)
            {
                if (bits.ReadBit() == 0)
                {
                    continue;
                }
            }
            else
            {
                int x = i % band.BlocksWide;
                int y = i / band.BlocksWide;
                int threshold = 1;
                while (!band.ZeroBitPlanes.IsBelow(ref bits, x, y, threshold))
                {
                    if (bits.IsExhausted)
                    {
                        return false;
                    }

                    threshold++;
                }

                block.ZeroBitPlanes = threshold - 1;
                block.IsIncluded = true;
            }

            int passCount = ReadPassCount(ref bits);
            while (bits.ReadBit() == 1)
            {
                block.LengthBits++;
            }

            if (bits.IsExhausted)
            {
                return false;
            }

            // The first coded bit-plane has a cleanup pass alone, and each one below it has three passes.
            int codedBitPlanes = band.Band.BitPlanes - block.ZeroBitPlanes;
            if (block.PassCount + passCount > (3 * codedBitPlanes) - 2)
            {
                throw new InvalidImageContentException("A JPEG 2000 packet header signals more coding passes than the code-block has bit-planes.");
            }

            while (passCount > 0)
            {
                int segmentPasses = Math.Min(passCount, CodingPasses.SegmentEnd(block.PassCount, blockStyle) - block.PassCount);

                // T.800 B.10.7.1: a segment's length takes Lblock bits, plus the base-2 logarithm of its passes.
                int lengthBits = block.LengthBits + GridMath.FloorLog2(segmentPasses);
                if (lengthBits > MaxLengthBits)
                {
                    throw new InvalidImageContentException("A JPEG 2000 packet header signals a codeword segment length of more than 31 bits.");
                }

                this.contributions.Add((block, segmentPasses, bits.ReadBits(lengthBits)));
                block.PassCount += segmentPasses;
                passCount -= segmentPasses;
            }
        }

        return !bits.IsExhausted;
    }
}
