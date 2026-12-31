// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

/// <summary>
/// The raw mosaics of the samples, against the reference in the expected JSON.
/// </summary>
[Trait("Format", "Cr3")]
public class Cr3MosaicTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> CommittedRawIds => Ids(Cr3Kind.Raw, Cr3Tier.Committed);

    public static TheoryData<string> FetchedRawIds => Ids(Cr3Kind.Raw, Cr3Tier.Fetched);

    public static TheoryData<string> CommittedCRawIds => Ids(Cr3Kind.CRaw, Cr3Tier.Committed);

    public static TheoryData<string> FetchedCRawIds => Ids(Cr3Kind.CRaw, Cr3Tier.Fetched);

    [Theory]
    [MemberData(nameof(CommittedRawIds))]
    public Task DecodeMosaic_CommittedRawSample_MatchesTheReference(string id) => AssertMatchesReferenceAsync(id);

    [Theory]
    [MemberData(nameof(FetchedRawIds))]
    public Task DecodeMosaic_FetchedRawSample_MatchesTheReference(string id) => AssertMatchesReferenceAsync(id);

    [Theory]
    [MemberData(nameof(CommittedCRawIds))]
    public Task DecodeMosaic_CommittedCRawSample_IsNotSupported(string id) => AssertCRawRefusedAsync(id);

    [Theory]
    [MemberData(nameof(FetchedCRawIds))]
    public Task DecodeMosaic_FetchedCRawSample_IsNotSupported(string id) => AssertCRawRefusedAsync(id);

    private static TheoryData<string> Ids(Cr3Kind kind, Cr3Tier tier)
        => new(Cr3Corpus.Samples.Where(s => s.Variant.Kind == kind && s.Tier == tier).Select(s => s.Id));

    private static async Task AssertMatchesReferenceAsync(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);
        Cr3Expected expected = Cr3Corpus.LoadExpected(sample);
        using FileStream file = File.OpenRead(await Cr3Corpus.GetFileAsync(sample, CancellationToken));
        using var stream = new BufferedReadStream(Configuration.Default, file);

        using RawMosaic mosaic = Decode(stream);

        Assert.Equal((expected.Mosaic.Width, expected.Mosaic.Height), (mosaic.Samples.Width, mosaic.Samples.Height));
        Assert.Equal(expected.Mosaic.Sha256, Hash(mosaic.Samples));

        Cr3ActiveArea area = expected.ActiveArea;
        Assert.Equal(new Rectangle(area.Left, area.Top, area.Width, area.Height), mosaic.ActiveArea);
        Assert.Equal(CfaPattern.Rggb, mosaic.Pattern);
        CfaBlackLevel black = mosaic.BlackLevel;
        Assert.Equal(expected.Values.BlackLevels.Select(l => (float)l), new[] { black.TopLeft, black.TopRight, black.BottomLeft, black.BottomRight });
        Assert.InRange(mosaic.WhiteLevel, expected.Values.BlackLevels.Max() + 1, 16383);
    }

    private static async Task AssertCRawRefusedAsync(string id)
    {
        using FileStream file = File.OpenRead(await Cr3Corpus.GetFileAsync(Cr3Corpus.Get(id), CancellationToken));
        using var stream = new BufferedReadStream(Configuration.Default, file);

        NotSupportedException exception = Assert.Throws<NotSupportedException>(() => Decode(stream));

        Assert.Contains("C-RAW", exception.Message);
    }

    private static RawMosaic Decode(BufferedReadStream stream)
        => new Cr3DecoderCore(Configuration.Default, Cr3DecodeTarget.Developed, false).DecodeMosaic(stream, CancellationToken);

    private static string Hash(Buffer2D<ushort> samples)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int y = 0; y < samples.Height; y++)
        {
            hash.AppendData(MemoryMarshal.AsBytes(samples.DangerousGetRowSpan(y)));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
