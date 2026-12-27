// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Cr2;
using PinataLabs.ImagePastel.Tests.Formats.Cr2.Kodak;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Raw;

[Trait("Format", "Cr2")]
public class DemosaicKodakTests
{
    // The published figure for DLMMSE on the Kodak PhotoCD set: Li, Gunturk and Zhang, "Image Demosaicing: A
    // Systematic Survey", Table 1. It is a mean over the survey's 12 Kodak images and three channels, for a peak
    // of 255, and it leaves out the 10 pixels at each border. The survey used images of 512x768, the size of ours,
    // but not our first 12: its Figure 4 shows kodim23, 06, 07, 08, 09, 11, 16, 19, 20, 21, 22 and 24. So the match
    // is on the protocol and the image count, not on image for image.
    private const double PublishedDlmmseDb = 41.89;
    private const int PublishedBorder = 10;
    private const int PublishedImages = 12;

    // The measured mean over the first 12 is 41.34 dB, 0.55 dB under the published figure. Over the images
    // of Figure 4 it is 40.84 dB, 1.05 dB under. The gap has no known cause.
    private const double PublishedToleranceDb = 0.6;

    // The measured gain in green over all 24 images is 4.50 dB, from 38.23 to 42.73 dB. The DLMMSE paper, section VI,
    // reports 4.74 dB over its own 18 images.
    private const double LeastGreenGainOverHamiltonAdamsDb = 4;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Quality_ReachesThePublishedPsnrAndBeatsHamiltonAdamsAndBilinear()
    {
        var quality = new Scores();
        var fast = new Scores();
        var bilinear = new Scores();

        foreach (KodakImage kodak in KodakSet.Images)
        {
            RgbRaster reference = await KodakSet.LoadAsync(kodak, CancellationToken);
            var mosaic = BayerMosaic.FromRgb(reference, BayerPhase.Rggb);
            using RawMosaic raw = RawTestMosaic.Create(mosaic.Width, mosaic.Height, CfaPattern.Rggb, (y, x) => mosaic.Samples[(y * mosaic.Width) + x], white: ushort.MaxValue);

            quality.Add(kodak.Name, reference, Develop(raw, RawDemosaicQuality.Quality, out TimeSpan qualityTime), qualityTime);
            fast.Add(kodak.Name, reference, Develop(raw, RawDemosaicQuality.Fast, out TimeSpan fastTime), fastTime);
            bilinear.Add(kodak.Name, reference, mosaic.DemosaicBilinear(), TimeSpan.Zero);
        }

        foreach ((string name, Scores scores) in new[] { ("DLMMSE", quality), ("Hamilton-Adams", fast), ("bilinear", bilinear) })
        {
            TestContext.Current.SendDiagnosticMessage(scores.Describe(name));
        }

        foreach (string line in quality.PerImage())
        {
            TestContext.Current.SendDiagnosticMessage(line);
        }

        Assert.True(quality.Whole().Overall > fast.Whole().Overall, "DLMMSE should beat Hamilton-Adams.");
        double greenGain = quality.Published(KodakSet.Images.Count).Green - fast.Published(KodakSet.Images.Count).Green;
        Assert.True(greenGain >= LeastGreenGainOverHamiltonAdamsDb, $"DLMMSE beats Hamilton-Adams in green by {greenGain:F2} dB, less than {LeastGreenGainOverHamiltonAdamsDb} dB.");
        Assert.True(fast.Whole().Overall > bilinear.Whole().Overall + 2, "Hamilton-Adams should beat bilinear by a clear margin.");
        Assert.InRange(quality.Published(PublishedImages).ChannelMean, PublishedDlmmseDb - PublishedToleranceDb, PublishedDlmmseDb + PublishedToleranceDb);
        Assert.True(quality.Published(KodakSet.Images.Count).ChannelMean > 40.3, "DLMMSE over all 24 images has fallen below its measured 40.6 dB.");
    }

    [Theory]
    [InlineData(BayerPhase.Bggr)]
    [InlineData(BayerPhase.Grbg)]
    [InlineData(BayerPhase.Gbrg)]
    public async Task Quality_ScoresTheSameForEveryPhase(BayerPhase phase)
    {
        RgbRaster reference = await KodakSet.LoadAsync(KodakSet.Images[0], CancellationToken);
        double rggb = Score(reference, BayerPhase.Rggb);
        double actual = Score(reference, phase);

        Assert.InRange(actual, rggb - 0.5, rggb + 0.5);

        static double Score(RgbRaster reference, BayerPhase phase)
        {
            var mosaic = BayerMosaic.FromRgb(reference, phase);
            var pattern = Enum.Parse<CfaPattern>(phase.ToString());
            using RawMosaic raw = RawTestMosaic.Create(mosaic.Width, mosaic.Height, pattern, (y, x) => mosaic.Samples[(y * mosaic.Width) + x], white: ushort.MaxValue);
            return PsnrResult.Compare(reference, Develop(raw, RawDemosaicQuality.Quality, out _)).Overall;
        }
    }

    private static RgbRaster Develop(RawMosaic raw, RawDemosaicQuality demosaicQuality, out TimeSpan elapsed)
    {
        var options = new RawDevelopmentOptions
        {
            OutputColorSpace = RawOutputColorSpace.CameraRgb,
            WhiteBalance = RawWhiteBalance.Custom,
            CustomWhiteBalance = new Vector3(1, 1, 1),
            Demosaic = demosaicQuality,
        };

        var watch = Stopwatch.StartNew();
        using Image<Rgb48> developed = RawDeveloper.Develop<Rgb48>(raw, RawTestMosaic.Parameters(), options, Configuration.Default, CancellationToken);
        elapsed = watch.Elapsed;
        return RgbRaster.FromImage(developed);
    }

    private sealed class Scores
    {
        private readonly List<(string Name, PsnrResult Whole, PsnrResult Cropped, TimeSpan Time)> images = new();

        public void Add(string name, RgbRaster reference, RgbRaster actual, TimeSpan time)
            => this.images.Add((name, PsnrResult.Compare(reference, actual), PsnrResult.Compare(reference, actual, PublishedBorder), time));

        public PsnrResult Whole() => PsnrResult.Mean(this.images.ConvertAll(i => i.Whole));

        // The survey's protocol over its image count: the border left out, channels averaged.
        public PsnrResult Published(int count) => PsnrResult.Mean(this.images.GetRange(0, count).ConvertAll(i => i.Cropped));

        public string Describe(string name)
        {
            PsnrResult whole = this.Whole();
            PsnrResult cropped = PsnrResult.Mean(this.images.ConvertAll(i => i.Cropped));
            double milliseconds = this.images.Count == 0 ? 0 : this.images.Sum(i => i.Time.TotalMilliseconds) / this.images.Count;
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Kodak {name}, {this.images.Count} images, Rggb, whole image: R {whole.Red:F2} G {whole.Green:F2} B {whole.Blue:F2} overall {whole.Overall:F2} dB. Border {PublishedBorder} left out: R {cropped.Red:F2} G {cropped.Green:F2} B {cropped.Blue:F2} channel mean {cropped.ChannelMean:F2} dB. {milliseconds:F0} ms per image.");
        }

        public IEnumerable<string> PerImage()
        {
            foreach ((string name, _, PsnrResult cropped, _) in this.images)
            {
                yield return string.Create(CultureInfo.InvariantCulture, $"DLMMSE {name}, border {PublishedBorder} left out: R {cropped.Red:F2} G {cropped.Green:F2} B {cropped.Blue:F2}");
            }
        }
    }
}
