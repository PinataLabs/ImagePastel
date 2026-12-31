// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Canon;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Cr2;
using PinataLabs.ImagePastel.Tests.Formats.Raw;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Canon;

/// <summary>
/// Checks the fitted colour matrices of both Canon raw formats against the training patches that
/// <c>build/cr2-colour-matrices.py</c> committed.
/// </summary>
[Trait("Format", "Cr2")]
[Trait("Format", "Cr3")]
public class CanonColorMatrixTests
{
    // The limits this slice records for the fit. The largest mean is the PowerShot S90 at 1.94 and the largest
    // single patch is also the S90's at 6.75; the DSLRs have means near 1 and maxima below 5.
    private const double MeanLimit = 2.5;

    private const double MaxLimit = 8;

    private static readonly Dictionary<string, JsonDocument> Patches = Load("training-patches.json");

    private static readonly Dictionary<string, JsonDocument> Reports = Load("fit-report.json");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> Models
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (string format in new[] { "Cr2", "Cr3" })
            {
                foreach (string model in Get(format).Models)
                {
                    data.Add(format, model);
                }
            }

            return data;
        }
    }

    [Theory]
    [InlineData("Cr2", 14)]
    [InlineData("Cr3", 8)]
    public void Table_HoldsTheModelsOfTheTrainingPatchesAndTheReport(string format, int count)
    {
        string[] models = Get(format).Models.OrderBy(m => m).ToArray();

        Assert.Equal(count, models.Length);
        Assert.Equal(models, Patches[format].RootElement.GetProperty("cameras").EnumerateObject().Select(p => p.Name).OrderBy(m => m).ToArray());
        Assert.Equal(models, Reports[format].RootElement.EnumerateObject().Select(p => p.Name).OrderBy(m => m).ToArray());
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void Fit_ReproducesTheTrainingPatches(string format, string model)
    {
        (double mean, double max) = MeasureFit(format, model);

        JsonElement reported = Reports[format].RootElement.GetProperty(model);
        Assert.True(mean <= MeanLimit, $"{model}: mean ΔE2000 {mean:F2} is above {MeanLimit}.");
        Assert.True(max <= MaxLimit, $"{model}: max ΔE2000 {max:F2} is above {MaxLimit}.");
        Assert.Equal(reported.GetProperty("mean").GetDouble(), mean, 0.01);
        Assert.Equal(reported.GetProperty("max").GetDouble(), max, 0.01);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void Develop_D65Neutral_IsWhiteWithAsShotAndWithDaylightWhiteBalance(string format, string model)
    {
        JsonElement response = Patches[format].RootElement.GetProperty("cameras").GetProperty(model).GetProperty("response");
        double[] neutral = response.EnumerateArray().Select(e => e.GetDouble()).ToArray();
        Assert.True(Get(format).TryGet(model, out RawColorMatrix matrix));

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
    [InlineData("Cr2", 14)]
    [InlineData("Cr3", 8)]
    public void Average_IsTheMeanOfTheFormatsWhiteBalancedMatricesAndKeepsTheWhite(string format, int count)
    {
        double[] white = RawColorMath.WhiteXyz(0.3127, 0.3290);
        var meanBalanced = new double[9];
        var meanNeutral = new double[3];
        foreach (string model in Get(format).Models)
        {
            Assert.True(Get(format).TryGet(model, out RawColorMatrix entry));
            double[] m = entry.ToRowMajor();
            double[] neutral = RawColorMath.Transform(RawColorMath.Invert(m), white);
            double[] balanced = RawColorMath.Multiply(m, RawColorMath.Diagonal(neutral));
            for (int i = 0; i < 9; i++)
            {
                meanBalanced[i] += balanced[i] / count;
            }

            for (int i = 0; i < 3; i++)
            {
                meanNeutral[i] += neutral[i] / count;
            }
        }

        double[] average = Get(format).Average.ToRowMajor();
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

    [Theory]
    [InlineData("Cr2")]
    [InlineData("Cr3")]
    public void Siblings_BorrowFromTheTableAndCiteAPage(string format)
    {
        Assert.NotEmpty(Get(format).SiblingList);
        foreach ((string model, string sibling, string source) in Get(format).SiblingList)
        {
            Assert.True(Get(format).TryGet(sibling, out _), $"{model} borrows from {sibling}, which has no table entry.");
            Assert.False(Get(format).TryGet(model, out _), $"{model} has its own entry and needs no sibling.");
            Assert.False(string.IsNullOrWhiteSpace(source));
        }
    }

    private static CanonColorMatrices Get(string format) => format == "Cr2" ? CanonColorMatrices.Cr2 : CanonColorMatrices.Cr3;

    private static Dictionary<string, JsonDocument> Load(string fileName) => new[] { "Cr2", "Cr3" }.ToDictionary(
        format => format,
        format => JsonDocument.Parse(File.ReadAllText(Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, format, "ColourMatrices", fileName))));

    private static (double Mean, double Max) MeasureFit(string format, string model)
    {
        Assert.True(Get(format).TryGet(model, out RawColorMatrix matrix));
        double[] m = matrix.ToRowMajor();
        double[] white = Patches[format].RootElement.GetProperty("white").EnumerateArray().Select(e => e.GetDouble()).ToArray();
        JsonElement.ArrayEnumerator xyz = Patches[format].RootElement.GetProperty("xyz").EnumerateArray();
        JsonElement.ArrayEnumerator rgb = Patches[format].RootElement.GetProperty("cameras").GetProperty(model).GetProperty("rgb").EnumerateArray();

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
