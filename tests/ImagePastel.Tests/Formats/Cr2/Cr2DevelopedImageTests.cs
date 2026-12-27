// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// Compares developed images with Magick.NET's development of the same file, and with the committed snapshots
/// of our own output.
/// </summary>
[Trait("Format", "Cr2")]
public class Cr2DevelopedImageTests
{
    private const string BayerSampleId = "eos-40d";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static string SnapshotDirectory => Path.Combine(Cr2Corpus.DirectoryPath, "Snapshots");

    public static TheoryData<string> CommittedIds => BayerIds(Cr2Tier.Committed);

    public static TheoryData<string> FetchedIds => BayerIds(Cr2Tier.Fetched);

    [Theory]
    [MemberData(nameof(CommittedIds))]
    public Task Developed_CommittedSample_IsCloseToMagick(string id) => AssertCloseToMagickAsync(id);

    [Theory]
    [MemberData(nameof(FetchedIds))]
    public Task Developed_FetchedSample_IsCloseToMagick(string id) => AssertCloseToMagickAsync(id);

    [Theory]
    [MemberData(nameof(CommittedIds))]
    public Task Developed_CommittedSample_MatchesSnapshot(string id) => AssertMatchesSnapshotAsync(id);

    [Theory]
    [MemberData(nameof(FetchedIds))]
    public Task Developed_FetchedSample_MatchesSnapshot(string id) => AssertMatchesSnapshotAsync(id);

    [Fact]
    public async Task CloseToMagick_CameraRgbOutput_IsNot()
    {
        var development = new RawDevelopmentOptions { OutputColorSpace = RawOutputColorSpace.CameraRgb };
        (RgbRaster ours, RgbRaster reference) = await DevelopBothAsync(BayerSampleId, development);

        Assert.False(DeltaEResult.Compare(reference, ours).IsWithin());
    }

    // LibRaw's area is larger than the camera's own, so its image is cropped by the difference of the two
    // areas' corners.
    [Theory]
    [MemberData(nameof(CommittedIds))]
    public async Task MagickCrop_AtTheOffsetOfTheActiveAreas_FitsBest(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);
        string path = await Cr2Corpus.GetFileAsync(sample, CancellationToken);
        using Image<Rgb48> image = Develop(path, new RawDevelopmentOptions());
        RgbRaster ours = RgbRaster.FromImage(image);
        RgbRaster magick = DecodeReference(sample, path);
        Point offset = OffsetInMagick(sample, image);

        const int window = 256;
        var centre = new Point((ours.Width - window) / 2, (ours.Height - window) / 2);
        RgbRaster part = Crop(ours, centre, window, window);
        double MeanAt(int dx, int dy)
            => DeltaEResult.Compare(Crop(magick, new Point(centre.X + offset.X + dx, centre.Y + offset.Y + dy), window, window), part, downscale: 1).Mean;

        double aligned = MeanAt(0, 0);
        Assert.All(
            new[] { (-1, 0), (1, 0), (0, -1), (0, 1) },
            shift => Assert.True(aligned < MeanAt(shift.Item1, shift.Item2), $"A shift of {shift} fits better than none."));
    }

    private static async Task AssertCloseToMagickAsync(string id)
    {
        (RgbRaster ours, RgbRaster reference) = await DevelopBothAsync(id, new RawDevelopmentOptions());

        DeltaEResult result = DeltaEResult.Compare(reference, ours);

        TestContext.Current.TestOutputHelper.WriteLine($"{id}: {result}");
        Assert.True(result.IsWithin(), $"{id}: {result}");
    }

    private static async Task AssertMatchesSnapshotAsync(string id)
    {
        string path = await Cr2Corpus.GetFileAsync(Cr2Corpus.Get(id), CancellationToken);
        using Image<Rgb48> image = Develop(path, new RawDevelopmentOptions());

        SnapshotResult result = SnapshotComparer.FromEnvironment(SnapshotDirectory).Compare(id, RgbRaster.FromImage(image));

        Assert.True(result.IsSuccess, result.ToString());
    }

    private static async Task<(RgbRaster Ours, RgbRaster Reference)> DevelopBothAsync(string id, RawDevelopmentOptions development)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);
        string path = await Cr2Corpus.GetFileAsync(sample, CancellationToken);
        using Image<Rgb48> image = Develop(path, development);
        RgbRaster magick = DecodeReference(sample, path);
        RgbRaster reference = Crop(magick, OffsetInMagick(sample, image), image.Width, image.Height);
        return (RgbRaster.FromImage(image), reference);
    }

    private static RgbRaster DecodeReference(Cr2Sample sample, string path)
        => MagickCr2Reference.DecodePinned(path, Cr2Corpus.LoadExpected(sample).AutoMaximumScale.Value);

    private static Image<Rgb48> Develop(string path, RawDevelopmentOptions development)
    {
        using FileStream stream = File.OpenRead(path);
        return new Cr2Decoder { Development = development }.Decode<Rgb48>(Configuration.Default, stream, CancellationToken);
    }

    // Magick.NET's image is LibRaw's active area, not rotated by the Exif orientation.
    private static Point OffsetInMagick(Cr2Sample sample, Image<Rgb48> image)
    {
        Cr2ActiveArea libraw = Cr2Corpus.LoadExpected(sample).Mosaic.ActiveArea;
        Rectangle ours = image.Metadata.GetCr2Metadata().ActiveArea;
        return new Point(ours.X - libraw.Left, ours.Y - libraw.Top);
    }

    private static RgbRaster Crop(RgbRaster source, Point corner, int width, int height)
    {
        Assert.InRange(corner.X, 0, source.Width - width);
        Assert.InRange(corner.Y, 0, source.Height - height);

        var samples = new ushort[width * height * 3];
        for (int y = 0; y < height; y++)
        {
            Array.Copy(source.Samples, (((corner.Y + y) * source.Width) + corner.X) * 3, samples, y * width * 3, width * 3);
        }

        return new RgbRaster(width, height, samples);
    }

    private static TheoryData<string> BayerIds(Cr2Tier tier)
        => new(Cr2Corpus.Samples.Where(s => s.Tier == tier && s.Variant.Kind == Cr2Kind.Raw).Select(s => s.Id));
}
