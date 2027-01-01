// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Text.Json;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

internal sealed record Cr3Expected(
    string Id,
    Cr3Tools Tools,
    Cr3ActiveArea ActiveArea,
    Cr3Values Values,
    Cr3Boxes Boxes,
    Cr3Mosaic Mosaic,
    Cr3Mosaic SecondMosaic,
    Cr3Mosaic SmallMosaic,
    Cr3LibRawDevelopment LibRawDevelopment,
    Cr3Previews Previews,
    JsonElement Exif);

internal sealed record Cr3Tools(string Exiftool, string Libraw);

internal sealed record Cr3ActiveArea(int Left, int Top, int Width, int Height);

internal sealed record Cr3Values(
    string Make,
    string Model,
    int Orientation,
    string DateTimeOriginal,
    double ExposureTime,
    double FNumber,
    int Iso,
    double FocalLength,
    Cr3SensorInfo SensorInfo,
    int ColorDataVersion,
    IReadOnlyList<int> AsShotRggb,
    IReadOnlyList<int> BlackLevels,
    int NormalWhiteLevel,
    int SpecularWhiteLevel);

/// <summary>
/// The borders are inclusive.
/// </summary>
internal sealed record Cr3SensorInfo(int Width, int Height, int Left, int Top, int Right, int Bottom);

internal sealed record Cr3Boxes(
    string MajorBrand,
    string CompressorVersion,
    IReadOnlyList<Cr3Track> Tracks,
    Cr3Hashed Xmp,
    IReadOnlyDictionary<string, int> CmtLengths,
    IReadOnlyList<Cr3CtmdRecord> Ctmd);

internal sealed record Cr3Track(
    string Handler,
    string Entry,
    string Codec,
    long SampleOffset,
    int SampleLength,
    int? Width,
    int? Height,
    Cr3Cmp1 Cmp1,
    Cr3Iad1 Iad1);

internal sealed record Cr3Cmp1(
    int Version,
    int Width,
    int Height,
    int TileWidth,
    int TileHeight,
    int TileColumns,
    int TileRows,
    int BitsPerSample,
    int Planes,
    string CfaLayout,
    int EncodingType,
    int WaveletLevels);

internal sealed record Cr3Iad1(int Width, int Height, Cr3Rect Crop, Cr3Rect LeftOpticalBlack, Cr3Rect TopOpticalBlack, Cr3Rect ActiveArea);

internal sealed record Cr3Rect(int Left, int Top, int Right, int Bottom);

internal sealed record Cr3Hashed(int Length, string Sha256);

/// <summary>
/// <c>Tags</c> is set for the record types that hold TIFF blocks: 7, 8 and 9.
/// </summary>
internal sealed record Cr3CtmdRecord(int Type, int Length, IReadOnlyList<string> Tags);

/// <summary>
/// A mosaic that LibRaw's <c>unprocessed_raw</c> writes: the whole sensor, or the second full-size image of a Dual Pixel
/// C-RAW file, or the small raw image of another C-RAW file. <c>Sha256</c> is of the samples as 16-bit little-endian values.
/// </summary>
internal sealed record Cr3Mosaic(int Width, int Height, int Minimum, int Maximum, string Sha256);

/// <summary>
/// The area of LibRaw's developed image in the sensor, and the factor by which LibRaw brightens the image to its
/// highest sample. It is null for a C-RAW file.
/// </summary>
internal sealed record Cr3LibRawDevelopment(Cr3ActiveArea Area, double AutoMaximumScale);

internal sealed record Cr3Previews(Cr3Preview FullSize, Cr3Preview Preview, Cr3Preview Thumbnail);

internal sealed record Cr3Preview(string Codec, int Width, int Height, int Length, string Sha256, Cr3Extraction Exiftool);

internal sealed record Cr3Extraction(string Tag, int Length, string Sha256);
