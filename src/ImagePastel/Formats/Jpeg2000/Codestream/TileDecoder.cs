// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Tier1;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Tier2;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Transform;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// Decodes one tile at a time into the image's component sample arrays: tier-2, tier-1, dequantization, the
/// inverse wavelet transform, the inverse component transform and the DC level shift.
/// </summary>
internal sealed class TileDecoder
{
    private readonly CodestreamLayout layout;
    private readonly int discardLevels;
    private readonly MemoryBudget budget;
    private readonly CancellationToken cancellationToken;
    private readonly CodeBlockDecoder blockDecoder = new();
    private readonly List<CodewordSegment> segments = [];
    private byte[] blockData = [];

    public TileDecoder(CodestreamLayout layout, int discardLevels, MemoryBudget budget, CancellationToken cancellationToken)
    {
        this.layout = layout;
        this.discardLevels = discardLevels;
        this.budget = budget;
        this.cancellationToken = cancellationToken;
    }

    /// <summary>Decodes a tile that the codestream holds tile-parts for.</summary>
    /// <param name="codestream">The codestream.</param>
    /// <param name="tileIndex">The tile's index.</param>
    /// <param name="samples">Each component's sample array, which receives the tile's samples.</param>
    public void Decode(ReadOnlySpan<byte> codestream, int tileIndex, int[][] samples)
    {
        TileParts parts = this.layout.Tiles[tileIndex];
        Tile tile = Tile.Build(this.layout, tileIndex, this.discardLevels, this.budget);

        long mark = this.budget.Mark();
        ReadOnlySpan<byte> body = this.Join(codestream, parts.Bodies);
        ReadOnlySpan<byte> packedHeaders = this.Join(parts.PackedHeaders);
        this.ReadPackets(tile, body, packedHeaders, parts.PackedHeaders is not null);

        bool transformComponents = tile.Style.UsesComponentTransform && tile.Components.Length >= 3;
        if (transformComponents)
        {
            CheckComponentTransform(tile);
        }

        // The component transform maps zeros to zeros, so it needs the arrays only if one of its components has data.
        bool transformHasData = transformComponents
            && (HasCodedBlocks(tile.Components[0]) || HasCodedBlocks(tile.Components[1]) || HasCodedBlocks(tile.Components[2]));

        TileComponentSamples[] decoded = new TileComponentSamples[tile.Components.Length];
        for (int c = 0; c < decoded.Length; c++)
        {
            this.cancellationToken.ThrowIfCancellationRequested();
            TileComponent component = tile.Components[c];
            decoded[c] = (transformHasData && c < 3) || HasCodedBlocks(component)
                ? this.DecodeComponent(component, body)
                : new TileComponentSamples(null, null);
        }

        if (transformHasData)
        {
            InverseComponentTransform(tile, decoded);
        }

        for (int c = 0; c < decoded.Length; c++)
        {
            GridRectangle target = this.layout.Size.ComponentBounds(this.layout.Size.Area, c, this.discardLevels);
            decoded[c].CopyTo(samples[c], target, tile.Components[c]);
        }

        this.budget.ReleaseTo(mark);
    }

    private static bool HasCodedBlocks(TileComponent component)
    {
        for (int r = 0; r < component.DecodedResolutions; r++)
        {
            foreach (Precinct precinct in component.Resolutions[r].Precincts.Reached())
            {
                foreach (PrecinctBand band in precinct.Bands)
                {
                    foreach (CodeBlock block in band.Blocks)
                    {
                        if (block.Pieces.Length > 0)
                        {
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    private static void CheckComponentTransform(Tile tile)
    {
        TileComponent first = tile.Components[0];
        for (int c = 1; c < 3; c++)
        {
            TileComponent other = tile.Components[c];
            if (other.DecodedBounds.Width != first.DecodedBounds.Width || other.DecodedBounds.Height != first.DecodedBounds.Height || other.IsReversible != first.IsReversible)
            {
                throw new InvalidImageContentException("The JPEG 2000 component transform needs three components of one size and one wavelet filter.");
            }
        }
    }

    private static void InverseComponentTransform(Tile tile, TileComponentSamples[] decoded)
    {
        if (tile.Components[0].IsReversible)
        {
            ComponentTransform.InverseReversible(decoded[0].Integers, decoded[1].Integers, decoded[2].Integers);
        }
        else
        {
            ComponentTransform.InverseIrreversible(decoded[0].Reals, decoded[1].Reals, decoded[2].Reals);
        }
    }

    /// <summary>Joins a tile's tile-part data. A single tile-part is used where it is.</summary>
    private ReadOnlySpan<byte> Join(ReadOnlySpan<byte> codestream, List<(int Offset, int Length)> ranges)
    {
        if (ranges.Count == 1)
        {
            return codestream.Slice(ranges[0].Offset, ranges[0].Length);
        }

        long length = 0;
        foreach ((int _, int rangeLength) in ranges)
        {
            length += rangeLength;
        }

        byte[] joined = this.budget.Allocate<byte>(length, sizeof(byte));
        int position = 0;
        foreach ((int offset, int rangeLength) in ranges)
        {
            codestream.Slice(offset, rangeLength).CopyTo(joined.AsSpan(position));
            position += rangeLength;
        }

        return joined;
    }

    private ReadOnlySpan<byte> Join(List<ArraySegment<byte>> segments)
    {
        if (segments is null)
        {
            return default;
        }

        if (segments.Count == 1)
        {
            return segments[0];
        }

        long length = 0;
        foreach (ArraySegment<byte> segment in segments)
        {
            length += segment.Count;
        }

        byte[] joined = this.budget.Allocate<byte>(length, sizeof(byte));
        int position = 0;
        foreach (ArraySegment<byte> segment in segments)
        {
            segment.AsSpan().CopyTo(joined.AsSpan(position));
            position += segment.Count;
        }

        return joined;
    }

    private void ReadPackets(Tile tile, ReadOnlySpan<byte> body, ReadOnlySpan<byte> packedHeaders, bool headersArePacked)
    {
        PacketReader reader = new(body, packedHeaders, headersArePacked, tile.Style, this.budget);
        foreach (PacketAddress packet in new PacketSequence(tile, this.budget).Packets())
        {
            this.cancellationToken.ThrowIfCancellationRequested();
            TileComponent component = tile.Components[packet.Component];
            Precinct precinct = component.Resolutions[packet.Resolution].Precincts[packet.Precinct];
            bool keepData = packet.Resolution < component.DecodedResolutions;

            if (!reader.TryRead(precinct, packet.Layer, component.Coding.CodeBlockStyle, keepData))
            {
                break;
            }
        }
    }

    private TileComponentSamples DecodeComponent(TileComponent component, ReadOnlySpan<byte> body)
    {
        GridRectangle bounds = component.DecodedBounds;
        long area = bounds.Area;
        int lineLength = Math.Max(bounds.Width, bounds.Height);
        this.budget.Charge((long)lineLength * sizeof(int));
        TileComponentSamples samples = component.IsReversible
            ? new TileComponentSamples(this.budget.Allocate<int>(area, sizeof(int)), null)
            : new TileComponentSamples(null, this.budget.Allocate<float>(area, sizeof(float)));
        if (area == 0)
        {
            return samples;
        }

        for (int r = 0; r < component.DecodedResolutions; r++)
        {
            foreach (Precinct precinct in component.Resolutions[r].Precincts.Reached())
            {
                foreach (PrecinctBand band in precinct.Bands)
                {
                    foreach (CodeBlock block in band.Blocks)
                    {
                        this.cancellationToken.ThrowIfCancellationRequested();
                        if (block.Pieces.Length > 0)
                        {
                            this.DecodeBlock(block, band.Band, component, body);
                            samples.Dequantize(this.blockDecoder.Coefficients, block, band.Band, component.RegionOfInterestShift, bounds.Width);
                        }
                    }
                }
            }
        }

        this.cancellationToken.ThrowIfCancellationRequested();
        long mark = this.budget.Mark();
        if (component.IsReversible)
        {
            InverseWavelet<int, ReversibleWavelet>.Run(samples.Integers, bounds.Width, component, this.AllocateScratch<int>(lineLength, bounds));
        }
        else
        {
            InverseWavelet<float, IrreversibleWavelet>.Run(samples.Reals, bounds.Width, component, this.AllocateScratch<float>(lineLength, bounds));
        }

        // The next component may need what the strip took.
        this.budget.ReleaseTo(mark);
        return samples;
    }

    /// <summary>
    /// Allocates the scratch buffer of the wavelet transform. One line, which the budget has been charged for, is
    /// enough; a strip of columns is faster, so the buffer grows to one if the budget allows.
    /// </summary>
    private T[] AllocateScratch<T>(int lineLength, GridRectangle bounds)
        where T : unmanaged
    {
        long extra = ((long)bounds.Height * Math.Min(bounds.Width, WaveletLayout.StripWidth)) - lineLength;
        if (extra <= 0 || extra * sizeof(int) > this.budget.Mark())
        {
            return new T[lineLength];
        }

        this.budget.Charge(extra * sizeof(int));
        return new T[lineLength + extra];
    }

    /// <summary>Gathers a code-block's bytes from the packets that carried them, and runs tier-1 on them.</summary>
    private void DecodeBlock(CodeBlock block, Subband band, TileComponent component, ReadOnlySpan<byte> body)
    {
        CodeBlockStyle style = component.Coding.CodeBlockStyle;
        int length = 0;
        foreach (CodeBlockPiece piece in block.Pieces)
        {
            length += piece.Length;
        }

        if (this.blockData.Length < length)
        {
            this.blockData = new byte[length];
        }

        this.segments.Clear();
        int position = 0;
        int segmentStart = 0;
        int segmentPasses = 0;
        int pass = 0;
        foreach (CodeBlockPiece piece in block.Pieces)
        {
            body.Slice(piece.Offset, piece.Length).CopyTo(this.blockData.AsSpan(position));
            position += piece.Length;
            pass += piece.PassCount;
            segmentPasses += piece.PassCount;
            if (pass == CodingPasses.SegmentEnd(pass - 1, style))
            {
                this.segments.Add(new CodewordSegment(segmentStart, position - segmentStart, segmentPasses));
                segmentStart = position;
                segmentPasses = 0;
            }
        }

        if (segmentPasses > 0)
        {
            this.segments.Add(new CodewordSegment(segmentStart, position - segmentStart, segmentPasses));
        }

        this.blockDecoder.Decode(this.blockData, this.segments, block.Bounds.Width, block.Bounds.Height, band.Orientation, style, band.BitPlanes - block.ZeroBitPlanes);
    }
}
