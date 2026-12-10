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

internal static class KodakSet
{
    private static readonly Lazy<IReadOnlyList<KodakImage>> ManifestLazy = new(ReadManifest);

    public static IReadOnlyList<KodakImage> Images => ManifestLazy.Value;

    public static string CacheDirectory => Path.Combine(Cr2TestData.CacheDirectory, "kodak");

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
