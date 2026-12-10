// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>The limits, the unsupported features and the cancellation of the codestream decoder.</summary>
[Trait("Format", "Jpeg2000")]
public class Jpeg2000CodestreamDecoderTests
{
    [Theory]
    [InlineData("rgb_default.j2k", 61, 47, 3, 8)]
    [InlineData("rgb_image_offset.j2k", 61, 47, 3, 8)]
    [InlineData("gray16.j2k", 61, 47, 1, 16)]
    [InlineData("gray4.j2k", 61, 47, 1, 4)]
    [InlineData("five_components.j2k", 61, 47, 5, 8)]
    public void Identify_ReturnsTheSizeMarkerSegment(string name, int width, int height, int components, int maxBitDepth)
    {
        Jpeg2000CodestreamInfo info = Jpeg2000CodestreamDecoder.Identify(Jpeg2000Fixtures.ReadBytes(name));

        Assert.Equal((width, height, components, maxBitDepth), (info.Width, info.Height, info.ComponentCount, info.MaxBitDepth));
    }

    [Fact]
    public void Identify_ReportsTheDeepestComponent()
    {
        byte[] codestream = Jpeg2000CodestreamBuilder.StartAndSize(10, 20, 3, 10, 20);
        codestream[42 + 3] = 11;

        Jpeg2000CodestreamInfo info = Jpeg2000CodestreamDecoder.Identify(codestream);

        Assert.Equal((10, 20, 3, 12), (info.Width, info.Height, info.ComponentCount, info.MaxBitDepth));
    }

    [Fact]
    public void Decode_SizeAboveMaxSamples_ThrowsBeforeAllocating()
    {
        byte[] codestream = Jpeg2000CodestreamBuilder.StartAndSize(60000, 60000, 3, 60000, 60000);

        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidMemoryOperationException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: TestContext.Current.CancellationToken));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 64 * 1024, $"The decoder allocated {allocated} bytes before it rejected the size.");
    }

    [Fact]
    public void Decode_SizeWithinARaisedMaxSamples_IsNotRejectedForItsSize()
    {
        byte[] codestream = Jpeg2000CodestreamBuilder.StartAndSize(60000, 60000, 3, 60000, 60000);
        Jpeg2000RawDecoderOptions options = new() { MaxSamples = 60000L * 60000 * 3, MaxMemoryBytes = 1024 };

        // The header ends after SIZ, so the decoder gets past the sample limit and fails on the missing COD.
        Assert.Throws<InvalidImageContentException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, options, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(20_000)]
    [InlineData(40_000)]
    public void Decode_MemoryBudgetTooSmall_Throws(long maxMemoryBytes)
    {
        byte[] codestream = Jpeg2000Fixtures.ReadBytes("rgb_default.j2k");
        Jpeg2000RawDecoderOptions options = new() { MaxMemoryBytes = maxMemoryBytes };

        Assert.Throws<InvalidMemoryOperationException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, options, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Decode_TinyPrecinctsOnALargeTile_ThrowsBeforeBuildingThem()
    {
        byte[] codestream = TinyPrecinctCodestream(2000, 2000);
        Jpeg2000RawDecoderOptions options = new() { MaxMemoryBytes = 256L * 1024 * 1024 };

        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidMemoryOperationException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, options, TestContext.Current.CancellationToken));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // The sample array takes 16 MB of the budget. The four million precincts would take over a gigabyte.
        Assert.True(allocated < 64L * 1024 * 1024, $"The decoder allocated {allocated} bytes before it rejected the precincts.");
    }

    [Fact]
    public void Decode_ManyTilesOfManyComponents_ThrowsQuickly()
    {
        // 65535 tiles of 16384 components fit in a megabyte of codestream and hold 32768 samples. Building every
        // tile's structure would take hours, so the budget must stop the decode after the first few tiles.
        const int Components = 16384;
        byte[] size = Jpeg2000CodestreamBuilder.StartAndSize(255, 257, Components, 1, 1);
        for (int c = 0; c < Components; c++)
        {
            size[43 + (3 * c)] = 255;
            size[44 + (3 * c)] = 255;
        }

        List<byte> codestream = [.. size, .. SingleResolutionCodingStyle(precinctSize: 0xFF), .. Quantization()];
        for (int tile = 0; tile < 65535; tile++)
        {
            codestream.AddRange([0xFF, 0x90, 0, 10, (byte)(tile >> 8), (byte)tile, 0, 0, 0, 15, 0, 1, 0xFF, 0x93, 0x00]);
        }

        Jpeg2000RawDecoderOptions options = new() { MaxMemoryBytes = 256L * 1024 * 1024 };
        Stopwatch stopwatch = Stopwatch.StartNew();
        Assert.Throws<InvalidMemoryOperationException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream.ToArray(), options, TestContext.Current.CancellationToken));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"The decode took {stopwatch.Elapsed}.");
    }

    [Fact]
    public void Decode_MoreThan32ProgressionOrderChanges_Throws()
    {
        byte[] original = Jpeg2000Fixtures.ReadBytes("rgb_default.j2k");
        int startOfTile = Jpeg2000CodestreamBuilder.OffsetOf(original, Jpeg2000CodestreamBuilder.Sot);

        // Each entry is RSpoc, CSpoc, LYEpoc, REpoc, CEpoc and Ppoc: every layer, resolution and component, in L-R-C-P order.
        byte[] entries = new byte[33 * 7];
        for (int i = 0; i < entries.Length; i += 7)
        {
            new byte[] { 0, 0, 0, 1, 6, 3, 0 }.CopyTo(entries, i);
        }

        byte[] codestream = [.. original.AsSpan(0, startOfTile), .. Jpeg2000CodestreamBuilder.Segment(0xFF5F, entries), .. original.AsSpan(startOfTile)];

        Assert.Throws<InvalidImageContentException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Decode_RepeatedProgressionOrderChanges_SendEachPacketOnce()
    {
        byte[] original = Jpeg2000Fixtures.ReadBytes("rgb_default.j2k");
        int startOfTile = Jpeg2000CodestreamBuilder.OffsetOf(original, Jpeg2000CodestreamBuilder.Sot);

        // The second and third volumes name packets that the first one already sent, so they add none.
        byte[] entries = [0, 0, 0, 1, 6, 3, 0, 0, 0, 0, 1, 6, 3, 2, 0, 0, 0, 1, 3, 2, 4];
        byte[] codestream = [.. original.AsSpan(0, startOfTile), .. Jpeg2000CodestreamBuilder.Segment(0xFF5F, entries), .. original.AsSpan(startOfTile)];

        Jpeg2000RawImage expected = Jpeg2000RawDecoder.DecodeCodestream(original, cancellationToken: TestContext.Current.CancellationToken);
        Jpeg2000RawImage actual = Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: TestContext.Current.CancellationToken);

        for (int c = 0; c < expected.Components.Count; c++)
        {
            Assert.True(expected.Components[c].Samples.Span.SequenceEqual(actual.Components[c].Samples.Span), $"component {c} differs");
        }
    }

    [Fact]
    public void Decode_MoreThan65535Tiles_Throws()
    {
        byte[] codestream = Jpeg2000CodestreamBuilder.StartAndSize(60000, 60000, 3, 100, 100);

        Assert.Throws<InvalidImageContentException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("rgb_n1.j2k", 2)]
    [InlineData("rgb_default.j2k", 6)]
    [InlineData("rgb_default.j2k", 33)]
    [InlineData("rgb_default.j2k", int.MaxValue)]
    public void Decode_DiscardLevelsAboveTheDecompositionLevels_Throws(string name, int discardLevels)
    {
        byte[] codestream = Jpeg2000Fixtures.ReadBytes(name);
        Jpeg2000RawDecoderOptions options = new() { DiscardLevels = discardLevels };

        Assert.Throws<InvalidImageContentException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, options, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Decode_DiscardEveryDecompositionLevel_KeepsTheLowestResolution()
    {
        byte[] codestream = Jpeg2000Fixtures.ReadBytes("rgb_default.j2k");
        Jpeg2000RawDecoderOptions options = new() { DiscardLevels = 5 };

        Jpeg2000RawImage image = Jpeg2000RawDecoder.DecodeCodestream(codestream, options, TestContext.Current.CancellationToken);

        Assert.Equal((2, 2), (image.Width, image.Height));
        Assert.All(image.Components, component => Assert.Equal((2, 2, 4), (component.Width, component.Height, component.Samples.Length)));
    }

    [Fact]
    public void Decode_TilePartLengthOfZero_RunsToTheEndOfTheCodestream()
    {
        byte[] original = Jpeg2000Fixtures.ReadBytes("rgb_default.j2k");
        byte[] codestream = (byte[])original.Clone();
        codestream.AsSpan(Jpeg2000CodestreamBuilder.OffsetOf(codestream, Jpeg2000CodestreamBuilder.Sot) + 6, 4).Clear();

        Jpeg2000RawImage expected = Jpeg2000RawDecoder.DecodeCodestream(original, cancellationToken: TestContext.Current.CancellationToken);
        Jpeg2000RawImage actual = Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: TestContext.Current.CancellationToken);

        for (int c = 0; c < expected.Components.Count; c++)
        {
            Assert.True(expected.Components[c].Samples.Span.SequenceEqual(actual.Components[c].Samples.Span), $"component {c} differs");
        }
    }

    [Theory]
    [InlineData(0.75, 8)]
    [InlineData(0.5, 8)]
    [InlineData(0.25, 12)]
    public void Decode_TruncatedPacketData_DecodesWhatIsThere(double fraction, double maxMeanError)
    {
        // The fixture has four quality layers in L-R-C-P order, so every prefix of its data refines the whole image.
        byte[] original = Jpeg2000Fixtures.ReadBytes("rgb_layers.j2k");
        byte[] truncated = original.AsSpan(0, (int)(original.Length * fraction)).ToArray();

        Jpeg2000RawImage expected = Jpeg2000RawDecoder.DecodeCodestream(original, cancellationToken: TestContext.Current.CancellationToken);
        Jpeg2000RawImage actual = Jpeg2000RawDecoder.DecodeCodestream(truncated, cancellationToken: TestContext.Current.CancellationToken);

        for (int c = 0; c < expected.Components.Count; c++)
        {
            ReadOnlySpan<int> full = expected.Components[c].Samples.Span;
            ReadOnlySpan<int> partial = actual.Components[c].Samples.Span;
            long error = 0;
            for (int i = 0; i < full.Length; i++)
            {
                error += Math.Abs(full[i] - partial[i]);
            }

            double meanError = (double)error / full.Length;
            Assert.True(meanError > 0 && meanError < maxMeanError, $"component {c}: the mean error is {meanError}");
        }
    }

    [Fact]
    public void Decode_CancelledToken_Throws()
    {
        byte[] codestream = Jpeg2000Fixtures.ReadBytes("rgb_default.j2k");
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: cancellation.Token));
    }

    [Theory]
    [InlineData(0x40)]
    [InlineData(0x80)]
    public void Decode_HighThroughputCodeBlockStyle_ThrowsNotSupported(byte styleBit)
    {
        byte[] codestream = Jpeg2000Fixtures.ReadBytes("rgb_default.j2k");

        // The code-block style is the fourth byte of SPcod, after Lcod, Scod and the four bytes of SGcod.
        codestream[Jpeg2000CodestreamBuilder.OffsetOf(codestream, Jpeg2000CodestreamBuilder.Cod) + 12] |= styleBit;

        Assert.Throws<NotSupportedException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(0x8000)]
    [InlineData(0x4000)]
    public void Decode_Part2OrHighThroughputCapabilities_ThrowsNotSupported(int capabilities)
    {
        byte[] codestream = Jpeg2000Fixtures.ReadBytes("rgb_default.j2k");
        codestream[6] = (byte)(capabilities >> 8);
        codestream[7] = (byte)capabilities;

        Assert.Throws<NotSupportedException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Throws<NotSupportedException>(() => Jpeg2000CodestreamDecoder.Identify(codestream));
    }

    [Fact]
    public void Decode_ComponentDeeperThan16Bits_ThrowsNotSupported()
    {
        byte[] codestream = Jpeg2000CodestreamBuilder.StartAndSize(10, 10, 1, 10, 10);
        codestream[42] = 23;

        Assert.Throws<NotSupportedException>(() => Jpeg2000RawDecoder.DecodeCodestream(codestream, cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Builds a one-tile grey codestream in which every sample is a precinct of its own: no decomposition, and
    /// precincts of 1 x 1 at resolution 0. It holds one empty tile-part.
    /// </summary>
    private static byte[] TinyPrecinctCodestream(uint width, uint height)
    {
        byte[] size = Jpeg2000CodestreamBuilder.StartAndSize(width, height, 1, width, height);
        byte[] tilePart = [0xFF, 0x90, 0, 10, 0, 0, 0, 0, 0, 14, 0, 1, 0xFF, 0x93, 0xFF, 0xD9];
        return [.. size, .. SingleResolutionCodingStyle(precinctSize: 0x00), .. Quantization(), .. tilePart];
    }

    /// <summary>Builds a COD segment: L-R-C-P, one layer, no decomposition, 64 x 64 code-blocks, the 5-3 filter and the given precinct size.</summary>
    private static byte[] SingleResolutionCodingStyle(byte precinctSize)
        => Jpeg2000CodestreamBuilder.Segment(Jpeg2000CodestreamBuilder.Cod, [0x01, 0, 0, 1, 0, 0, 4, 4, 0, 1, precinctSize]);

    /// <summary>Builds a QCD segment: no quantization, two guard bits and an exponent of 8.</summary>
    private static byte[] Quantization() => Jpeg2000CodestreamBuilder.Segment(0xFF5C, [0x40, 0x40]);
}
