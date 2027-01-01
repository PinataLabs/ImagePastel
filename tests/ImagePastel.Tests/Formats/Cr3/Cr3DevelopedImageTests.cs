// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Cr2;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

/// <summary>
/// Compares developed images with Magick.NET's development of the same file, and with means recorded from our own
/// output.
/// </summary>
[Trait("Format", "Cr3")]
public class Cr3DevelopedImageTests
{
    private const string RegenerateVariable = "CR3_REGENERATE_MEANS";

    // LibRaw has no color matrix and no black level for this model, so its colors are no reference.
    private const string IdWithoutReferenceColors = "powershot-v1-craw";

    private const int MeanColumns = 12;

    private const int MaxMeanDifference = SnapshotComparer.DefaultMaxSampleDifference;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static string MeansPath => Path.Combine(Cr3Corpus.DirectoryPath, "developed-means.json");

    public static TheoryData<string> CommittedIds => Cr3Corpus.Ids(Cr3Tier.Committed);

    public static TheoryData<string> FetchedIds => Cr3Corpus.Ids(Cr3Tier.Fetched);

    [Theory]
    [MemberData(nameof(CommittedIds))]
    public Task Developed_CommittedSample_IsCloseToMagickAndToItsMeans(string id) => AssertDevelopsAsync(id);

    [Theory]
    [MemberData(nameof(FetchedIds))]
    public Task Developed_FetchedSample_IsCloseToMagickAndToItsMeans(string id) => AssertDevelopsAsync(id);

    // When this fails, Magick.NET has learned the model, and its colors can be compared as those of the others are.
    [Fact]
    public async Task Magick_ModelWithoutReferenceColors_IgnoresTheOutputColor()
    {
        string path = await Cr3Corpus.GetFileAsync(Cr3Corpus.Get(IdWithoutReferenceColors), CancellationToken);

        RgbRaster camera = MagickCr2Reference.Decode(path, Cr2Development.Pinned with { OutputColor = LibRawOutputColor.Raw });

        Assert.Equal(camera.Samples, MagickCr2Reference.Decode(path, Cr2Development.Pinned).Samples);
    }

    [Fact]
    public async Task CloseToMagick_CameraRgbOutput_IsNot()
    {
        Cr3Sample sample = Cr3Corpus.Get("eos-r6-raw");
        string path = await Cr3Corpus.GetFileAsync(sample, CancellationToken);
        using Image<Rgb48> image = Develop(path, new RawDevelopmentOptions { OutputColorSpace = RawOutputColorSpace.CameraRgb });
        (RgbRaster ours, RgbRaster reference) = CropToCommonArea(sample, path, image);

        Assert.False(DeltaEResult.Compare(reference, ours).IsWithin());
    }

    private static async Task AssertDevelopsAsync(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);
        string path = await Cr3Corpus.GetFileAsync(sample, CancellationToken);
        using Image<Rgb48> image = Develop(path, new RawDevelopmentOptions());
        AssertMatchesMeans(id, RgbRaster.FromImage(image));

        (RgbRaster ours, RgbRaster reference) = CropToCommonArea(sample, path, image);
        DeltaEResult result = DeltaEResult.Compare(reference, ours);
        TestContext.Current.TestOutputHelper.WriteLine($"{id}: {result}");
        Assert.True(result.IsWithin() || id == IdWithoutReferenceColors, $"{id}: {result}");

        // The colours are close over 8x8 blocks even when the images are one pixel apart, so the crop is checked too.
        const int Window = 256;
        var centre = new Point((ours.Width - Window) / 2, (ours.Height - Window) / 2);
        RgbRaster part = ours.Crop(centre, Window, Window);
        double MeanAt(int dx, int dy)
            => DeltaEResult.Compare(reference.Crop(new Point(centre.X + dx, centre.Y + dy), Window, Window), part, downscale: 1).Mean;

        double aligned = MeanAt(0, 0);
        Assert.All(
            new[] { (-1, 0), (1, 0), (0, -1), (0, 1) },
            shift => Assert.True(aligned < MeanAt(shift.Item1, shift.Item2), $"{id}: a shift of {shift} fits better than none."));
    }

    private static void AssertMatchesMeans(string id, RgbRaster image)
    {
        ushort[] actual = image.BoxDownscaleWholeBlocks(image.Width / MeanColumns).Samples;
        SortedDictionary<string, ushort[]> all = JsonSerializer.Deserialize<SortedDictionary<string, ushort[]>>(File.ReadAllText(MeansPath));
        if (Environment.GetEnvironmentVariable(RegenerateVariable) == "1")
        {
            // New means pass whatever the output is, so CI would test nothing.
            Assert.False(
                string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase),
                $"{RegenerateVariable}=1 must not be set in CI.");
            all[id] = actual;
            File.WriteAllText(
                MeansPath,
                "{\n" + string.Join(",\n", all.Select(e => $"  \"{e.Key}\": [{string.Join(", ", e.Value)}]")) + "\n}\n");
            return;
        }

        ushort[] expected = all[id];
        Assert.Equal(expected.Length, actual.Length);
        Assert.InRange(expected.Zip(actual, (e, a) => Math.Abs(e - a)).Max(), 0, MaxMeanDifference);
    }

    private static Image<Rgb48> Develop(string path, RawDevelopmentOptions development)
    {
        using FileStream stream = File.OpenRead(path);
        return new Cr3Decoder { Development = development }.Decode<Rgb48>(Configuration.Default, stream, CancellationToken);
    }

    // LibRaw's image starts further out than the camera's active area, and of the EOS R5 and R6 it is one pixel
    // smaller.
    private static (RgbRaster Ours, RgbRaster Reference) CropToCommonArea(Cr3Sample sample, string path, Image<Rgb48> image)
    {
        Cr3LibRawDevelopment development = Cr3Corpus.LoadExpected(sample).LibRawDevelopment;
        RgbRaster magick = MagickCr2Reference.DecodePinned(path, development.AutoMaximumScale);
        Rectangle active = image.Metadata.GetCr3Metadata().ActiveArea;
        var corner = new Point(active.X - development.Area.Left, active.Y - development.Area.Top);
        int width = Math.Min(image.Width, magick.Width - corner.X);
        int height = Math.Min(image.Height, magick.Height - corner.Y);
        Assert.InRange(image.Width - width, 0, 1);
        Assert.InRange(image.Height - height, 0, 1);
        return (RgbRaster.FromImage(image).Crop(new Point(0, 0), width, height), magick.Crop(corner, width, height));
    }
}
