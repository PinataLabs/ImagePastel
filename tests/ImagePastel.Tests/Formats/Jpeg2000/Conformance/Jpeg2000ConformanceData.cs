// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Tests.Formats.Jxl.Conformance;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000.Conformance;

/// <summary>
/// Resolves the JPEG 2000 conformance files (ITU-T T.803 | ISO/IEC 15444-4) from openjpeg-data, which are not
/// committed: their licence allows use for conformance testing only. <c>source.json</c>, which <c>pin.py</c>
/// writes, pins the commit and each file's sha256. Files are cached in the gitignored
/// <c>tests/Images/External/Jpeg2000/.cache</c>, under their sha256, with the upstream COPYRIGHT notice beside
/// them. A test that needs a missing file is skipped, unless <c>JPEG2000_CONFORMANCE=1</c> is set: then the file
/// is downloaded, and a failed download fails the test.
/// </summary>
internal static class Jpeg2000ConformanceData
{
    public const string RequiredVariable = "JPEG2000_CONFORMANCE";

    private const string Copyright = "input/conformance/COPYRIGHT";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    private static readonly Lazy<Source> Pinned = new(Load);

    public static bool IsRequired => Environment.GetEnvironmentVariable(RequiredVariable) == "1";

    public static string SourceDirectory => Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, "Jpeg2000", "Conformance");

    public static string CacheDirectory => Path.Combine(TestEnvironment.SolutionDirectoryFullPath, "tests", "Images", "External", "Jpeg2000", ".cache");

    /// <summary>Gets the cached path of an input, such as <c>p0_01.j2k</c>, downloading it if needed.</summary>
    public static Task<string> GetInputAsync(string name, CancellationToken cancellationToken)
        => GetAsync("input/conformance/" + name, cancellationToken);

    /// <summary>Gets the cached path of a reference, such as <c>c1p0_01_0.pgx</c>, downloading it if needed.</summary>
    public static Task<string> GetBaselineAsync(string name, CancellationToken cancellationToken)
        => GetAsync("baseline/conformance/" + name, cancellationToken);

    private static async Task<string> GetAsync(string path, CancellationToken cancellationToken)
    {
        Source source = Pinned.Value;
        if (!source.Files.TryGetValue(path, out string sha256))
        {
            throw new ArgumentException($"source.json does not pin '{path}'. Rerun pin.py.", nameof(path));
        }

        string cached = Path.Combine(CacheDirectory, sha256, Path.GetFileName(path));
        if (File.Exists(cached))
        {
            return cached;
        }

        if (!IsRequired)
        {
            Assert.Skip($"Conformance file {path} is not cached. Set {RequiredVariable}=1 to download it.");
        }

        // The licence requires its notice to travel with every copy.
        if (path != Copyright)
        {
            await GetAsync(Copyright, cancellationToken);
        }

        string url = source.FileUrl.Replace("{commit}", source.Commit).Replace("{path}", path);
        return await JxlConformanceData.DownloadAsync(cached, sha256, url, (file, token) => FetchAsync(url, file, token), cancellationToken);
    }

    private static async Task FetchAsync(string url, Stream file, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await response.Content.CopyToAsync(file, cancellationToken);
    }

    private static Source Load()
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(SourceDirectory, "source.json")));
        JsonElement root = json.RootElement;
        Dictionary<string, string> files = [];
        foreach (JsonProperty file in root.GetProperty("files").EnumerateObject())
        {
            files.Add(file.Name, file.Value.GetString());
        }

        return new Source(root.GetProperty("commit").GetString(), root.GetProperty("fileUrl").GetString(), files);
    }

    private sealed record Source(string Commit, string FileUrl, IReadOnlyDictionary<string, string> Files);
}
