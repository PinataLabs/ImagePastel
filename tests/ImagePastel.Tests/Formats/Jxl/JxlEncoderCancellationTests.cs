// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Formats.Jxl.Base;
using PinataLabs.ImagePastel.Formats.Jxl.Entropy;
using PinataLabs.ImagePastel.Formats.Jxl.Frame;
using PinataLabs.ImagePastel.Formats.Jxl.Headers;
using PinataLabs.ImagePastel.Formats.Jxl.Modular;
using PinataLabs.ImagePastel.Formats.Jxl.Modular.Transforms;
using PinataLabs.ImagePastel.Formats.Jxl.RenderPipeline;
using PinataLabs.ImagePastel.Formats.Jxl.VarDct;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>
/// A cancelled token stops an encode with <see cref="OperationCanceledException"/> at each long-running
/// site (issue #337), as <see cref="JxlCancellationTests"/> does for the decoder. The sites past the
/// encode's first check are driven directly, with a token cancelled once the work before them is done.
/// </summary>
[Trait("Format", "Jxl")]
public class JxlEncoderCancellationTests
{
    // 512x512: four groups of 256 pixels, lossy or lossless.
    private const int Size = 512;

    private static MemoryAllocator Allocator => Configuration.Default.MemoryAllocator;

    // The token is cancelled from the lossy frame's probe, after the EPF search, so the encode is past its
    // start when it is cancelled: the AC groups' tokenization is the next site to check it.
    [Fact]
    public async Task SaveAsJxlAsync_CancelledDuringTheEncode_ThrowsAndWritesNothing()
    {
        using Image<Rgb24> image = JxlEncoderRoundTrip.CreateImage<Rgb24>("noise", Size, Size);
        using CancellationTokenSource source = new();
        bool probed = false;
        JxlEncoder encoder = new()
        {
            Distance = 1,
            Effort = JxlEffort.Thorough,
            TestHooks = new()
            {
                ArHeuristicsProbe = (_, _) =>
                {
                    probed = true;
                    source.Cancel();
                },
            },
        };
        using MemoryStream stream = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => image.SaveAsJxlAsync(stream, encoder, source.Token));
        Assert.True(probed);
        Assert.Equal(0, stream.Length);
    }

    // The token is cancelled after the last token pass, so the encode is in its last stage when it is
    // cancelled: the histograms of every stream, then the sections. Fastest and Default build the histograms
    // differently (Fastest lossy has no LZ77 and fewer clusters), so both are covered.
    [Theory]
    [InlineData(0f, JxlEffort.Fastest)]
    [InlineData(0f, JxlEffort.Default)]
    [InlineData(1f, JxlEffort.Fastest)]
    [InlineData(1f, JxlEffort.Default)]
    public async Task SaveAsJxlAsync_CancelledBeforeTheSections_ThrowsAndWritesNothing(float distance, JxlEffort effort)
    {
        using Image<Rgb24> image = JxlEncoderRoundTrip.CreateImage<Rgb24>("noise", Size, Size);
        using CancellationTokenSource source = new();
        bool probed = false;
        JxlEncoder encoder = new()
        {
            Distance = distance,
            Effort = effort,
            TestHooks = new()
            {
                EncodeGroupsProbe = () =>
                {
                    probed = true;
                    source.Cancel();
                },
            },
        };
        using MemoryStream stream = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => image.SaveAsJxlAsync(stream, encoder, source.Token));
        Assert.True(probed);
        Assert.Equal(0, stream.Length);
    }

    // The histograms of the tree and of every stream: LZ77, the counts and the hybrid uint search.
    [Fact]
    public void ModularHistograms_CancelledToken_Throws()
    {
        using Image<Rgb24> image = JxlEncoderRoundTrip.CreateImage<Rgb24>("noise", Size, Size);
        JxlFrameHeader frameHeader = ReadLosslessFrameHeader(image);
        using CancellationTokenSource source = new();
        using JxlModularFrameEncoder encoder = new(frameHeader, JxlSpeedTier.Squirrel, Allocator, source.Token);
        encoder.ComputeEncodingData(frameHeader, frameHeader.NonserializedMetadata.M, image, doColor: true);
        encoder.ComputeTree();
        encoder.ComputeTokens();

        source.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => encoder.EncodeGlobalInfo(new JxlBitWriter()));
    }

    // The clustering of the contexts' histograms runs between the counts and the hybrid uint search, which
    // check the token themselves. These two are far enough apart to become a cluster each, so no context is
    // left for the assignment, which checks too: only the check per new cluster can throw.
    [Fact]
    public void HistogramClustering_CancelledToken_Throws()
    {
        JxlHistogram[] input = { new(), new() };
        for (int i = 0; i < 100; i++)
        {
            input[0].Add(1);
            input[1].Add(2);
        }

        Assert.ThrowsAny<OperationCanceledException>(() => JxlHistogramClustering.ClusterHistograms(new JxlHistogramParams(), input, JxlHistogramClustering.ClustersLimit, new List<JxlHistogram>(), out _, Cancelled()));
    }

    // The hybrid uint search checks once per histogram, but one histogram can hold most of the frame's tokens,
    // and the search reads them once per configuration it tries.
    [Fact]
    public void HybridUintCost_CancelledToken_Throws()
        => Assert.ThrowsAny<OperationCanceledException>(() => JxlEntropyEncodingData.EstimateTokenCost(new List<uint> { 1 }, new JxlHybridUintConfig(4, 2, 0), new JxlHistogram(), Cancelled()));

    // Each section writes its streams one at a time, after the histograms of all of them.
    [Fact]
    public void ModularSections_CancelledToken_Throws()
    {
        using Image<Rgb24> image = JxlEncoderRoundTrip.CreateImage<Rgb24>("noise", Size, Size);
        JxlFrameHeader frameHeader = ReadLosslessFrameHeader(image);
        using CancellationTokenSource source = new();
        using JxlModularFrameEncoder encoder = new(frameHeader, JxlSpeedTier.Squirrel, Allocator, source.Token);
        encoder.ComputeEncodingData(frameHeader, frameHeader.NonserializedMetadata.M, image, doColor: true);
        encoder.ComputeTree();
        encoder.ComputeTokens();
        JxlBitWriter writer = new();
        encoder.EncodeGlobalInfo(writer);

        source.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => encoder.EncodeStream(writer, 0));
    }

    // The colour copy of a lossless frame, before its transforms.
    [Fact]
    public void LosslessColorCopy_CancelledToken_Throws()
    {
        using Image<Rgb24> image = JxlEncoderRoundTrip.CreateImage<Rgb24>("noise", Size, Size);
        using JxlModularImage gi = JxlModularImage.Create(Allocator, Size, Size, 8, 3);

        Assert.ThrowsAny<OperationCanceledException>(() => JxlEncoderInput<Rgb24>.CopyColorChannels(image, new JxlBitDepth(), gi, Cancelled()));
    }

    // The planes of a 4096x4096 frame take most of the time before the first row is copied, so the token is
    // checked before each one. It is cancelled as the first plane is allocated, and no other plane follows.
    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void ColorPlanes_CancelledAtTheFirst_ThrowsBeforeTheNext(float distance)
    {
        using Image<Rgb24> image = JxlEncoderRoundTrip.CreateImage<Rgb24>("noise", Size, Size);
        using CancellationTokenSource source = new();
        int planes = 0;
        HookedAllocator allocator = new()
        {
            Allocating = length =>
            {
                if (length >= Size * Size)
                {
                    planes++;
                    source.Cancel();
                }
            },
        };
        JxlEncoder encoder = new() { Distance = distance, Effort = JxlEffort.Fastest };
        using MemoryStream stream = new();

        Assert.ThrowsAny<OperationCanceledException>(() => new JxlEncoderCore(encoder, allocator).Encode(image, stream, source.Token));
        Assert.Equal(1, planes);
        Assert.Equal(0, allocator.Outstanding);
    }

    // The global transforms of a lossless frame, after its colour copy: the range of each channel for the
    // channel palettes, the palettes, then the forward RCT.
    [Fact]
    public void ForwardRct_CancelledToken_Throws()
    {
        using JxlModularImage image = JxlModularImage.Create(Allocator, 64, 64, 8, 3);

        Assert.ThrowsAny<OperationCanceledException>(() => JxlRctEncoder.FwdRct(image, 0, 6, Cancelled()));
    }

    [Fact]
    public void ChannelRange_CancelledToken_Throws()
    {
        using JxlModularImage image = JxlModularImage.Create(Allocator, 64, 64, 8, 3);

        Assert.ThrowsAny<OperationCanceledException>(() => JxlTransformEncoder.ComputeMinMax(image.Channel[0], out _, out _, Cancelled()));
    }

    [Fact]
    public void ForwardPalette_CancelledToken_Throws()
    {
        using JxlModularImage image = JxlModularImage.Create(Allocator, 64, 64, 8, 3);

        Assert.ThrowsAny<OperationCanceledException>(() => ForwardPalette(image, Cancelled()));
    }

    // The palette channel is allocated once the colours are counted, so the token is cancelled there and the
    // pass that writes the indices is the next to check it. The palette is not in the image yet.
    [Fact]
    public void ForwardPalette_CancelledBeforeTheIndices_ThrowsAndFreesThePalette()
    {
        using CancellationTokenSource source = new();
        HookedAllocator allocator = new();
        using (JxlModularImage image = JxlModularImage.Create(allocator, 64, 64, 8, 3))
        {
            image.Channel[0].Row(0)[0] = 100;
            image.Channel[0].Row(0)[1] = 200;
            int imageBuffers = allocator.Outstanding;
            bool cancelled = false;
            allocator.Allocating = _ =>
            {
                cancelled = true;
                source.Cancel();
            };

            Assert.ThrowsAny<OperationCanceledException>(() => ForwardPalette(image, source.Token));
            Assert.True(cancelled);
            Assert.Equal(imageBuffers, allocator.Outstanding);
        }

        Assert.Equal(0, allocator.Outstanding);
    }

    // The colour copy and the XYB conversion of a lossy frame, before its first tile.
    [Fact]
    public void LossyColorCopy_CancelledToken_Throws()
    {
        using Image<Rgb24> image = JxlEncoderRoundTrip.CreateImage<Rgb24>("noise", Size, Size);
        Buffer2D<float>[] color = AllocatePlanes(Size, Size);
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => JxlEncoderInput<Rgb24>.CopyColorPlanes(image, color, Cancelled()));
            Assert.ThrowsAny<OperationCanceledException>(() => JxlFrameEncoder.ToXyb(new JxlColorEncodingHeader(), 255f, color, Size, Size, Cancelled()));
        }
        finally
        {
            JxlPlanes.DisposeAll(color);
        }
    }

    // The alpha copy of a lossy frame of straight alpha, between the XYB conversion and the invisible pixels.
    [Fact]
    public void LossyAlphaCopy_CancelledToken_Throws()
    {
        using Image<Rgba32> image = new(Size, Size);
        using Buffer2D<float> alpha = Allocator.Allocate2D<float>(Size, Size);

        Assert.ThrowsAny<OperationCanceledException>(() => JxlEncoderInput<Rgba32>.CopyAlphaPlane(image, alpha, Cancelled()));
    }

    // The cost estimate of the whole image, which the palette search at Thorough runs before the groups.
    [Fact]
    public void ModularCostEstimate_CancelledToken_Throws()
    {
        using JxlModularImage image = JxlModularImage.Create(Allocator, 64, 64, 8, 3);

        Assert.ThrowsAny<OperationCanceledException>(() => JxlModularCostEstimate.EstimateCost(image, Cancelled()));
    }

    // The per-group transforms of a lossless frame: Default tries the palettes and RCTs of each group.
    [Fact]
    public void ModularGroupTransforms_CancelledToken_Throws()
    {
        using Image<Rgb24> image = JxlEncoderRoundTrip.CreateImage<Rgb24>("noise", Size, Size);
        JxlFrameHeader frameHeader = ReadLosslessFrameHeader(image);
        using JxlModularFrameEncoder encoder = new(frameHeader, JxlSpeedTier.Hare, Allocator, Cancelled());

        Assert.ThrowsAny<OperationCanceledException>(() => encoder.ComputeEncodingData(frameHeader, frameHeader.NonserializedMetadata.M, image, doColor: true));
    }

    [Fact]
    public void TreeLearning_CancelledToken_Throws()
    {
        using Image<Rgb24> image = JxlEncoderRoundTrip.CreateImage<Rgb24>("noise", Size, Size);
        JxlFrameHeader frameHeader = ReadLosslessFrameHeader(image);
        using CancellationTokenSource source = new();
        using JxlModularFrameEncoder encoder = new(frameHeader, JxlSpeedTier.Squirrel, Allocator, source.Token);
        encoder.ComputeEncodingData(frameHeader, frameHeader.NonserializedMetadata.M, image, doColor: true);

        source.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(encoder.ComputeTree);
    }

    // The sample gathering of one channel checks per row, which the per-stream check of LearnTree does not
    // reach: the stream's check is one before the first row.
    [Fact]
    public void TreeSampleGathering_CancelledToken_Throws()
    {
        using JxlModularImage image = JxlModularImage.Create(Allocator, 64, 64, 8, 3);
        JxlModularOptions options = new() { NbRepeats = 1f, Predictor = JxlPredictor.Gradient };
        JxlTreeSamples samples = new();
        samples.SetPredictor(options.Predictor, options.WpTreeMode);
        samples.SetProperties(options.SplittingHeuristicsProperties, options.WpTreeMode);
        long totalPixels = 0;

        Assert.ThrowsAny<OperationCanceledException>(() => JxlModularEncoder.GatherTreeData(image, 0, 0, new JxlWeightedHeader(), options, samples, ref totalPixels, Cancelled()));
    }

    // The pixel samples of every stream are collected before the first stream's samples are gathered.
    [Fact]
    public void TreePixelSamples_CancelledToken_Throws()
    {
        using JxlModularImage image = JxlModularImage.Create(Allocator, 64, 64, 8, 3);

        Assert.ThrowsAny<OperationCanceledException>(() => JxlTreeLearner.CollectPixelSamples(image, new JxlModularOptions(), 0, new List<uint>(), new List<uint>(), new List<int>(), new List<int>(), Cancelled()));
    }

    // Each channel's gathering first grows a list per predictor and property, which copies every sample so
    // far. These samples are the first, so the table has none to rebuild and only the lists can throw.
    [Fact]
    public void TreeSampleLists_CancelledToken_ThrowsBeforeTheyGrow()
    {
        JxlModularOptions options = new();
        JxlTreeSamples samples = new();
        samples.SetPredictor(JxlPredictor.Best, options.WpTreeMode);
        samples.SetProperties(options.SplittingHeuristicsProperties, options.WpTreeMode);

        Assert.ThrowsAny<OperationCanceledException>(() => samples.PrepareForSamples(1000, Cancelled()));
        Assert.Equal(0, samples.RTokens(0).Capacity);
    }

    // The table then grows to a power of two over the sample count. With no predictor and no property there are
    // no lists to grow, and with no sample there is nothing to rebuild, so only the growth can throw.
    [Fact]
    public void TreeSampleTableGrowth_CancelledToken_Throws()
        => Assert.ThrowsAny<OperationCanceledException>(() => new JxlTreeSamples().PrepareForSamples(1000, Cancelled()));

    // Each channel's gathering rebuilds the table that merges equal samples, which holds every sample so far.
    [Fact]
    public void TreeSampleTable_CancelledToken_Throws()
    {
        JxlTreeSamples samples = CreateSplittableSamples(1000, propertyCount: 7);

        Assert.ThrowsAny<OperationCanceledException>(() => samples.PrepareForSamples(1_000_000, Cancelled()));
    }

    // The pass that counts the tokens and extra bits of each property value for one predictor checks the token
    // every 262,144 samples, from the first.
    [Fact]
    public void TreeSplitCounts_CancelledToken_Throws()
    {
        JxlTreeSamples samples = CreateSplittableSamples(1000, propertyCount: 7);
        int maxSymbols = 32;
        int[] countIncrease = new int[samples.NumPropertyValues(0) * maxSymbols];
        ulong[] extraBitsIncrease = new ulong[samples.NumPropertyValues(0)];

        Assert.ThrowsAny<OperationCanceledException>(() => JxlTreeLearner.CollectExtraBitsIncrease(samples, false, samples.RTokens(0), countIncrease, extraBitsIncrease, 0, 1000, 0, maxSymbols, Cancelled()));
    }

    // The partition of a node's samples checks the token every 262,144 samples of progress. This one starts
    // one sample before the first check, and moves every sample before the position, as the property value of
    // each is at most the split value.
    [Fact]
    public void TreeSplitPartition_CancelledToken_Throws()
    {
        const int Check = 1 << 18;
        JxlTreeSamples samples = CreateSplittableSamples(Check + 10_000, propertyCount: 7);
        Assert.True(samples.NumDistinctSamples > Check + 100);

        Assert.ThrowsAny<OperationCanceledException>(() => JxlTreeLearner.SplitTreeSamples(samples, false, Check - 1, Check + 5, Check + 100, 0, uint.MaxValue, Cancelled()));
    }

    [Fact]
    public void ModularTokens_CancelledToken_Throws()
    {
        using Image<Rgb24> image = JxlEncoderRoundTrip.CreateImage<Rgb24>("noise", Size, Size);
        JxlFrameHeader frameHeader = ReadLosslessFrameHeader(image);
        using CancellationTokenSource source = new();
        using JxlModularFrameEncoder encoder = new(frameHeader, JxlSpeedTier.Squirrel, Allocator, source.Token);
        encoder.ComputeEncodingData(frameHeader, frameHeader.NonserializedMetadata.M, image, doColor: true);
        encoder.ComputeTree();

        source.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(encoder.ComputeTokens);
    }

    // One stream of the token pass checks per row, past the check of the stream loop.
    [Fact]
    public void ModularStreamTokens_CancelledToken_Throws()
    {
        using JxlModularImage image = JxlModularImage.Create(Allocator, 64, 64, 8, 3);
        List<JxlPropertyDecisionNode> tree = JxlModularEncoder.TokenizeTree(JxlModularEncoder.PredefinedTreeWpFixedDc(64 * 64 * 3, 8), new List<JxlToken>());

        Assert.ThrowsAny<OperationCanceledException>(() => JxlModularEncoder.ModularCompress(image, new JxlModularOptions(), 0, tree, new JxlClampedGradient(tree), new JxlGroupHeader(), new List<JxlToken>(), Cancelled()));
    }

    [Fact]
    public void AdaptiveQuantizationField_CancelledToken_Throws()
    {
        Buffer2D<float>[] opsin = AllocatePlanes(Size, Size);
        try
        {
            using (Buffer2D<float> field = JxlEncAdaptiveQuantization.InitialQuantField(1f, opsin, 1f, Allocator, CancellationToken.None, out Buffer2D<float> mask1x1))
            {
                mask1x1.Dispose();
            }

            Assert.ThrowsAny<OperationCanceledException>(() => JxlEncAdaptiveQuantization.InitialQuantField(1f, opsin, 1f, Allocator, Cancelled(), out _));
        }
        finally
        {
            JxlPlanes.DisposeAll(opsin);
        }
    }

    // The convolution of the masking blur and of the inverse Gaborish filter checks per row, after the
    // tiles of the adaptive quantization map and before the first tile of the AC strategy search.
    [Fact]
    public void Symmetric5_CancelledToken_Throws()
    {
        using Buffer2D<float> input = Allocator.Allocate2D<float>(Size, Size, AllocationOptions.Clean);
        using Buffer2D<float> output = Allocator.Allocate2D<float>(Size, Size, AllocationOptions.Clean);
        JxlRect rect = new(0, 0, Size, Size);

        Assert.ThrowsAny<OperationCanceledException>(() => JxlConvolve.Symmetric5(input, rect, new JxlWeightsSymmetric5(1f, 0f, 0f, 0f, 0f, 0f), output, rect, Cancelled()));
    }

    [Fact]
    public void MaskingBlur_CancelledToken_Throws()
    {
        using Buffer2D<float> mask = Allocator.Allocate2D<float>(Size, Size, AllocationOptions.Clean);

        Assert.ThrowsAny<OperationCanceledException>(() => JxlEncAdaptiveQuantization.Blur1x1Masking(mask, Allocator, Cancelled()));
    }

    [Fact]
    public void GaborishInverse_CancelledToken_Throws()
    {
        Buffer2D<float>[] opsin = AllocatePlanes(Size, Size);
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => JxlEncGaborish.GaborishInverse(opsin, new[] { 1f, 1f, 1f }, Allocator, Cancelled()));
        }
        finally
        {
            JxlPlanes.DisposeAll(opsin);
        }
    }

    // The tile search: the strategy of each block, the quant field and the chroma-from-luma map. Default
    // and Thorough first compute the adaptive quantization field, which checks the token too.
    [Theory]
    [InlineData(JxlEffort.Fastest)]
    [InlineData(JxlEffort.Default)]
    [InlineData(JxlEffort.Thorough)]
    public void LossyFrameHeuristics_CancelledToken_Throws(JxlEffort effort)
    {
        JxlFrameDimensions frameDim = new(Size, Size, 1, 0, 0, false, 1);
        using JxlPassesEncoderState encState = new(frameDim, JxlEncoderCore.ToSpeedTier(effort), 1f, Allocator, Cancelled());
        Buffer2D<float>[] opsin = AllocatePlanes(Size, Size);
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => JxlEncHeuristics.LossyFrameHeuristics(encState, gaborish: false, opsin, Allocator));
        }
        finally
        {
            JxlPlanes.DisposeAll(opsin);
        }
    }

    // One tile of the search checks per row of blocks in each step, past the check of the tile loop.
    [Fact]
    public void AcStrategySearch_CancelledToken_Throws()
    {
        const int TileSize = 64;
        Buffer2D<float>[] opsin = AllocatePlanes(TileSize, TileSize);
        using Buffer2D<float> quantField = Allocator.Allocate2D<float>(TileSize / 8, TileSize / 8, AllocationOptions.Clean);
        using Buffer2D<float> mask1x1 = Allocator.Allocate2D<float>(TileSize, TileSize, AllocationOptions.Clean);
        try
        {
            JxlAcsConfig config = JxlEncAcStrategy.Init(JxlSpeedTier.Squirrel, 1f, opsin, quantField, mask1x1, new JxlDequantMatrices());
            JxlAcStrategyImage acStrategy = new(TileSize / 8, TileSize / 8);

            Assert.ThrowsAny<OperationCanceledException>(() => JxlEncAcStrategy.ProcessRect(config, JxlSpeedTier.Squirrel, 1f, new JxlRect(0, 0, TileSize / 8, TileSize / 8), new JxlColorCorrelation(TileSize, TileSize), acStrategy, new JxlAcsScratch(), Cancelled()));
        }
        finally
        {
            JxlPlanes.DisposeAll(opsin);
        }
    }

    // The coefficients of each group and the DC of each LF group.
    [Fact]
    public void VarDctGroups_CancelledToken_Throws()
        => AssertProbeSiteThrows((frameHeader, encState) =>
        {
            using JxlModularFrameEncoder encModular = new(frameHeader, encState.SpeedTier, Allocator, encState.CancellationToken);
            Buffer2D<float>[] opsin = AllocatePlanes(Size, Size);
            try
            {
                JxlFrameEncoder.InitializePassesEncoder(frameHeader, opsin, encState, encModular, Allocator);
            }
            finally
            {
                JxlPlanes.DisposeAll(opsin);
            }
        });

    // The DC of one LF group checks per row, past the check of the group loop.
    [Fact]
    public void VarDctDc_CancelledToken_Throws()
        => AssertProbeSiteThrows((frameHeader, encState) =>
        {
            using JxlModularFrameEncoder encModular = new(frameHeader, encState.SpeedTier, Allocator, encState.CancellationToken);
            float[][] dc = new float[3][];
            Array.Fill(dc, new float[encState.XSizeBlocks * encState.YSizeBlocks]);
            encModular.AddVarDctDc(frameHeader, dc, encState.FrameDim.DcGroupRect(0), 0, encState);
        });

    [Fact]
    public void EpfSharpnessSearch_CancelledToken_Throws()
        => AssertProbeSiteThrows((frameHeader, encState) =>
        {
            Buffer2D<float>[] origOpsin = AllocatePlanes(Size, Size);
            try
            {
                JxlEncHeuristics.ComputeArHeuristics(frameHeader, encState, origOpsin, Allocator);
            }
            finally
            {
                JxlPlanes.DisposeAll(origOpsin);
            }
        });

    [Fact]
    public void Reconstruction_CancelledToken_Throws()
        => AssertProbeSiteThrows((frameHeader, encState) => JxlPlanes.DisposeAll(JxlEncReconstruct.ReconstructImage(frameHeader, encState, Allocator)));

    // The first loop filter of a reconstruction allocates a full-size plane per channel before its first row.
    // The three planes of the reconstruction come first, so the token is cancelled at the fourth, and no
    // other plane follows.
    [Fact]
    public void ReconstructionFilterPlanes_CancelledAtTheFirst_ThrowsBeforeTheNext()
    {
        using Image<Rgb24> image = JxlEncoderRoundTrip.CreateImage<Rgb24>("noise", Size, Size);
        using CancellationTokenSource source = new();
        int planes = 0;
        HookedAllocator allocator = new()
        {
            Allocating = length =>
            {
                if (length >= Size * Size && ++planes == 4)
                {
                    source.Cancel();
                }
            },
        };
        Exception siteException = null;
        JxlEncoder encoder = new()
        {
            Distance = 1,
            Effort = JxlEffort.Thorough,
            TestHooks = new()
            {
                ArHeuristicsProbe = (frameHeader, encState) => siteException = Record.Exception(() => JxlPlanes.DisposeAll(JxlEncReconstruct.ReconstructImage(frameHeader, encState, allocator))),
            },
        };
        using MemoryStream stream = new();

        Assert.ThrowsAny<OperationCanceledException>(() => new JxlEncoderCore(encoder, Allocator).Encode(image, stream, source.Token));
        Assert.IsAssignableFrom<OperationCanceledException>(siteException);
        Assert.Equal(4, planes);
        Assert.Equal(0, allocator.Outstanding);
    }

    // The error of each block of a reconstruction, after the reconstruction's own checks.
    [Fact]
    public void EpfErrorImage_CancelledToken_Throws()
    {
        Buffer2D<float>[] opsin = AllocatePlanes(Size, Size);
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => JxlEncHeuristics.ComputeErrorImage(opsin, opsin, opsin[0], Size / 8, Size / 8, Cancelled()));
        }
        finally
        {
            JxlPlanes.DisposeAll(opsin);
        }
    }

    // The count of the zero coefficients that sets the coefficient orders, before the AC tokenization.
    [Fact]
    public void CoefficientOrders_CancelledToken_Throws()
        => AssertProbeSiteThrows((_, encState) => JxlFrameEncoder.ComputeAllCoeffOrders(encState));

    // The colour of the invisible pixels, which a lossy encode of straight alpha replaces after the XYB conversion.
    [Fact]
    public void InvisiblePixels_CancelledToken_Throws()
    {
        Buffer2D<float>[] opsin = AllocatePlanes(Size, Size);
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => JxlFrameEncoder.SimplifyInvisible(opsin, opsin[0], Size, Size, lossless: false, Cancelled()));
        }
        finally
        {
            JxlPlanes.DisposeAll(opsin);
        }
    }

    // The largest steps of the X and B planes, before the adaptive quantization map.
    [Fact]
    public void ChromacityPixelStats_CancelledToken_Throws()
    {
        Buffer2D<float>[] opsin = AllocatePlanes(Size, Size);
        JxlRect rect = new(0, 0, Size, Size);
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => JxlPixelStatsForChromacityAdjustment.CalcPlane(opsin[0], rect, Cancelled()));
            Assert.ThrowsAny<OperationCanceledException>(() => default(JxlPixelStatsForChromacityAdjustment).CalcExposedBlue(opsin[1], opsin[2], rect, Cancelled()));
        }
        finally
        {
            JxlPlanes.DisposeAll(opsin);
        }
    }

    // A Thorough lossy encode whose token is cancelled in the probe, where the site runs on the encoder's
    // own state. The encode then stops at its next check.
    private static void AssertProbeSiteThrows(Action<JxlFrameHeader, JxlPassesEncoderState> site)
    {
        using Image<Rgb24> image = JxlEncoderRoundTrip.CreateImage<Rgb24>("noise", Size, Size);
        using CancellationTokenSource source = new();
        Exception siteException = null;
        JxlEncoder encoder = new()
        {
            Distance = 1,
            Effort = JxlEffort.Thorough,
            TestHooks = new()
            {
                ArHeuristicsProbe = (frameHeader, encState) =>
                {
                    source.Cancel();
                    siteException = Record.Exception(() => site(frameHeader, encState));
                },
            },
        };
        using MemoryStream stream = new();

        Assert.ThrowsAny<OperationCanceledException>(() => new JxlEncoderCore(encoder, Allocator).Encode(image, stream, source.Token));
        Assert.IsAssignableFrom<OperationCanceledException>(siteException);
    }

    // Samples of the first few of seven properties and two predictors, where the first property decides the
    // residual: the samples above zero are predicted exactly and the rest are noise, so the root of the tree
    // splits there.
    private static JxlTreeSamples CreateSplittableSamples(int count, int propertyCount)
    {
        JxlModularOptions options = new()
        {
            MaxPropertyValues = 96,
            SplittingHeuristicsProperties = new List<uint> { 2, 3, 4, 5, 6, 7, 8 }.GetRange(0, propertyCount),
        };
        JxlTreeSamples samples = new();
        samples.SetPredictor(JxlPredictor.Best, options.WpTreeMode);
        samples.SetProperties(options.SplittingHeuristicsProperties, options.WpTreeMode);
        Random random = new(1);
        List<int> pixelSamples = new();
        List<int> diffSamples = new();
        for (int i = 0; i < 1000; i++)
        {
            pixelSamples.Add(random.Next(-255, 256));
            diffSamples.Add(random.Next(-255, 256));
        }

        samples.PreQuantizeProperties(default, new List<JxlModularMultiplierInfo>(), new List<uint> { 1 }, new List<uint> { 1 }, pixelSamples, diffSamples, options.MaxPropertyValues);
        samples.PrepareForSamples((ulong)count, CancellationToken.None);
        int[] properties = new int[JxlModularPredict.NumNonrefProperties];
        long[] predictions = new long[JxlModularPredict.NumModularPredictors];
        for (int i = 0; i < count; i++)
        {
            for (int p = 0; p < properties.Length; p++)
            {
                properties[p] = random.Next(-255, 256);
            }

            long prediction = random.Next(0, 256);
            Array.Fill(predictions, prediction);
            samples.AddSample(properties[2] > 0 ? prediction : prediction + random.Next(0, 256), properties, predictions);
        }

        samples.AllSamplesDone();
        return samples;
    }

    private static JxlFrameHeader ReadLosslessFrameHeader(Image<Rgb24> image)
        => JxlEncodedFrame.ReadFrameHeader(JxlEncoderRoundTrip.Encode(image, JxlEncoderRoundTrip.LosslessFastest)).FrameHeader;

    private static Buffer2D<float>[] AllocatePlanes(int width, int height)
    {
        Buffer2D<float>[] planes = new Buffer2D<float>[3];
        for (int c = 0; c < 3; c++)
        {
            planes[c] = Allocator.Allocate2D<float>(width, height, AllocationOptions.Clean);
        }

        return planes;
    }

    private static bool ForwardPalette(JxlModularImage image, CancellationToken cancellationToken)
    {
        uint nbColors = 16;
        uint nbDeltas = 0;
        JxlPredictor predictor = JxlPredictor.Zero;
        return JxlPaletteEncoder.FwdPalette(image, 0, 2, ref nbColors, ref nbDeltas, ordered: true, ref predictor, cancellationToken);
    }

    private static CancellationToken Cancelled() => new(canceled: true);

    // Counts the buffers in use, and calls a hook with the length of each allocation.
    private sealed class HookedAllocator : MemoryAllocator
    {
        public int Outstanding { get; private set; }

        public Action<int> Allocating { get; set; }

        public override IMemoryOwner<T> Allocate<T>(int length, AllocationOptions options = AllocationOptions.None)
        {
            this.Allocating?.Invoke(length);
            this.Outstanding++;
            return new Owner<T>(this, new T[length]);
        }

        protected internal override int GetBufferCapacityInBytes() => int.MaxValue;

        private sealed class Owner<T> : IMemoryOwner<T>
        {
            private readonly HookedAllocator allocator;
            private bool disposed;

            public Owner(HookedAllocator allocator, T[] array)
            {
                this.allocator = allocator;
                this.Memory = array;
            }

            public Memory<T> Memory { get; }

            public void Dispose()
            {
                if (!this.disposed)
                {
                    this.disposed = true;
                    this.allocator.Outstanding--;
                }
            }
        }
    }
}
