// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

[Trait("Format", "Cr2")]
public class MagickCr2ReferenceTests
{
    private const string BayerSampleId = "eos-40d";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> AllIds => Cr2Corpus.Ids();

    private static Task<string> BayerSampleAsync() => Cr2Corpus.GetFileAsync(Cr2Corpus.Get(BayerSampleId), CancellationToken);

    [Fact]
    public async Task DecodePinned_ComparedWithItselfScoresDeltaEZero()
    {
        string sample = await BayerSampleAsync();
        RgbRaster first = MagickCr2Reference.DecodePinned(sample);
        RgbRaster second = MagickCr2Reference.DecodePinned(sample);

        DeltaEResult result = DeltaEResult.Compare(first, second);
        Assert.Equal(0, result.Mean);
        Assert.Equal(0, result.P95);
        Assert.Equal(0, result.Max);
    }

    [Fact]
    public async Task Decode_AutoBrighteningChangesTheOutput()
    {
        string sample = await BayerSampleAsync();
        RgbRaster pinned = MagickCr2Reference.Decode(sample, Cr2Development.Pinned);
        RgbRaster brightened = MagickCr2Reference.Decode(sample, Cr2Development.Pinned with { AutoBrighten = true });

        Assert.True(MagickCr2Reference.MeanSample(brightened) > MagickCr2Reference.MeanSample(pinned));
        Assert.False(DeltaEResult.Compare(pinned, brightened).IsWithin(maxMean: 0.5, maxP95: 0.5));
    }

    [Fact]
    public async Task Decode_CameraWhiteBalanceAndOutputColorChangeTheOutput()
    {
        string sample = await BayerSampleAsync();
        RgbRaster pinned = MagickCr2Reference.Decode(sample, Cr2Development.Pinned);
        foreach (Cr2Development changed in new[] { Cr2Development.Pinned with { CameraWhiteBalance = false }, Cr2Development.Pinned with { OutputColor = LibRawOutputColor.Raw } })
        {
            Assert.False(DeltaEResult.Compare(pinned, MagickCr2Reference.Decode(sample, changed)).IsWithin(maxMean: 0.5, maxP95: 0.5), changed.ToString());
        }
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public async Task Decode_ReturnsAThreeChannelSixteenBitImage(string id)
    {
        string path = await Cr2Corpus.GetFileAsync(Cr2Corpus.Get(id), CancellationToken);
        RgbRaster raster = MagickCr2Reference.DecodePinned(path);
        Assert.True(raster.Width > 0 && raster.Height > 0);
        Assert.Equal(raster.Width * raster.Height * 3, raster.Samples.Length);
        Assert.True(raster.Samples.Max() > 255, "Samples are 16-bit, not 8-bit.");
    }
}
