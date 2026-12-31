// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Canon;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// Checks the choice of colour matrix for each CR2 model.
/// </summary>
[Trait("Format", "Cr2")]
public class Cr2ColorMatrixTests
{
    // The source each of the corpus samples gets, by Exif Model. A model absent here gets the Canon average.
    private static readonly Dictionary<string, Cr2ColorMatrixSource> SampleSources = new()
    {
        ["eos-5d-mark-iii"] = Cr2ColorMatrixSource.Model,
        ["eos-5d-mark-iii-sraw2"] = Cr2ColorMatrixSource.Model,
        ["eos-5d-mark-iv"] = Cr2ColorMatrixSource.Model,
        ["eos-5d-mark-iv-dpr"] = Cr2ColorMatrixSource.Model,
        ["eos-5d-mark-iv-mraw"] = Cr2ColorMatrixSource.Model,
        ["eos-5ds-sraw2"] = Cr2ColorMatrixSource.Model,
        ["eos-800d"] = Cr2ColorMatrixSource.SensorSibling,
        ["powershot-g12"] = Cr2ColorMatrixSource.SensorSibling,
    };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> AllIds => Cr2Corpus.Ids();

    public static TheoryData<string> CommittedIds => Cr2Corpus.Ids(Cr2Tier.Committed);

    public static TheoryData<string> FetchedIds => Cr2Corpus.Ids(Cr2Tier.Fetched);

    [Theory]
    [InlineData("Canon EOS 5D Mark III", "EOS 5D Mark III", "Model")]
    [InlineData("Canon EOS 5D", "EOS 5D", "Model")]
    [InlineData("Canon EOS 5DS", "EOS 5DS", "Model")]
    [InlineData("canon eos-1ds mark ii", "EOS-1Ds Mark II", "Model")]
    [InlineData("Canon EOS DIGITAL REBEL XTi", "EOS 400D", "Model")]
    [InlineData("Canon EOS 400D DIGITAL", "EOS 400D", "Model")]
    [InlineData("Canon EOS REBEL T3i", "EOS 600D", "Model")]
    [InlineData("Canon EOS 5DS R", "EOS 5DS", "SensorSibling")]
    [InlineData("Canon EOS 550D", "EOS 600D", "SensorSibling")]
    [InlineData("Canon EOS REBEL T2i", "EOS 600D", "SensorSibling")]
    [InlineData("Canon EOS Kiss X4", "EOS 600D", "SensorSibling")]
    [InlineData("Canon EOS 800D", "EOS 200D", "SensorSibling")]
    [InlineData("Canon EOS REBEL T7i", "EOS 200D", "SensorSibling")]
    [InlineData("Canon EOS Kiss X9i", "EOS 200D", "SensorSibling")]
    [InlineData("Canon EOS 77D", "EOS 200D", "SensorSibling")]
    [InlineData("Canon EOS 9000D", "EOS 200D", "SensorSibling")]
    [InlineData("Canon PowerShot G12", "PowerShot S90", "SensorSibling")]
    public void Resolve_NamedModel_UsesTheTableEntryOrItsSibling(string exifModel, string tableModel, string expectedName)
    {
        var expected = Enum.Parse<CanonColorMatrixSource>(expectedName);
        RawColorMatrix matrix = CanonColorMatrices.Cr2.Resolve(exifModel, out CanonColorMatrixSource source);

        Assert.Equal(expected, source);
        Assert.True(CanonColorMatrices.Cr2.TryGet(tableModel, out RawColorMatrix entry));
        Assert.Equal(entry.ToRowMajor(), matrix.ToRowMajor());
    }

    [Theory]
    [InlineData("Canon EOS 7D Mark II")]
    [InlineData("Canon EOS 5D Mark V")]
    [InlineData("Canon EOS 6D Mark II")]
    [InlineData("Canon EOS R5")]
    [InlineData("Canon EOS 1D")]
    [InlineData("Nikon D850")]
    [InlineData("")]
    [InlineData(null)]
    public void Resolve_UnknownModel_UsesTheCanonAverage(string exifModel)
    {
        RawColorMatrix matrix = CanonColorMatrices.Cr2.Resolve(exifModel, out CanonColorMatrixSource source);

        Assert.Equal(CanonColorMatrixSource.Average, source);
        Assert.Equal(CanonColorMatrices.Cr2.Average.ToRowMajor(), matrix.ToRowMajor());
    }

    [Theory]
    [InlineData("AsShot")]
    [InlineData("Fallback")]
    public void CreateParameters_SetsTheSourceAndPassesTheAsShotWhiteBalance(string balanceName)
    {
        var balanceSource = Enum.Parse<Cr2WhiteBalanceSource>(balanceName);
        var metadata = new Cr2Metadata { AsShotWhiteBalance = new Vector3(2.1F, 1, 1.6F), WhiteBalanceSource = balanceSource };

        RawDevelopmentParameters parameters = Cr2ColorMatrices.CreateParameters(metadata, "Canon EOS 5D Mark IV");

        Assert.Equal(Cr2ColorMatrixSource.Model, metadata.ColorMatrixSource);
        Assert.True(CanonColorMatrices.Cr2.TryGet("EOS 5D Mark IV", out RawColorMatrix entry));
        Assert.Equal(entry.ToRowMajor(), parameters.CameraToXyz.ToRowMajor());
        if (balanceSource == Cr2WhiteBalanceSource.AsShot)
        {
            Assert.Equal(2.1F, parameters.AsShotWhiteBalance.Value.Red);
            Assert.Equal(1F, parameters.AsShotWhiteBalance.Value.Green);
            Assert.Equal(1.6F, parameters.AsShotWhiteBalance.Value.Blue);
        }
        else
        {
            Assert.Null(parameters.AsShotWhiteBalance);
        }
    }

    [Fact]
    public void CreateParameters_ModelNotKnown_SetsCanonAverage()
    {
        var metadata = new Cr2Metadata();

        Cr2ColorMatrices.CreateParameters(metadata, null);

        Assert.Equal(Cr2ColorMatrixSource.CanonAverage, metadata.ColorMatrixSource);
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public void Sample_ExiftoolModel_GetsItsRecordedSource(string id)
    {
        string model = Cr2Corpus.LoadExpected(Cr2Corpus.Get(id)).Exif.GetProperty("IFD0:Model").GetString();

        var metadata = new Cr2Metadata();
        Cr2ColorMatrices.CreateParameters(metadata, model);

        Assert.Equal(SampleSources.GetValueOrDefault(id, Cr2ColorMatrixSource.CanonAverage), metadata.ColorMatrixSource);
    }

    [Theory]
    [MemberData(nameof(CommittedIds))]
    public Task CreateParameters_CommittedSample_UsesTheModelInTheFile(string id) => AssertFileGetsItsSourceAsync(id);

    [Theory]
    [MemberData(nameof(FetchedIds))]
    public Task CreateParameters_FetchedSample_UsesTheModelInTheFile(string id) => AssertFileGetsItsSourceAsync(id);

    private static async Task AssertFileGetsItsSourceAsync(string id)
    {
        string path = await Cr2Corpus.GetFileAsync(Cr2Corpus.Get(id), Token);
        using FileStream stream = File.OpenRead(path);
        IImageInfo info = new Cr2Decoder().Identify(Configuration.Default, stream, Token);

        Cr2Metadata metadata = info.Metadata.GetCr2Metadata();
        string model = info.Metadata.ExifProfile.GetValue(ExifTag.Model).Value;
        Cr2ColorMatrices.CreateParameters(metadata, model);

        Assert.Equal(SampleSources.GetValueOrDefault(id, Cr2ColorMatrixSource.CanonAverage), metadata.ColorMatrixSource);
    }
}
