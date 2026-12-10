// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.TestUtilities;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2.Kodak;

/// <summary>
/// The 24 Kodak PCD0992 images, pinned by sha256 in <c>kodak-manifest.json</c>. They are fetched into the
/// CR2 cache on demand and are the reference RGB for demosaic quality.
/// </summary>
internal static class KodakSet
{
    private static readonly Lazy<IReadOnlyList<KodakImage>> ManifestLazy = new(ReadManifest);

    public static IReadOnlyList<KodakImage> Images => ManifestLazy.Value;

    public static string CacheDirectory => Path.Combine(Cr2TestData.CacheDirectory, "kodak");

    /// <summary>Loads the image, skipping the test when it is not cached and <c>CR2_CORPUS</c> is not <c>1</c>.</summary>
    public static async Task<RgbRaster> LoadAsync(KodakImage image, CancellationToken cancellationToken)
    {
        string path = await TestDataDownloads.GetOrDownloadAsync(
            Path.Combine(CacheDirectory, image.Name + ".png"),
            image.Url,
            image.Sha256,
            Cr2TestData.RequiredVariable,
            cancellationToken);

        using Image<Rgb48> png = Image.Load<Rgb48>(path);
        return RgbRaster.FromImage(png);
    }

    private static IReadOnlyList<KodakImage> ReadManifest()
    {
        string path = Path.Combine(TestEnvironment.SolutionDirectoryFullPath, "tests", "ImagePastel.Tests", "Formats", "Cr2", "Kodak", "kodak-manifest.json");
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        return JsonSerializer.Deserialize<KodakImage[]>(File.ReadAllText(path), options)!;
    }
}
