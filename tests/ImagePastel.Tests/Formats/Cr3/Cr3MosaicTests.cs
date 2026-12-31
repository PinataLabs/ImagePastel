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

    public static TheoryData<string> CommittedRawIds => Cr3Corpus.Ids(Cr3Kind.Raw, Cr3Tier.Committed);

    public static TheoryData<string> FetchedRawIds => Cr3Corpus.Ids(Cr3Kind.Raw, Cr3Tier.Fetched);

    public static TheoryData<string> CommittedCRawIds => Cr3Corpus.Ids(Cr3Kind.CRaw, Cr3Tier.Committed);

    public static TheoryData<string> FetchedCRawIds => Cr3Corpus.Ids(Cr3Kind.CRaw, Cr3Tier.Fetched);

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

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void DecodeMosaic_SyntheticFile_GivesTheSamplesAndWhatDevelopmentNeeds(int tileCount)
    {
        ushort[] samples = Cr3TestFile.CreateSamples();

        using RawMosaic mosaic = Decode(Cr3TestFile.CreateLossless(samples, tileCount));

        Assert.Equal(samples, mosaic.Samples.DangerousGetSingleSpan().ToArray());
        Assert.Equal(new Rectangle(4, 4, Cr3TestFile.ActiveWidth, Cr3TestFile.ActiveHeight), mosaic.ActiveArea);
        Assert.Equal(CfaPattern.Rggb, mosaic.Pattern);
        Assert.Equal(new float[] { 501, 502, 503, 504 }, Levels(mosaic.BlackLevel));
        Assert.Equal(16383, mosaic.WhiteLevel);
    }

    // The black levels of the file are placed as the active area sees the CFA, and so is the pattern.
    [Fact]
    public void DecodeMosaic_ActiveAreaOnAnOddColumn_ShiftsThePatternAndTheLevels()
    {
        Cr3TestFile file = Cr3TestFile.CreateLossless(Cr3TestFile.CreateSamples(), activeLeft: 5);

        using RawMosaic mosaic = Decode(file);

        Assert.Equal(CfaPattern.Grbg, mosaic.Pattern);
        Assert.Equal(new float[] { 502, 501, 504, 503 }, Levels(mosaic.BlackLevel));
    }

    [Fact]
    public void DecodeMosaic_WithoutKnownColorData_MeasuresTheBlackLevelInTheMaskedColumns()
    {
        Cr3TestFile file = Cr3TestFile.CreateLossless(Cr3TestFile.CreateSamples());
        file.TimedTrack.Child("mdia").Child("minf").Child("stbl").Child("stsd").Boxes.Single().Type = "free";

        using RawMosaic mosaic = Decode(file);

        Assert.Equal(new float[] { 511, 512, 513, 514 }, Levels(mosaic.BlackLevel));
    }

    [Fact]
    public void DecodeMosaic_DualPixelFile_GivesTheFirstImage()
    {
        ushort[] first = Cr3TestFile.CreateSamples();
        Cr3TestFile file = Cr3TestFile.CreateDualPixel(first, first.Select(v => (ushort)(v ^ 1)).ToArray());

        using RawMosaic mosaic = Decode(file);

        Assert.Equal(first, mosaic.Samples.DangerousGetSingleSpan().ToArray());
    }

    // docs/cr3/crx.md, "What is refused". A name is a field of CMP1 that no lossless sample has with this value.
    [Theory]
    [InlineData("codec version 0x200", 4, 2)]
    [InlineData("12 bits per sample", 24, 12)]
    [InlineData("16 bits per sample", 24, 16)]
    [InlineData("GRBG layout", 25, 0x41)]
    [InlineData("wavelet levels", 26, 3)]
    [InlineData("tile flags", 27, 0x80)]
    [InlineData("extended header", 32, 0x80)]
    [InlineData("plane field", 37, 2)]
    [InlineData("four tiles side by side", 19, Cr3TestFile.SensorWidth / 4)]
    [InlineData("two rows of tiles", 23, Cr3TestFile.SensorHeight / 2)]
    [InlineData("unequal tiles", 19, Cr3TestFile.SensorWidth - 2)]
    [InlineData("odd tiles", 19, Cr3TestFile.SensorWidth - 1)]
    public void DecodeMosaic_FormThatNoLosslessSampleHas_IsNotSupportedButIdentifies(string form, int offset, byte value)
    {
        Cr3TestFile file = Cr3TestFile.CreateLossless(Cr3TestFile.CreateSamples());
        file.RawHeader.Fields[offset] = value;

        Exception exception = Record.Exception(() => Decode(file));

        Assert.True(exception is NotSupportedException, $"{form}: {exception}");
        Assert.Equal(Cr3TestFile.ActiveWidth, new Cr3Decoder().Identify(Configuration.Default, new MemoryStream(file.ToArray()), CancellationToken).Width);
    }

    [Theory]
    [InlineData(31)] // The length of the headers.
    [InlineData(29)]
    public void DecodeMosaic_WrongLengthOfHeaders_Throws(int offset)
    {
        Cr3TestFile file = Cr3TestFile.CreateLossless(Cr3TestFile.CreateSamples());
        file.RawHeader.Fields[offset] ^= 8;

        Assert.Throws<InvalidImageContentException>(() => Decode(file));
    }

    private static float[] Levels(CfaBlackLevel black) => [black.TopLeft, black.TopRight, black.BottomLeft, black.BottomRight];

    private static RawMosaic Decode(Cr3TestFile file)
    {
        using var stream = new BufferedReadStream(Configuration.Default, new MemoryStream(file.ToArray()));
        return Decode(stream);
    }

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
        Assert.Equal(expected.Values.BlackLevels.Select(l => (float)l), Levels(mosaic.BlackLevel));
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
