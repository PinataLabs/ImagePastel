// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Tier2;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>The work that packet headers may cost, with hand-built packets that OpenJPEG does not write.</summary>
[Trait("Format", "Jpeg2000")]
public class Jpeg2000PacketHeaderCostTests
{
    private const int MaxLayers = 65535;

    // The precinct holds no code-blocks, only room for them, so a reader that looks at one fails. A reader that
    // visits the nodes of the tag tree under the root queues them, which allocates.
    [Fact]
    public void TryRead_PacketsThatIncludeNoBlockOfAHugePrecinct_ReadOnlyTheRootOfTheTagTree()
    {
        const int Packets = 4096;
        const int BlocksWide = 1024;
        byte[] packets = new byte[Packets];
        packets.AsSpan().Fill(0x80);
        Precinct precinct = new([new PrecinctBand(null, new CodeBlock[BlocksWide * BlocksWide], BlocksWide)]);
        CodestreamLayout layout = ReadLayout([.. Jpeg2000CodestreamBuilder.StartAndSize(1, 1, 1, 1, 1), .. CodingStyle(codeBlockExponent: 2), .. Quantization()]);
        PacketReader reader = new(packets, default, false, layout.Main.Style, new MemoryBudget(0));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int layer = 0; layer < Packets; layer++)
        {
            if (!reader.TryRead(precinct, layer, default, keepData: true))
            {
                Assert.Fail($"The data ended in packet {layer}.");
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated != 0)
            {
                Assert.Fail($"The reader had allocated {allocated} bytes after packet {layer}.");
            }
        }

        Assert.False(reader.TryRead(precinct, Packets, default, keepData: true));
    }

    [Fact]
    public void Decode_PacketsThatIncludeNoBlockOfAHugePrecinct_DecodesNoSamples()
    {
        // One precinct of 1024 x 1024 code-blocks. Each packet is the byte 0x80: it is not empty, and its second
        // bit raises the root of the inclusion tag tree above the layer, so the packet includes no code-block.
        const int Packets = 4096;
        byte[] packets = new byte[Packets];
        packets.AsSpan().Fill(0x80);
        byte[] codestream =
        [
            .. Jpeg2000CodestreamBuilder.StartAndSize(4096, 4096, 1, 4096, 4096),
            .. CodingStyle(codeBlockExponent: 2),
            .. Quantization(),
            .. TilePart(packets),
        ];

        Jpeg2000RawImage image = Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(4096 * 4096, image.Components[0].Samples.Length);
        foreach (int sample in image.Components[0].Samples.Span)
        {
            if (sample != 128)
            {
                Assert.Fail($"A sample is {sample}.");
            }
        }
    }

    [Fact]
    public void Decode_TokenCancelledBeforePacketsAreRead_ThrowsBeforeTheLastPacket()
    {
        const int Components = 64;
        const int Packets = (Components * MaxLayers) - 1;
        byte[] packets = new byte[Packets + 4];
        new byte[] { 0xFF, 0x7F, 0x7F, 0x00 }.CopyTo(packets, Packets);
        byte[] codestream =
        [
            .. Jpeg2000CodestreamBuilder.StartAndSize(1, 1, Components, 1, 1),
            .. CodingStyle(codeBlockExponent: 6),
            .. Quantization(),
            .. TilePart(packets),
        ];

        // The last packet is invalid, so a decode that reads it throws for that and not for the token. The tile
        // decoder is called directly, as the calls that lead to it check the token too, before any packet.
        Assert.Throws<InvalidImageContentException>(() => DecodeFirstTile(codestream, TestContext.Current.CancellationToken));
        Assert.Throws<OperationCanceledException>(() => DecodeFirstTile(codestream, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Packets_TokenCancelledBetweenPackets_ThrowsAtTheNextPacket()
    {
        CodestreamLayout layout = ReadLayout(
        [
            .. Jpeg2000CodestreamBuilder.StartAndSize(1, 1, 1, 1, 1),
            .. CodingStyle(codeBlockExponent: 6),
            .. Quantization(),
            .. TilePart([]),
        ]);
        MemoryBudget budget = new(1 << 30);
        using CancellationTokenSource cancellation = new();
        using IEnumerator<PacketAddress> packets = new PacketSequence(Tile.Build(layout, 0, 0, budget), budget).Packets(cancellation.Token).GetEnumerator();

        for (int i = 0; i < 1000; i++)
        {
            Assert.True(packets.MoveNext());
        }

        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => packets.MoveNext());
    }

    private static void DecodeFirstTile(byte[] codestream, CancellationToken cancellationToken)
    {
        CodestreamLayout layout = ReadLayout(codestream);
        int[][] samples = new int[layout.Size.Components.Length][];
        for (int c = 0; c < samples.Length; c++)
        {
            samples[c] = new int[1];
        }

        new TileDecoder(layout, 0, new MemoryBudget(1 << 30), cancellationToken).Decode(codestream, 0, samples);
    }

    private static CodestreamLayout ReadLayout(byte[] codestream)
    {
        BigEndianReader reader = new(codestream);
        ImageSize size = CodestreamLayout.ReadImageSize(ref reader);
        return CodestreamLayout.Read(ref reader, size);
    }

    /// <summary>Builds a COD segment: L-R-C-P, 65535 layers, no decomposition, square code-blocks, the 5-3 filter and one precinct.</summary>
    private static byte[] CodingStyle(byte codeBlockExponent)
        => Jpeg2000CodestreamBuilder.Segment(Jpeg2000CodestreamBuilder.Cod, [0x00, 0, 0xFF, 0xFF, 0, 0, (byte)(codeBlockExponent - 2), (byte)(codeBlockExponent - 2), 0, 1]);

    /// <summary>Builds a QCD segment: no quantization, two guard bits and an exponent of 8.</summary>
    private static byte[] Quantization() => Jpeg2000CodestreamBuilder.Segment(0xFF5C, [0x40, 0x40]);

    /// <summary>Builds the only tile-part of tile 0, which runs to the end of the codestream.</summary>
    private static byte[] TilePart(byte[] packets)
        => [0xFF, 0x90, 0, 10, 0, 0, 0, 0, 0, 0, 0, 1, 0xFF, 0x93, .. packets, 0xFF, 0xD9];
}
