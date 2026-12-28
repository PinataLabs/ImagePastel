// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

internal sealed record Cr3Sample(
    string Id,
    string FileName,
    string Camera,
    Cr3Variant Variant,
    Cr3Tier Tier,
    string Url,
    int CatalogueId,
    string Sha256,
    string Licence,
    string Author,
    string Notes);

internal enum Cr3Kind
{
    Raw,
    CRaw,
}

internal enum Cr3Tier
{
    Committed,
    Fetched,
}

internal sealed record Cr3Variant(Cr3Kind Kind, bool Dpr, bool HdrPq);
