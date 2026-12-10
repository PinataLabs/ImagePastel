// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// The CR2 sample corpus: every sample listed in <c>source.json</c>, committed or fetched, and the
/// expected values <c>build/cr2-corpus.py</c> wrote for it.
/// </summary>
internal static class Cr2Corpus
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private static readonly Lazy<IReadOnlyList<Cr2Sample>> SamplesLazy = new(() => Load(Path.Combine(DirectoryPath, "source.json")));

    public static string DirectoryPath => Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, "Cr2");

    public static string ExpectedDirectoryPath => Path.Combine(DirectoryPath, "Expected");

    public static IReadOnlyList<Cr2Sample> Samples => SamplesLazy.Value;

    public static TheoryData<string> Ids(Cr2Tier? tier = null) => new(Samples.Where(s => tier is null || s.Tier == tier).Select(s => s.Id));

    public static Cr2Sample Get(string id) => Samples.Single(s => s.Id == id);

    public static IReadOnlyList<Cr2Sample> Load(string path) =>
        JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path), Json).Samples;

    public static Cr2Expected LoadExpected(Cr2Sample sample) =>
        JsonSerializer.Deserialize<Cr2Expected>(File.ReadAllText(Path.Combine(ExpectedDirectoryPath, sample.Id + ".json")), Json);

    /// <summary>Gets the path a committed sample is read from.</summary>
    public static string GetCommittedPath(Cr2Sample sample) => Path.Combine(DirectoryPath, sample.FileName);

    /// <summary>
    /// Gets the sample's file: a committed one where it is, a fetched one from the cache. When a fetched file
    /// is not cached, the test is skipped unless <see cref="Cr2TestData.RequiredVariable"/> is <c>1</c>, in
    /// which case the file is downloaded, and a failed or mismatching download fails the test.
    /// </summary>
    public static Task<string> GetFileAsync(Cr2Sample sample, CancellationToken cancellationToken) =>
        GetFileAsync(sample, Cr2TestData.CacheDirectory, Cr2TestData.RequiredVariable, cancellationToken);

    public static Task<string> GetFileAsync(Cr2Sample sample, string cacheDirectory, string requiredVariable, CancellationToken cancellationToken) =>
        sample.Tier == Cr2Tier.Committed
            ? Task.FromResult(GetCommittedPath(sample))
            : TestDataDownloads.GetOrDownloadAsync(Path.Combine(cacheDirectory, sample.CacheFileName), sample.Url, sample.Sha256, requiredVariable, cancellationToken);

    private sealed record Manifest(string Source, IReadOnlyList<Cr2Sample> Samples);
}
