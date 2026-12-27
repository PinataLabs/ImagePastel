// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Raw;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// Checks the fitted colour matrices against the training patches that <c>build/cr2-colour-matrices.py</c>
/// committed, and the choice of matrix for each model.
/// </summary>
[Trait("Format", "Cr2")]
public class Cr2ColorMatrixTests
{
    // The limits this slice records for the fit. The largest mean is the PowerShot S90 at 1.94 and the largest
    // single patch is also the S90's at 6.75; the DSLRs have means near 1 and maxima below 5.
    private const double MeanLimit = 2.5;

    private const double MaxLimit = 8;

    private static readonly JsonDocument Patches = JsonDocument.Parse(File.ReadAllText(Path.Combine(Cr2Corpus.DirectoryPath, "ColourMatrices", "training-patches.json")));

    private static readonly JsonDocument Report = JsonDocument.Parse(File.ReadAllText(Path.Combine(Cr2Corpus.DirectoryPath, "ColourMatrices", "fit-report.json")));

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

    public static TheoryData<string> Models => new(Cr2ColorMatrixTable.Models);

    public static TheoryData<string> AllIds => Cr2Corpus.Ids();

    public static TheoryData<string> CommittedIds => Cr2Corpus.Ids(Cr2Tier.Committed);

    public static TheoryData<string> FetchedIds => Cr2Corpus.Ids(Cr2Tier.Fetched);

    [Fact]
    public void Table_HoldsTheModelsOfTheTrainingPatchesAndTheReport()
    {
        string[] models = Cr2ColorMatrixTable.Models.OrderBy(m => m).ToArray();

        Assert.Equal(14, models.Length);
        Assert.Equal(models, Patches.RootElement.GetProperty("cameras").EnumerateObject().Select(p => p.Name).OrderBy(m => m).ToArray());
        Assert.Equal(models, Report.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(m => m).ToArray());
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void Fit_ReproducesTheTrainingPatches(string model)
    {
        (double mean, double max) = MeasureFit(model);

        JsonElement reported = Report.RootElement.GetProperty(model);
        Assert.True(mean <= MeanLimit, $"{model}: mean ΔE2000 {mean:F2} is above {MeanLimit}.");
        Assert.True(max <= MaxLimit, $"{model}: max ΔE2000 {max:F2} is above {MaxLimit}.");
        Assert.Equal(reported.GetProperty("mean").GetDouble(), mean, 0.01);
        Assert.Equal(reported.GetProperty("max").GetDouble(), max, 0.01);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void Develop_D65Neutral_IsWhiteWithAsShotAndWithDaylightWhiteBalance(string model)
    {
        JsonElement response = Patches.RootElement.GetProperty("cameras").GetProperty(model).GetProperty("response");
        double[] neutral = response.EnumerateArray().Select(e => e.GetDouble()).ToArray();
        Assert.True(Cr2ColorMatrixTable.TryGet(model, out RawColorMatrix matrix));

        // A D65 neutral reads (r, 1, b) in camera RGB, scaled so that green is 8000 of a white level of 10000.
        ushort red = (ushort)Math.Round(neutral[0] * 8000);
        ushort blue = (ushort)Math.Round(neutral[2] * 8000);
        var options = new RawDevelopmentOptions { OutputColorSpace = RawOutputColorSpace.LinearSrgb };
        var asShot = new RawWhiteBalanceMultipliers((float)(1 / neutral[0]), 1, (float)(1 / neutral[2]));

        foreach (RawWhiteBalance balance in new[] { RawWhiteBalance.AsShot, RawWhiteBalance.Daylight })
        {
            options.WhiteBalance = balance;
            using RawMosaic mosaic = RawTestMosaic.Flat(8, 8, CfaPattern.Rggb, red, 8000, blue);
            using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(matrix, asShot), options, Configuration.Default, Token);

            (float r, float g, float b) = RawTestMosaic.At(image, 4, 4);
            Assert.True(
                Math.Abs(r - 0.8F) < 3e-3F && Math.Abs(g - 0.8F) < 3e-3F && Math.Abs(b - 0.8F) < 3e-3F,
                $"{model} with {balance}: a D65 neutral developed to ({r}, {g}, {b}) instead of (0.8, 0.8, 0.8).");
        }
    }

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
        var expected = Enum.Parse<Cr2ColorMatrixSource>(expectedName);
        RawColorMatrix matrix = Cr2ColorMatrices.Resolve(exifModel, out Cr2ColorMatrixSource source);

        Assert.Equal(expected, source);
        Assert.True(Cr2ColorMatrixTable.TryGet(tableModel, out RawColorMatrix entry));
        Assert.Equal(entry.ToRowMajor(), matrix.ToRowMajor());
    }

    [Theory]
    [InlineData("Canon EOS 7D Mark II")]
    [InlineData("Canon EOS 5D Mark V")]
    [InlineData("Canon EOS 1D")]
    [InlineData("Nikon D850")]
    [InlineData("")]
    [InlineData(null)]
    public void Resolve_UnknownModel_UsesTheCanonAverage(string exifModel)
    {
        RawColorMatrix matrix = Cr2ColorMatrices.Resolve(exifModel, out Cr2ColorMatrixSource source);

        Assert.Equal(Cr2ColorMatrixSource.CanonAverage, source);
        Assert.Equal(Cr2ColorMatrixTable.CanonAverage.ToRowMajor(), matrix.ToRowMajor());
    }

    [Fact]
    public void CanonAverage_IsTheMeanOfTheWhiteBalancedMatricesAndKeepsTheWhite()
    {
        double[] white = RawColorMath.WhiteXyz(0.3127, 0.3290);
        var meanBalanced = new double[9];
        var meanNeutral = new double[3];
        foreach (string model in Cr2ColorMatrixTable.Models)
        {
            Assert.True(Cr2ColorMatrixTable.TryGet(model, out RawColorMatrix entry));
            double[] m = entry.ToRowMajor();
            double[] neutral = RawColorMath.Transform(RawColorMath.Invert(m), white);
            double[] balanced = RawColorMath.Multiply(m, RawColorMath.Diagonal(neutral));
            for (int i = 0; i < 9; i++)
            {
                meanBalanced[i] += balanced[i] / 14;
            }

            for (int i = 0; i < 3; i++)
            {
                meanNeutral[i] += neutral[i] / 14;
            }
        }

        double[] average = Cr2ColorMatrixTable.CanonAverage.ToRowMajor();
        double[] averageNeutral = RawColorMath.Transform(RawColorMath.Invert(average), white);
        double[] averageBalanced = RawColorMath.Multiply(average, RawColorMath.Diagonal(averageNeutral));

        for (int i = 0; i < 9; i++)
        {
            Assert.Equal(meanBalanced[i], averageBalanced[i], 1e-4);
        }

        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(meanNeutral[i], averageNeutral[i], 1e-4);
            Assert.Equal(white[i], averageBalanced[3 * i] + averageBalanced[(3 * i) + 1] + averageBalanced[(3 * i) + 2], 1e-4);
        }
    }

    [Fact]
    public void Siblings_BorrowFromTheTableAndCiteAPage()
    {
        Assert.NotEmpty(Cr2ColorMatrices.SiblingList);
        foreach ((string model, string sibling, string source) in Cr2ColorMatrices.SiblingList)
        {
            Assert.True(Cr2ColorMatrixTable.TryGet(sibling, out _), $"{model} borrows from {sibling}, which has no table entry.");
            Assert.False(Cr2ColorMatrixTable.TryGet(model, out _), $"{model} has its own entry and needs no sibling.");
            Assert.False(string.IsNullOrWhiteSpace(source));
        }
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
        Assert.True(Cr2ColorMatrixTable.TryGet("EOS 5D Mark IV", out RawColorMatrix entry));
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

        Cr2ColorMatrices.Resolve(model, out Cr2ColorMatrixSource source);

        Assert.Equal(SampleSources.GetValueOrDefault(id, Cr2ColorMatrixSource.CanonAverage), source);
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

    private static (double Mean, double Max) MeasureFit(string model)
    {
        Assert.True(Cr2ColorMatrixTable.TryGet(model, out RawColorMatrix matrix));
        double[] m = matrix.ToRowMajor();
        double[] white = Patches.RootElement.GetProperty("white").EnumerateArray().Select(e => e.GetDouble()).ToArray();
        JsonElement.ArrayEnumerator xyz = Patches.RootElement.GetProperty("xyz").EnumerateArray();
        JsonElement.ArrayEnumerator rgb = Patches.RootElement.GetProperty("cameras").GetProperty(model).GetProperty("rgb").EnumerateArray();

        var errors = new List<double>();
        while (xyz.MoveNext() && rgb.MoveNext())
        {
            double[] target = xyz.Current.EnumerateArray().Select(e => e.GetDouble()).ToArray();
            double[] camera = rgb.Current.EnumerateArray().Select(e => e.GetDouble()).ToArray();
            (double l1, double a1, double b1) = Lab(target, white);
            (double l2, double a2, double b2) = Lab(RawColorMath.Transform(m, camera), white);
            errors.Add(DeltaE2000.Between(l1, a1, b1, l2, a2, b2));
        }

        Assert.Equal(190, errors.Count);
        return (errors.Average(), errors.Max());
    }

    private static (double L, double A, double B) Lab(double[] xyz, double[] white)
    {
        static double F(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : (((24389.0 / 27) * t) + 16) / 116;

        double fx = F(xyz[0] / white[0]);
        double fy = F(xyz[1] / white[1]);
        double fz = F(xyz[2] / white[2]);
        return ((116 * fy) - 16, 500 * (fx - fy), 200 * (fy - fz));
    }
}
