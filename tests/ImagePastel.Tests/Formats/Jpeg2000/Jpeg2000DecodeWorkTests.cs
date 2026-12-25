// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>The memory a decode takes for what the headers declare and the packets do not fill.</summary>
[Trait("Format", "Jpeg2000")]
public class Jpeg2000DecodeWorkTests
{
    private const int Side = 1024;

    // The samples take 4 bytes each per component. The coefficients of a tile would take as much again.
    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public void Decode_TileWithoutCodedBlocks_AllocatesNoCoefficients(int components, bool irreversible)
    {
        byte[] codestream = EmptyPackets(Side, components, irreversible);
        long samples = (long)Side * Side * sizeof(int) * components;
        Jpeg2000RawDecoderOptions options = new() { MaxMemoryBytes = samples + (samples / 2) };

        Jpeg2000RawImage image = Jpeg2000RawDecoder.DecodeCodestream(codestream, options, TestContext.Current.CancellationToken);

        Assert.Equal(components, image.Components.Count);
        foreach (Jpeg2000Component component in image.Components)
        {
            Assert.Equal(Side * Side, component.Samples.Length);
            Assert.DoesNotContain(component.Samples.ToArray(), sample => sample != 128);
        }
    }

    [Fact]
    public void Decode_ImageOverTheAllocatorLimit_ThrowsBeforeItAllocatesTheComponents()
    {
        byte[] codestream = EmptyPackets(2 * Side, 3, irreversible: false);
        Configuration configuration = Configuration.CreateDefaultInstance();
        configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 1 });
        Jpeg2000Decoder decoder = new();

        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidMemoryOperationException>(() => decoder.Decode<Rgba32>(configuration, new MemoryStream(codestream), TestContext.Current.CancellationToken));
        Assert.Throws<InvalidMemoryOperationException>(() => decoder.Decode(configuration, new MemoryStream(codestream), TestContext.Current.CancellationToken));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 1024 * 1024, $"The refused decodes allocated {allocated} bytes.");
    }

    // The limit is on the image alone, so an image that just fits still loads.
    [Fact]
    public void Decode_ImageAtTheAllocatorLimit_Loads()
    {
        byte[] codestream = EmptyPackets(Side, 1, irreversible: false);
        Configuration configuration = Configuration.CreateDefaultInstance();
        configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 1 });

        using Image image = new Jpeg2000Decoder().Decode(configuration, new MemoryStream(codestream), TestContext.Current.CancellationToken);

        Assert.IsType<Image<L8>>(image);
        Assert.Equal(Side, image.Width);
    }

    // One precinct for each sample, and one packet. Building every precinct would take hundreds of bytes for each.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Decode_PrecinctsWithoutPackets_AreNotBuilt(byte progressionOrder)
    {
        const int PrecinctSide = 512;
        byte[] codestream =
        [
            .. Jpeg2000CodestreamBuilder.StartAndSize(PrecinctSide, PrecinctSide, 1, PrecinctSide, PrecinctSide),
            .. Jpeg2000CodestreamBuilder.Segment(Jpeg2000CodestreamBuilder.Cod, [1, progressionOrder, 0, 1, 0, 0, 4, 4, 0, 1, 0]),
            .. Jpeg2000CodestreamBuilder.Segment(0xFF5C, [0x40, 0x40]),
            0xFF, 0x90, 0, 10, 0, 0, 0, 0, 0, 0, 0, 1, 0xFF, 0x93, 0x00, 0xFF, 0xD9,
        ];

        long before = GC.GetAllocatedBytesForCurrentThread();
        Jpeg2000RawImage image = Jpeg2000RawDecoder.DecodeCodestream(codestream, new Jpeg2000RawDecoderOptions(), TestContext.Current.CancellationToken);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(PrecinctSide * PrecinctSide, image.Components[0].Samples.Length);
        Assert.True(allocated < 32 * PrecinctSide * PrecinctSide, $"The decode allocated {allocated} bytes.");
    }

    // The wavelet transform takes a larger buffer if the budget allows. It must not then be missing for the next
    // component. The first limit of each file is the least it needs without such buffers.
    [Theory]
    [InlineData("five_components.j2k", 157180)]
    [InlineData("rgb_no_mct.j2k", 94308)]
    [InlineData("rgb_n1.j2k", 74088)]
    [InlineData("rgb_97_mode_all.j2k", 110628)]
    [InlineData("rgb_tiles.j2k", 185784)]
    public void Decode_LimitNearTheLeastThatSuffices_Decodes(string file, int least)
    {
        byte[] codestream = Jpeg2000Fixtures.ReadBytes(file);
        for (int limit = least; limit < least + 20_000; limit += 200)
        {
            Jpeg2000RawImage image = Jpeg2000RawDecoder.DecodeCodestream(codestream, new Jpeg2000RawDecoderOptions { MaxMemoryBytes = limit }, TestContext.Current.CancellationToken);

            Assert.NotEmpty(image.Components);
        }
    }

    /// <summary>Builds a codestream of one tile with five decomposition levels, whose only data is one empty packet.</summary>
    private static byte[] EmptyPackets(int side, int components, bool irreversible)
    {
        const int Levels = 5;
        const int Bands = (3 * Levels) + 1;
        byte[] quantization = irreversible
            ? [0x42, .. Enumerable.Repeat(new byte[] { 0x40, 0x00 }, Bands).SelectMany(step => step)]
            : [0x40, .. Enumerable.Repeat((byte)0x40, Bands)];
        byte transform = components >= 3 ? (byte)1 : (byte)0;
        return
        [
            .. Jpeg2000CodestreamBuilder.StartAndSize((uint)side, (uint)side, components, (uint)side, (uint)side),
            .. Jpeg2000CodestreamBuilder.Segment(Jpeg2000CodestreamBuilder.Cod, [0, 0, 0, 1, transform, Levels, 4, 4, 0, irreversible ? (byte)0 : (byte)1]),
            .. Jpeg2000CodestreamBuilder.Segment(0xFF5C, quantization),
            0xFF, 0x90, 0, 10, 0, 0, 0, 0, 0, 0, 0, 1, 0xFF, 0x93, 0x00, 0xFF, 0xD9,
        ];
    }
}
