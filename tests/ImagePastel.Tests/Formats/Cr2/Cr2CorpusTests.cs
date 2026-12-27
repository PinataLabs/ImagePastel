// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

[Trait("Format", "Cr2")]
public class Cr2CorpusTests
{
    private const int CommittedCount = 6;

    private const int FetchedCount = 17;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> AllIds => Cr2Corpus.Ids();

    public static TheoryData<string> CommittedIds => Cr2Corpus.Ids(Cr2Tier.Committed);

    public static TheoryData<string> FetchedIds => Cr2Corpus.Ids(Cr2Tier.Fetched);

    [Fact]
    public void Manifest_ListsSixCommittedAndSeventeenFetchedSamples()
    {
        Assert.Equal(CommittedCount, Cr2Corpus.Samples.Count(s => s.Tier == Cr2Tier.Committed));
        Assert.Equal(FetchedCount, Cr2Corpus.Samples.Count(s => s.Tier == Cr2Tier.Fetched));
    }

    [Fact]
    public void Manifest_IdsAndFileNamesAreUnique()
    {
        Assert.Equal(Cr2Corpus.Samples.Count, Cr2Corpus.Samples.Select(s => s.Id).Distinct().Count());
        Assert.Equal(Cr2Corpus.Samples.Count, Cr2Corpus.Samples.Select(s => s.FileName).Distinct().Count());
    }

    // Only CC0 files may enter the repository or be fetched by CI. The rawsamples.ch imports on the
    // raw.pixls.us catalogue are CC BY-NC-SA and cannot be told apart by URL, so the licence is pinned per sample.
    [Theory]
    [MemberData(nameof(AllIds))]
    public void Manifest_Sample_IsCc0FromRawPixls(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);

        Assert.Equal("CC0-1.0", sample.Licence);
        Assert.StartsWith("https://raw.pixls.us/getfile.php/", sample.Url, StringComparison.Ordinal);
        Assert.Equal(64, sample.Sha256.Length);
        Assert.All(sample.Sha256, c => Assert.True(char.IsAsciiHexDigitLower(c)));
        Assert.False(string.IsNullOrWhiteSpace(sample.Author));
    }

    [Theory]
    [MemberData(nameof(CommittedIds))]
    public async Task CommittedSample_FileMatchesManifestHash(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);

        string path = await Cr2Corpus.GetFileAsync(sample, CancellationToken);

        Assert.Equal(sample.Sha256, await TestDataDownloads.ComputeSha256Async(path, CancellationToken));
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public void Expected_ExistsAndAgreesWithTheManifest(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);

        Cr2Expected expected = Cr2Corpus.LoadExpected(sample);

        Assert.Equal(id, expected.Id);
        Assert.Equal("0.22.3", expected.Tools.Libraw);
        Assert.Equal("13.67", expected.Tools.Exiftool);
        Assert.Equal(64, expected.PreviewSha256.Length);
        Assert.True(expected.Exif.GetProperty("IFD0:Model").GetString().Length > 0);

        if (sample.Variant.Kind != Cr2Kind.Raw)
        {
            Assert.Null(expected.Mosaic);
            Assert.False(string.IsNullOrWhiteSpace(expected.MosaicSkippedReason));

            // The frame of an mRAW file can have another shape than its image, but it holds as many pixels.
            int sensorWidth = expected.Exif.GetProperty("Canon:SensorWidth").GetInt32();
            int sensorHeight = expected.Exif.GetProperty("Canon:SensorHeight").GetInt32();
            Assert.Equal(sensorWidth * sensorHeight, sample.Header.SamplesPerLine * sample.Header.Lines);
            Assert.InRange(expected.ImageArea.Width, 1, sensorWidth);
            Assert.Equal(sensorHeight, expected.ImageArea.Height);
            return;
        }

        Cr2Mosaic mosaic = expected.Mosaic;
        Assert.NotNull(mosaic);
        Assert.Null(expected.MosaicSkippedReason);
        Assert.Null(expected.ImageArea);

        long codedFrameSamples = (long)sample.Header.SamplesPerLine * sample.Header.Lines * sample.Header.Components;
        Assert.Equal(codedFrameSamples, (long)mosaic.Width * mosaic.Height);
        Assert.True(mosaic.Maximum < 1 << sample.Header.Bits);
        Assert.Equal(64, mosaic.Sha256.Length);
        Assert.NotEmpty(mosaic.Spots);
        Assert.All(mosaic.Spots, s =>
        {
            Assert.InRange(s.X, 0, mosaic.Width - 1);
            Assert.InRange(s.Y, 0, mosaic.Height - 1);
            Assert.InRange(s.Value, mosaic.Minimum, mosaic.Maximum);
        });
        Assert.InRange(mosaic.ActiveArea.Left + mosaic.ActiveArea.Width, 1, mosaic.Width);
        Assert.InRange(mosaic.ActiveArea.Top + mosaic.ActiveArea.Height, 1, mosaic.Height);
    }

    [Theory]
    [InlineData("eos-20d", null, 2, 12)]
    [InlineData("eos-40d", new[] { 1, 1952, 1992 }, 2, 14)]
    [InlineData("eos-50d", new[] { 2, 1616, 1600 }, 4, 14)]
    [InlineData("eos-5d-mark-iv", new[] { 1, 3440, 3440 }, 4, 14)]
    [InlineData("eos-40d-sraw2", new[] { 3, 976, 960 }, 3, 15)]
    public void Manifest_Header_HoldsWhatTheFileSays(string id, int[] slices, int components, int bits)
    {
        Cr2Header header = Cr2Corpus.Get(id).Header;

        Assert.Equal(slices, header.Slices?.ToArray());
        Assert.Equal(components, header.Components);
        Assert.Equal(bits, header.Bits);
    }

    [Fact]
    public void Manifest_Variants_MatchTheHeaders()
    {
        foreach (Cr2Sample sample in Cr2Corpus.Samples)
        {
            Assert.Equal(sample.Variant.Dpr ? 2 : 1, sample.Header.LosslessImages);
            if (sample.Variant.Kind == Cr2Kind.Raw)
            {
                Assert.Equal(new[] { 1, 1 }, sample.Header.Sampling);
            }
            else
            {
                Assert.Equal(3, sample.Header.Components);
                Assert.Equal(sample.Variant.Kind == Cr2Kind.MRaw ? new[] { 2, 2 } : new[] { 2, 1 }, sample.Header.Sampling);
            }
        }
    }

    [Theory]
    [MemberData(nameof(FetchedIds))]
    public async Task FetchedSample_DownloadsAndMatchesManifestHash(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);

        string path = await Cr2Corpus.GetFileAsync(sample, CancellationToken);

        Assert.Equal(sample.Sha256, await TestDataDownloads.ComputeSha256Async(path, CancellationToken));
    }
}
