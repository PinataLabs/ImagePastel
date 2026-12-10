// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>
/// Packet headers that PPM or PPT moved out of the tile-part data (T.800 A.7.4, A.7.5). OpenJPEG cannot write
/// them, so the tests rewrite a fixture: its SOP and EPH markers show where each packet header starts and ends.
/// </summary>
[Trait("Format", "Jpeg2000")]
public class Jpeg2000PackedHeaderTests
{
    private const string Fixture = "rgb_sop_eph.j2k";

    [Theory]
    [InlineData(4096)]
    [InlineData(37)]
    public void Decode_HeadersInPpt_MatchesHeadersInTheTilePart(int segmentLength)
    {
        byte[] original = Jpeg2000Fixtures.ReadBytes(Fixture);
        SplitTilePart split = SplitTilePart.Of(original);

        List<byte> tilePartHeader = [];
        AddIndexedSegments(tilePartHeader, Jpeg2000CodestreamBuilder.Ppt, split.PacketHeaders, segmentLength);
        byte[] rewritten = split.Assemble(mainHeaderExtra: [], tilePartHeader.ToArray());

        AssertSameImage(original, rewritten);
    }

    [Theory]
    [InlineData(4096)]
    [InlineData(37)]
    public void Decode_HeadersInPpm_MatchesHeadersInTheTilePart(int segmentLength)
    {
        byte[] original = Jpeg2000Fixtures.ReadBytes(Fixture);
        SplitTilePart split = SplitTilePart.Of(original);

        // T.800 A.7.4: the packet headers of each tile-part follow a four-byte count of their bytes.
        byte[] stream = new byte[4 + split.PacketHeaders.Length];
        BinaryPrimitives.WriteUInt32BigEndian(stream, (uint)split.PacketHeaders.Length);
        split.PacketHeaders.CopyTo(stream, 4);
        List<byte> mainHeader = [];
        AddIndexedSegments(mainHeader, Jpeg2000CodestreamBuilder.Ppm, stream, segmentLength);
        byte[] rewritten = split.Assemble(mainHeader.ToArray(), tilePartHeaderExtra: []);

        AssertSameImage(original, rewritten);
    }

    private static void AddIndexedSegments(List<byte> destination, int marker, byte[] contents, int segmentLength)
    {
        int index = 0;
        for (int offset = 0; offset < contents.Length; offset += segmentLength)
        {
            int length = Math.Min(segmentLength, contents.Length - offset);
            byte[] indexed = new byte[1 + length];
            indexed[0] = (byte)index++;
            contents.AsSpan(offset, length).CopyTo(indexed.AsSpan(1));
            destination.AddRange(Jpeg2000CodestreamBuilder.Segment(marker, indexed));
        }
    }

    private static void AssertSameImage(byte[] expectedCodestream, byte[] actualCodestream)
    {
        Jpeg2000RawImage expected = Jpeg2000RawDecoder.DecodeCodestream(expectedCodestream, cancellationToken: TestContext.Current.CancellationToken);
        Jpeg2000RawImage actual = Jpeg2000RawDecoder.DecodeCodestream(actualCodestream, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(expected.Components.Count, actual.Components.Count);
        for (int c = 0; c < expected.Components.Count; c++)
        {
            Assert.True(expected.Components[c].Samples.Span.SequenceEqual(actual.Components[c].Samples.Span), $"component {c} differs");
        }
    }

    /// <summary>A one-tile-part codestream with SOP and EPH markers, taken apart into its headers and its packets' halves.</summary>
    private sealed class SplitTilePart
    {
        private byte[] mainHeader;
        private byte[] startOfTile;
        private byte[] tilePartHeader;
        private byte[] packetBodies;

        /// <summary>Gets every packet header with its EPH marker, joined.</summary>
        public byte[] PacketHeaders { get; private set; }

        public static SplitTilePart Of(byte[] codestream)
        {
            int startOfTile = Jpeg2000CodestreamBuilder.OffsetOf(codestream, Jpeg2000CodestreamBuilder.Sot);
            int startOfData = Jpeg2000CodestreamBuilder.OffsetOf(codestream, Jpeg2000CodestreamBuilder.Sod);
            int end = startOfTile + (int)BinaryPrimitives.ReadUInt32BigEndian(codestream.AsSpan(startOfTile + 6));

            // Neither marker can occur inside a packet: coded data never has a byte above 0x8F after 0xFF.
            List<byte> headers = [];
            List<byte> bodies = [];
            int position = startOfData + 2;
            while (position < end)
            {
                Assert.Equal(Jpeg2000CodestreamBuilder.Sop, BinaryPrimitives.ReadUInt16BigEndian(codestream.AsSpan(position)));
                int headerStart = position + 6;
                int headerEnd = IndexOfMarker(codestream, Jpeg2000CodestreamBuilder.Eph, headerStart, end) + 2;
                int next = IndexOfMarker(codestream, Jpeg2000CodestreamBuilder.Sop, headerEnd, end);
                bodies.AddRange(codestream.AsSpan(position, 6));
                headers.AddRange(codestream.AsSpan(headerStart, headerEnd - headerStart));
                bodies.AddRange(codestream.AsSpan(headerEnd, next - headerEnd));
                position = next;
            }

            return new SplitTilePart
            {
                mainHeader = codestream.AsSpan(0, startOfTile).ToArray(),
                startOfTile = codestream.AsSpan(startOfTile, 12).ToArray(),
                tilePartHeader = codestream.AsSpan(startOfTile + 12, startOfData - startOfTile - 12).ToArray(),
                packetBodies = bodies.ToArray(),
                PacketHeaders = headers.ToArray(),
            };
        }

        /// <summary>Puts the codestream back together with the packet headers left out of the tile-part data.</summary>
        public byte[] Assemble(byte[] mainHeaderExtra, byte[] tilePartHeaderExtra)
        {
            byte[] start = (byte[])this.startOfTile.Clone();
            int tilePartLength = start.Length + this.tilePartHeader.Length + tilePartHeaderExtra.Length + 2 + this.packetBodies.Length;
            BinaryPrimitives.WriteUInt32BigEndian(start.AsSpan(6), (uint)tilePartLength);
            return [.. this.mainHeader, .. mainHeaderExtra, .. start, .. this.tilePartHeader, .. tilePartHeaderExtra, 0xFF, 0x93, .. this.packetBodies, 0xFF, 0xD9];
        }

        private static int IndexOfMarker(byte[] codestream, int marker, int start, int end)
        {
            for (int i = start; i + 1 < end; i++)
            {
                if (codestream[i] == (marker >> 8) && codestream[i + 1] == (marker & 0xFF))
                {
                    return i;
                }
            }

            return end;
        }
    }
}
