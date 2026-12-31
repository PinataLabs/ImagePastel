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

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

internal static class Cr3Corpus
{
    public const string RequiredVariable = "CR3_CORPUS";

    private const string CacheDirectoryVariable = "CR3_CORPUS_DIR";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private static readonly Lazy<IReadOnlyList<Cr3Sample>> SamplesLazy = new(() =>
        JsonSerializer.Deserialize<Manifest>(File.ReadAllText(Path.Combine(DirectoryPath, "source.json")), Json).Samples);

    public static string DirectoryPath => Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, "Cr3");

    public static string CacheDirectory =>
        Environment.GetEnvironmentVariable(CacheDirectoryVariable) is { Length: > 0 } directory
            ? directory
            : Path.Combine(TestEnvironment.SolutionDirectoryFullPath, "tests", "Images", "External", "Cr3", ".cache");

    public static IReadOnlyList<Cr3Sample> Samples => SamplesLazy.Value;

    public static TheoryData<string> Ids(Cr3Tier? tier = null) => new(Samples.Where(s => tier is null || s.Tier == tier).Select(s => s.Id));

    public static TheoryData<string> Ids(Cr3Kind kind, Cr3Tier? tier = null) => new(Samples.Where(s => s.Variant.Kind == kind && (tier is null || s.Tier == tier)).Select(s => s.Id));

    public static Cr3Sample Get(string id) => Samples.Single(s => s.Id == id);

    public static Cr3Expected LoadExpected(Cr3Sample sample) =>
        JsonSerializer.Deserialize<Cr3Expected>(File.ReadAllText(Path.Combine(DirectoryPath, "Expected", sample.Id + ".json")), Json);

    public static Task<string> GetFileAsync(Cr3Sample sample, CancellationToken cancellationToken) =>
        sample.Tier == Cr3Tier.Committed
            ? Task.FromResult(Path.Combine(DirectoryPath, sample.FileName))
            : TestDataDownloads.GetOrDownloadAsync(CacheDirectory, sample.FileName, sample.Url, sample.Sha256, RequiredVariable, cancellationToken);

    private sealed record Manifest(string Source, IReadOnlyList<Cr3Sample> Samples);
}
