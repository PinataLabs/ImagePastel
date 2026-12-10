// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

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
    public string CacheFileName => $"{this.Id}.{this.Sha256[..12]}.cr2";
}

internal enum Cr2Kind
{
    Raw,
    SRaw,
    MRaw,
}

internal enum Cr2Tier
{
    Committed,
    Fetched,
}

internal sealed record Cr2Variant(Cr2Kind Kind, bool Dpr);

/// <summary>
/// <c>Slices</c> is the <c>0xC640</c> tag (slice count minus one, first width, last width), or null when
/// the tag is absent.
/// </summary>
internal sealed record Cr2Header(
    IReadOnlyList<int> Slices,
    int Components,
    int Bits,
    IReadOnlyList<int> Sampling,
    int SamplesPerLine,
    int Lines,
    int LosslessImages);
