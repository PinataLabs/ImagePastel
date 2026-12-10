// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>One sample of <c>tests/Images/Input/Cr2/source.json</c>.</summary>
internal sealed record Cr2Sample(
    string Id,
    string FileName,
    string Camera,
    Cr2Variant Variant,
    Cr2Tier Tier,
    string Url,
    int CatalogueId,
    string Sha256,
    string Licence,
    string Author,
    Cr2Header Header,
    string Notes)
{
    /// <summary>
    /// Gets the name of the file in the fetch cache. It carries the sha256, because the fetcher never
    /// re-hashes a cached file: a re-pinned sample must get a new name.
    /// </summary>
    public string CacheFileName => $"{this.Id}.{this.Sha256[..12]}.cr2";
}

internal enum Cr2Kind
{
    Raw,
    SRaw,
    MRaw,
}

/// <summary>Where a sample lives: in the repository under Git LFS, or fetched by sha256 into the cache.</summary>
internal enum Cr2Tier
{
    Committed,
    Fetched,
}

internal sealed record Cr2Variant(Cr2Kind Kind, bool Dpr);

/// <summary>
/// What a sample's raw IFD and lossless JPEG frame header say, read by <c>build/cr2-corpus.py</c>, which
/// fails when a sample no longer matches. <c>Slices</c> is the <c>0xC640</c> tag (slice count minus one,
/// first width, last width), or null when the tag is absent.
/// </summary>
internal sealed record Cr2Header(
    IReadOnlyList<int> Slices,
    int Components,
    int Bits,
    IReadOnlyList<int> Sampling,
    int SamplesPerLine,
    int Lines,
    int LosslessImages);
