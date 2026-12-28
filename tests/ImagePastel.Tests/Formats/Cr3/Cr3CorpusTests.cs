// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

[Trait("Format", "Cr3")]
public class Cr3CorpusTests
{
    private const int CommittedCount = 4;

    private const int FetchedCount = 13;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> AllIds => Cr3Corpus.Ids();

    public static TheoryData<string> CommittedIds => Cr3Corpus.Ids(Cr3Tier.Committed);

    public static TheoryData<string> FetchedIds => Cr3Corpus.Ids(Cr3Tier.Fetched);

    [Fact]
    public void Manifest_ListsFourCommittedAndThirteenFetchedSamples()
    {
        Assert.Equal(CommittedCount, Cr3Corpus.Samples.Count(s => s.Tier == Cr3Tier.Committed));
        Assert.Equal(FetchedCount, Cr3Corpus.Samples.Count(s => s.Tier == Cr3Tier.Fetched));
    }

    [Fact]
    public void Manifest_IdsAndFileNamesAreUnique()
    {
        Assert.Equal(Cr3Corpus.Samples.Count, Cr3Corpus.Samples.Select(s => s.Id).Distinct().Count());
        Assert.Equal(Cr3Corpus.Samples.Count, Cr3Corpus.Samples.Select(s => s.FileName).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public void Manifest_Sample_IsCc0FromRawPixls(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);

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
        Cr3Sample sample = Cr3Corpus.Get(id);

        string path = await Cr3Corpus.GetFileAsync(sample, CancellationToken);

        Assert.Equal(sample.Sha256, await TestDataDownloads.ComputeSha256Async(path, CancellationToken));
    }

    [Theory]
    [MemberData(nameof(FetchedIds))]
    public async Task FetchedSample_DownloadsAndMatchesManifestHash(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);

        string path = await Cr3Corpus.GetFileAsync(sample, CancellationToken);

        Assert.Equal(sample.Sha256, await TestDataDownloads.ComputeSha256Async(path, CancellationToken));
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public void Expected_BoxDumpAgreesWithExifToolAndTheManifest(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);

        Cr3Expected expected = Cr3Corpus.LoadExpected(sample);

        Assert.Equal(id, expected.Id);
        Assert.Equal("13.67", expected.Tools.Exiftool);
        Assert.Equal("crx ", expected.Boxes.MajorBrand);

        Cr3Track[] raw = expected.Boxes.Tracks.Where(t => t.Cmp1 is not null).ToArray();
        int largest = raw.Max(t => t.Cmp1.Width);
        Cr3Track[] fullRaw = raw.Where(t => t.Cmp1.Width == largest).ToArray();
        Assert.Equal(sample.Variant.Dpr ? 2 : 1, fullRaw.Length);
        Assert.Equal(sample.Variant.Kind == Cr3Kind.CRaw ? 3 : 0, fullRaw[0].Cmp1.WaveletLevels);

        Cr3SensorInfo sensor = expected.Values.SensorInfo;
        Assert.Equal(sensor.Width, fullRaw[0].Cmp1.Width);
        Assert.Equal(sensor.Height, fullRaw[0].Cmp1.Height);

        Cr3Preview fullSize = expected.Previews.FullSize;
        Assert.Equal(sample.Variant.HdrPq ? "hevc" : "jpeg", fullSize.Codec);
        Assert.Equal((expected.ActiveArea.Width, expected.ActiveArea.Height), (fullSize.Width, fullSize.Height));
        if (sample.Variant.HdrPq)
        {
            Assert.Null(fullSize.Exiftool);
        }
        else
        {
            Assert.Equal(fullSize.Sha256, fullSize.Exiftool.Sha256);
        }

        Assert.Equal(4, expected.Values.AsShotRggb.Count);
        Assert.Equal(4, expected.Values.BlackLevels.Count);
    }
}
