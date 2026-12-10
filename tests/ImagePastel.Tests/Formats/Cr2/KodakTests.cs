// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Tests.Formats.Cr2.Kodak;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

[Trait("Format", "Cr2")]
public class KodakTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public void Manifest_ListsTheTwentyFourImagesWithPinnedHashes()
    {
        Assert.Equal(24, KodakSet.Images.Count);
        Assert.Equal(24, KodakSet.Images.Select(i => i.Name).Distinct().Count());
        Assert.All(KodakSet.Images, image =>
        {
            Assert.Equal($"https://r0k.us/graphics/kodak/kodak/{image.Name}.png", image.Url);
            Assert.Matches("^[0-9a-f]{64}$", image.Sha256);
        });
    }

    [Fact]
    public async Task Bilinear_ReachesTheExpectedPsnrAcrossTheSet()
    {
        var results = new List<PsnrResult>();
        foreach (KodakImage image in KodakSet.Images)
        {
            RgbRaster reference = await KodakSet.LoadAsync(image, CancellationToken);
            results.Add(PsnrResult.Compare(reference, BayerMosaic.FromRgb(reference, BayerPhase.Rggb).DemosaicBilinear()));
        }

        PsnrResult mean = PsnrResult.Mean(results);
        TestContext.Current.SendDiagnosticMessage($"Kodak bilinear mean PSNR (Rggb, 24 images): R {mean.Red:F2}, G {mean.Green:F2}, B {mean.Blue:F2}, overall {mean.Overall:F2} dB");

        Assert.InRange(mean.Overall, 27.0, 31.0);
        Assert.True(mean.Green > mean.Red && mean.Green > mean.Blue, "Green has twice the samples, so bilinear recovers it best.");
    }

    [Theory]
    [InlineData(BayerPhase.Bggr)]
    [InlineData(BayerPhase.Grbg)]
    [InlineData(BayerPhase.Gbrg)]
    public async Task Bilinear_ScoresTheSameForEveryPhase(BayerPhase phase)
    {
        RgbRaster reference = await KodakSet.LoadAsync(KodakSet.Images[0], CancellationToken);
        double rggb = PsnrResult.Compare(reference, BayerMosaic.FromRgb(reference, BayerPhase.Rggb).DemosaicBilinear()).Overall;
        double actual = PsnrResult.Compare(reference, BayerMosaic.FromRgb(reference, phase).DemosaicBilinear()).Overall;

        // The scene is not symmetric, so phases differ a little, but a wrong phase table would differ by many dB.
        Assert.InRange(actual, rggb - 1.5, rggb + 1.5);
    }

    [Fact]
    public async Task DeltaE_RatesBilinearDemosaicAsCloseToTheOriginal()
    {
        RgbRaster reference = await KodakSet.LoadAsync(KodakSet.Images[0], CancellationToken);
        DeltaEResult result = DeltaEResult.Compare(reference, BayerMosaic.FromRgb(reference, BayerPhase.Rggb).DemosaicBilinear());
        TestContext.Current.SendDiagnosticMessage($"Kodak kodim01 bilinear vs original after 8x box: {result}");
        Assert.True(result.IsWithin(), result.ToString());
    }
}
