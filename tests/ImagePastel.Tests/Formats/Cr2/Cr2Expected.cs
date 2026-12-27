// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Text.Json;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// The mosaic is null for sRAW and mRAW files, which <c>unprocessed_raw</c> refuses;
/// <c>MosaicSkippedReason</c> then holds its message, and <c>ImageArea</c> the area LibRaw develops, which
/// is the mosaic's active area for the other files.
/// </summary>
internal sealed record Cr2Expected(
    string Id,
    Cr2Tools Tools,
    Cr2Mosaic Mosaic,
    string MosaicSkippedReason,
    Cr2ActiveArea ImageArea,
    double AutoMaximumScale,
    string PreviewSha256,
    JsonElement Exif)
{
    /// <summary>
    /// Gets the area of the sensor that LibRaw develops.
    /// </summary>
    public Cr2ActiveArea DevelopedArea => this.Mosaic?.ActiveArea ?? this.ImageArea;
}

internal sealed record Cr2Tools(string Libraw, string Exiftool);

internal sealed record Cr2ActiveArea(int Left, int Top, int Width, int Height);

internal sealed record Cr2Spot(int X, int Y, int Value);

/// <summary>
/// The whole-sensor Bayer mosaic that LibRaw's <c>unprocessed_raw</c> writes: black not subtracted, not
/// cropped.
/// </summary>
internal sealed record Cr2Mosaic(
    int Width,
    int Height,
    Cr2ActiveArea ActiveArea,
    int Minimum,
    int Maximum,
    string Sha256,
    IReadOnlyList<Cr2Spot> Spots);
