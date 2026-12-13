// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Cr2;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Raw;

[Trait("Format", "Cr2")]
public class RawDevelopedHashTests
{
    // The SHA-256 of eos-40d developed to camera RGB, Fast demosaicing, no white balance, Clip mode, as
    // 16-bit samples. The sample never clips in its active area, so its white level is its sample maximum
    // and its development is what it was before the white level was detected from the samples (hash taken
    // from origin/main at 35cad44f6; the centre pixel was then 289, 331, 127).
    private const string UnclippedSampleHash = "AA38E0C6A25DB6C9155F0F6CD6FCE37690820E82D86B4C62EBD3EEC04EB6197C";

    [Fact]
    public void Develop_CommittedSampleThatDoesNotClip_IsUnchangedByWhiteLevelDetection()
    {
        using FileStream file = File.OpenRead(Cr2Corpus.GetCommittedPath(Cr2Corpus.Get("eos-40d")));
        using var stream = new BufferedReadStream(Configuration.Default, file);
        using RawMosaic mosaic = new Cr2DecoderCore(Configuration.Default).DecodeMosaic(stream, TestContext.Current.CancellationToken);
        var options = new RawDevelopmentOptions
        {
            ColorSpace = RawOutputColorSpace.CameraRgb,
            WhiteBalance = RawWhiteBalance.Custom,
            CustomWhiteBalance = new RawWhiteBalanceMultipliers(1, 1, 1),
            DemosaicQuality = RawDemosaicQuality.Fast,
            HighlightMode = RawHighlightMode.Clip,
        };

        using Image<Rgb48> image = RawDeveloper.Develop<Rgb48>(mosaic, RawTestMosaic.Parameters(), options, Configuration.Default, TestContext.Current.CancellationToken);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                hash.AppendData(MemoryMarshal.AsBytes(accessor.GetRowSpan(y)));
            }
        });

        Rgb48 mid = image[image.Width / 2, image.Height / 2];
        string actual = Convert.ToHexString(hash.GetHashAndReset());
        Assert.Equal((289, 331, 127), (mid.R, mid.G, mid.B));

        Assert.Equal(mosaic.SampleMaximum, mosaic.WhiteLevel);
        Assert.Equal(UnclippedSampleHash, actual);
    }
}
