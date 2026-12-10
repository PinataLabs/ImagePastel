// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>
/// Which coding parameters win when several marker segments set them (T.800 A.6.2): a tile-part header over the
/// main header, and COC and QCC over COD and QCD. OpenJPEG writes COD and QCD in the main header alone, so the
/// tests put wrong values where they must lose and the fixture's own values where they must win.
/// </summary>
[Trait("Format", "Jpeg2000")]
public class Jpeg2000ParameterPrecedenceTests
{
    private const string Fixture = "rgb_no_mct.j2k";
    private const int Coc = 0xFF53;
    private const int Qcd = 0xFF5C;
    private const int Qcc = 0xFF5D;

    [Fact]
    public void Decode_WrongMainHeaderParameters_ChangeTheImage()
    {
        byte[] original = Jpeg2000Fixtures.ReadBytes(Fixture);
        Headers headers = Headers.Of(original);

        byte[] damaged = headers.Assemble(headers.WrongCodingStyle, headers.WrongQuantization, mainExtra: [], tilePartExtra: []);

        Assert.False(DecodesTheSame(original, damaged));
    }

    [Fact]
    public void Decode_ComponentSegments_OverrideTheMainDefaults()
    {
        byte[] original = Jpeg2000Fixtures.ReadBytes(Fixture);
        Headers headers = Headers.Of(original);
        List<byte> perComponent = [];
        for (int c = 0; c < 3; c++)
        {
            perComponent.AddRange(headers.ComponentCodingStyle(c, headers.CodingStyle));
            perComponent.AddRange(headers.ComponentQuantization(c, headers.Quantization));
        }

        byte[] rewritten = headers.Assemble(headers.WrongCodingStyle, headers.WrongQuantization, perComponent.ToArray(), tilePartExtra: []);

        Assert.True(DecodesTheSame(original, rewritten));
    }

    [Fact]
    public void Decode_TilePartDefaults_OverrideTheMainHeader()
    {
        byte[] original = Jpeg2000Fixtures.ReadBytes(Fixture);
        Headers headers = Headers.Of(original);
        List<byte> wrongPerComponent = [];
        for (int c = 0; c < 3; c++)
        {
            wrongPerComponent.AddRange(headers.ComponentCodingStyle(c, headers.WrongCodingStyle));
            wrongPerComponent.AddRange(headers.ComponentQuantization(c, headers.WrongQuantization));
        }

        // The tile's COD and QCD win over the main header's COC and QCC too.
        byte[] rewritten = headers.Assemble(headers.WrongCodingStyle, headers.WrongQuantization, wrongPerComponent.ToArray(), [.. headers.CodingStyle, .. headers.Quantization]);

        Assert.True(DecodesTheSame(original, rewritten));
    }

    [Fact]
    public void Decode_TilePartComponentSegments_OverrideTheTilePartDefaults()
    {
        byte[] original = Jpeg2000Fixtures.ReadBytes(Fixture);
        Headers headers = Headers.Of(original);
        List<byte> tilePart = [.. headers.WrongCodingStyle, .. headers.WrongQuantization];
        for (int c = 0; c < 3; c++)
        {
            tilePart.AddRange(headers.ComponentCodingStyle(c, headers.CodingStyle));
            tilePart.AddRange(headers.ComponentQuantization(c, headers.Quantization));
        }

        byte[] rewritten = headers.Assemble(headers.CodingStyle, headers.Quantization, mainExtra: [], tilePart.ToArray());

        Assert.True(DecodesTheSame(original, rewritten));
    }

    private static bool DecodesTheSame(byte[] expectedCodestream, byte[] actualCodestream)
    {
        Jpeg2000RawImage expected = Jpeg2000RawDecoder.DecodeCodestream(expectedCodestream, cancellationToken: TestContext.Current.CancellationToken);
        Jpeg2000RawImage actual;
        try
        {
            actual = Jpeg2000RawDecoder.DecodeCodestream(actualCodestream, cancellationToken: TestContext.Current.CancellationToken);
        }
        catch (InvalidImageContentException)
        {
            return false;
        }

        for (int c = 0; c < expected.Components.Count; c++)
        {
            if (!expected.Components[c].Samples.Span.SequenceEqual(actual.Components[c].Samples.Span))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A one-tile-part codestream taken apart, with its COD and QCD segments and wrong variants of them.</summary>
    private sealed class Headers
    {
        private byte[] beforeCodingStyle;
        private byte[] betweenQuantizationAndTilePart;
        private byte[] startOfTile;
        private byte[] tilePartHeader;
        private byte[] data;

        /// <summary>Gets the fixture's COD segment.</summary>
        public byte[] CodingStyle { get; private set; }

        /// <summary>Gets the fixture's QCD segment.</summary>
        public byte[] Quantization { get; private set; }

        /// <summary>Gets a COD segment with vertically causal contexts, which the fixture's code-blocks were not coded with.</summary>
        public byte[] WrongCodingStyle
        {
            get
            {
                byte[] segment = (byte[])this.CodingStyle.Clone();
                segment[12] |= 0x08;
                return segment;
            }
        }

        /// <summary>Gets a QCD segment with one guard bit more, which moves every code-block's first bit-plane.</summary>
        public byte[] WrongQuantization
        {
            get
            {
                byte[] segment = (byte[])this.Quantization.Clone();
                segment[4] += 0x20;
                return segment;
            }
        }

        public static Headers Of(byte[] codestream)
        {
            int codingStyle = Jpeg2000CodestreamBuilder.OffsetOf(codestream, Jpeg2000CodestreamBuilder.Cod);
            int quantization = Jpeg2000CodestreamBuilder.OffsetOf(codestream, Qcd);
            int startOfTile = Jpeg2000CodestreamBuilder.OffsetOf(codestream, Jpeg2000CodestreamBuilder.Sot);
            int startOfData = Jpeg2000CodestreamBuilder.OffsetOf(codestream, Jpeg2000CodestreamBuilder.Sod);
            int codingStyleEnd = codingStyle + 2 + BinaryPrimitives.ReadUInt16BigEndian(codestream.AsSpan(codingStyle + 2));
            int quantizationEnd = quantization + 2 + BinaryPrimitives.ReadUInt16BigEndian(codestream.AsSpan(quantization + 2));

            // OpenJPEG writes QCD straight after COD.
            Assert.Equal(codingStyleEnd, quantization);
            return new Headers
            {
                beforeCodingStyle = codestream.AsSpan(0, codingStyle).ToArray(),
                CodingStyle = codestream.AsSpan(codingStyle, codingStyleEnd - codingStyle).ToArray(),
                Quantization = codestream.AsSpan(quantization, quantizationEnd - quantization).ToArray(),
                betweenQuantizationAndTilePart = codestream.AsSpan(quantizationEnd, startOfTile - quantizationEnd).ToArray(),
                startOfTile = codestream.AsSpan(startOfTile, 12).ToArray(),
                tilePartHeader = codestream.AsSpan(startOfTile + 12, startOfData - startOfTile - 12).ToArray(),
                data = codestream.AsSpan(startOfData).ToArray(),
            };
        }

        /// <summary>Builds a COC segment for a component from a COD segment's precinct flag and <c>SPcod</c>.</summary>
        public byte[] ComponentCodingStyle(int component, byte[] codingStyle)
            => Jpeg2000CodestreamBuilder.Segment(Coc, [(byte)component, (byte)(codingStyle[4] & 1), .. codingStyle.AsSpan(9)]);

        /// <summary>Builds a QCC segment for a component from a QCD segment's contents.</summary>
        public byte[] ComponentQuantization(int component, byte[] quantization)
            => Jpeg2000CodestreamBuilder.Segment(Qcc, [(byte)component, .. quantization.AsSpan(4)]);

        public byte[] Assemble(byte[] codingStyle, byte[] quantization, byte[] mainExtra, byte[] tilePartExtra)
        {
            byte[] start = (byte[])this.startOfTile.Clone();
            uint tilePartLength = BinaryPrimitives.ReadUInt32BigEndian(start.AsSpan(6)) + (uint)tilePartExtra.Length;
            BinaryPrimitives.WriteUInt32BigEndian(start.AsSpan(6), tilePartLength);
            return [.. this.beforeCodingStyle, .. codingStyle, .. quantization, .. this.betweenQuantizationAndTilePart, .. mainExtra, .. start, .. this.tilePartHeader, .. tilePartExtra, .. this.data];
        }
    }
}
