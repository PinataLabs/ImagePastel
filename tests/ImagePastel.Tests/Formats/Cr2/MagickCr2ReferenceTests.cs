// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Linq;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

[Trait("Format", "Cr2")]
public class MagickCr2ReferenceTests
{
    private static string FirstSample()
    {
        string sample = Cr2Samples.Find().FirstOrDefault();
        Assert.SkipWhen(sample is null, $"No CR2 sample in {Cr2Samples.CommittedDirectory} or ${Cr2Samples.DirectoryVariable}.");
        return sample;
    }

    [Fact]
    public void DecodePinned_ComparedWithItselfScoresDeltaEZero()
    {
        string sample = FirstSample();
        RgbRaster first = MagickCr2Reference.DecodePinned(sample);
        RgbRaster second = MagickCr2Reference.DecodePinned(sample);

        DeltaEResult result = DeltaEResult.Compare(first, second);
        Assert.Equal(0, result.Mean);
        Assert.Equal(0, result.P95);
        Assert.Equal(0, result.Max);
    }

    [Fact]
    public void Decode_AutoBrighteningChangesTheOutput()
    {
        string sample = FirstSample();
        RgbRaster pinned = MagickCr2Reference.Decode(sample, Cr2Development.Pinned);
        RgbRaster brightened = MagickCr2Reference.Decode(sample, Cr2Development.Pinned with { AutoBrighten = true });

        Assert.True(MagickCr2Reference.MeanSample(brightened) > MagickCr2Reference.MeanSample(pinned));
        Assert.False(DeltaEResult.Compare(pinned, brightened).IsWithin(maxMean: 0.5, maxP95: 0.5));
    }

    [Fact]
    public void Decode_CameraWhiteBalanceAndOutputColorChangeTheOutput()
    {
        string sample = FirstSample();
        RgbRaster pinned = MagickCr2Reference.Decode(sample, Cr2Development.Pinned);
        foreach (Cr2Development changed in new[] { Cr2Development.Pinned with { CameraWhiteBalance = false }, Cr2Development.Pinned with { OutputColor = 0 } })
        {
            Assert.False(DeltaEResult.Compare(pinned, MagickCr2Reference.Decode(sample, changed)).IsWithin(maxMean: 0.5, maxP95: 0.5), changed.ToString());
        }
    }

    [Fact]
    public void Decode_ReturnsAThreeChannelSixteenBitImage()
    {
        RgbRaster raster = MagickCr2Reference.DecodePinned(FirstSample());
        Assert.True(raster.Width > 0 && raster.Height > 0);
        Assert.Equal(raster.Width * raster.Height * 3, raster.Samples.Length);
        Assert.True(raster.Samples.Max() > 255, "Samples are 16-bit, not 8-bit.");
    }
}
