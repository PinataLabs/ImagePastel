// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Cr2;
using PinataLabs.ImagePastel.Tests.Formats.Cr2.Kodak;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Raw;

[Trait("Format", "Cr2")]
public class RawDevelopmentCorpusTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> CommittedRawIds => RawIds(Cr2Tier.Committed);

    public static TheoryData<string> FetchedRawIds => RawIds(Cr2Tier.Fetched);

    [Theory]
    [MemberData(nameof(CommittedRawIds))]
    public Task Develop_CommittedSample_ReachesCameraRgb(string id) => AssertDevelopsAsync(id);

    [Theory]
    [MemberData(nameof(FetchedRawIds))]
    public Task Develop_FetchedSample_ReachesCameraRgb(string id) => AssertDevelopsAsync(id);

    [Fact]
    public async Task HamiltonAdams_BeatsBilinearAcrossTheKodakSet()
    {
        var hamiltonAdams = new List<PsnrResult>();
        var bilinear = new List<PsnrResult>();
        var options = new RawDevelopmentOptions
        {
            ColorSpace = RawOutputColorSpace.CameraRgb,
            WhiteBalance = RawWhiteBalance.Custom,
            CustomWhiteBalance = new RawWhiteBalanceMultipliers(1, 1, 1),
        };

        foreach (KodakImage kodak in KodakSet.Images)
        {
            RgbRaster reference = await KodakSet.LoadAsync(kodak, CancellationToken);
            var mosaic = BayerMosaic.FromRgb(reference, BayerPhase.Rggb);
            using RawMosaic raw = RawTestMosaic.Create(mosaic.Width, mosaic.Height, CfaPattern.Rggb, (y, x) => mosaic.Samples[(y * mosaic.Width) + x], white: ushort.MaxValue);

            using Image<Rgb48> developed = RawDeveloper.Develop<Rgb48>(raw, RawTestMosaic.Parameters(), options, Configuration.Default, CancellationToken);

            hamiltonAdams.Add(PsnrResult.Compare(reference, RgbRaster.FromImage(developed)));
            bilinear.Add(PsnrResult.Compare(reference, mosaic.DemosaicBilinear()));
        }

        PsnrResult ha = PsnrResult.Mean(hamiltonAdams);
        PsnrResult bi = PsnrResult.Mean(bilinear);
        TestContext.Current.SendDiagnosticMessage($"Kodak mean PSNR (Rggb, 24 images): Hamilton-Adams R {ha.Red:F2}, G {ha.Green:F2}, B {ha.Blue:F2}, overall {ha.Overall:F2} dB; bilinear overall {bi.Overall:F2} dB");

        Assert.True(ha.Overall > bi.Overall + 2, $"Hamilton-Adams {ha.Overall:F2} dB should beat bilinear {bi.Overall:F2} dB by a clear margin.");
    }

    private static TheoryData<string> RawIds(Cr2Tier tier)
        => new(Cr2Corpus.Samples.Where(s => s.Tier == tier && s.Variant.Kind == Cr2Kind.Raw).Select(s => s.Id));

    private static async Task AssertDevelopsAsync(string id)
    {
        string path = await Cr2Corpus.GetFileAsync(Cr2Corpus.Get(id), CancellationToken);
        using FileStream file = File.OpenRead(path);
        using var stream = new BufferedReadStream(Configuration.Default, file);
        using RawMosaic mosaic = new Cr2DecoderCore(Configuration.Default).DecodeMosaic(stream, CancellationToken);
        var options = new RawDevelopmentOptions { ColorSpace = RawOutputColorSpace.CameraRgb, WhiteBalance = RawWhiteBalance.Daylight };

        using Image<Rgb48> image = RawDeveloper.Develop<Rgb48>(mosaic, RawTestMosaic.Parameters(), options, Configuration.Default, CancellationToken);

        Assert.Equal(mosaic.ActiveArea.Width, image.Width);
        Assert.Equal(mosaic.ActiveArea.Height, image.Height);
        Assert.Null(image.Metadata.IccProfile);
        Rgb48 centre = image[image.Width / 2, image.Height / 2];
        Assert.True(centre.R > 0 || centre.G > 0 || centre.B > 0, "The developed image is black at its centre.");
    }
}
