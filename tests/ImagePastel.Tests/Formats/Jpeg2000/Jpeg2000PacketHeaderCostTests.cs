// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>The time that packet headers may cost, with hand-built packets that OpenJPEG does not write.</summary>
[Trait("Format", "Jpeg2000")]
public class Jpeg2000PacketHeaderCostTests
{
    private const int MaxLayers = 65535;

    [Fact]
    public void Decode_PacketsThatIncludeNoBlockOfAHugePrecinct_CostTimeInProportionToTheirBytes()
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

        Stopwatch stopwatch = Stopwatch.StartNew();
        Jpeg2000RawImage image = Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: TestContext.Current.CancellationToken);
        TimeSpan elapsed = stopwatch.Elapsed;

        // No code-block has data, so every sample is the DC level.
        Assert.Equal(4096 * 4096, image.Components[0].Samples.Length);
        foreach (int sample in image.Components[0].Samples.Span)
        {
            if (sample != 128)
            {
                Assert.Fail($"A sample is {sample}.");
            }
        }

        // Reading each packet across all the precinct's code-blocks took a debug build about 0.2 s per packet.
        Assert.True(elapsed < TimeSpan.FromSeconds(5), $"The decode took {elapsed}.");
    }

    [Fact]
    public void Decode_TokenCancelledWhilePacketsAreRead_ThrowsBeforeTheLastPacket()
    {
        // 64 components of one sample and 65535 layers give 4 million packets. Each is the empty packet 0x00,
        // and the last one signals more coding passes than a code-block has. A decode that reads every packet
        // therefore throws InvalidImageContentException, and one that sees the cancellation first does not.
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

        Assert.Throws<InvalidImageContentException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: TestContext.Current.CancellationToken));

        // A thread of its own cancels, because a timer's callback waits for a free thread pool thread.
        using CancellationTokenSource cancellation = new();
        Thread canceller = new(() =>
        {
            Thread.Sleep(1);
            cancellation.Cancel();
        });
        canceller.Start();
        Assert.Throws<OperationCanceledException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: cancellation.Token));
        canceller.Join();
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
