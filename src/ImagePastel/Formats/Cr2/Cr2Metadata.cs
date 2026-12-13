// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Numerics;
using PinataLabs.ImagePastel.Formats.Raw;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// What a CR2 file says about its raw image. The decoder fills it whether or not it ignores the Exif and
/// XMP profiles. Only <see cref="BlackLevels"/> and <see cref="WhiteLevel"/> can be null: they need the raw
/// mosaic, which <c>Identify</c> and the embedded preview target do not read.
/// </summary>
internal sealed class Cr2Metadata : IDeepCloneable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Cr2Metadata"/> class.
    /// </summary>
    public Cr2Metadata()
    {
    }

    private Cr2Metadata(Cr2Metadata other)
    {
        this.RawKind = other.RawKind;
        this.SensorSize = other.SensorSize;
        this.ActiveArea = other.ActiveArea;
        this.CfaPattern = other.CfaPattern;
        this.BlackLevels = other.BlackLevels;
        this.WhiteLevel = other.WhiteLevel;
        this.BitsPerSample = other.BitsPerSample;
        this.AsShotWhiteBalance = other.AsShotWhiteBalance;
        this.WhiteBalanceSource = other.WhiteBalanceSource;
        this.ColorMatrixSource = other.ColorMatrixSource;
    }

    /// <summary>
    /// Gets or sets the kind of raw image.
    /// </summary>
    public Cr2RawKind RawKind { get; set; }

    /// <summary>
    /// Gets or sets the size of the whole sensor, masked borders included.
    /// </summary>
    public Size SensorSize { get; set; }

    /// <summary>
    /// Gets or sets the active area: the photosites that form the camera's own image.
    /// </summary>
    public Rectangle ActiveArea { get; set; }

    /// <summary>
    /// Gets or sets the CFA pattern, named from the top-left photosite of <see cref="ActiveArea"/>.
    /// </summary>
    public CfaPattern CfaPattern { get; set; }

    /// <summary>
    /// Gets or sets the black level at each place of the 2x2 CFA block, in raw counts: X is the top left,
    /// Y the top right, Z the bottom left and W the bottom right. The decoder measures it on the masked
    /// photosites of the raw mosaic, so it is null when the decoder did not read the mosaic: after
    /// <c>Identify</c>, and with the embedded preview target.
    /// </summary>
    public Vector4? BlackLevels { get; set; }

    /// <summary>
    /// Gets or sets the white level, in raw counts. The file names none, so the decoder measures the level
    /// at which the sensor clips from the active area's samples of the raw mosaic, and falls back to the
    /// largest value the lossless JPEG's precision allows when no CFA place shows clipping. It is null
    /// when the decoder did not read the mosaic: after <c>Identify</c>, and with the embedded preview
    /// target.
    /// </summary>
    public int? WhiteLevel { get; set; }

    /// <summary>
    /// Gets or sets the bits per sample of the raw image.
    /// </summary>
    public int BitsPerSample { get; set; }

    /// <summary>
    /// Gets or sets the as-shot white balance as red, green and blue multipliers, with green as 1. It is
    /// all 1 when <see cref="WhiteBalanceSource"/> is <see cref="Cr2WhiteBalanceSource.Fallback"/>.
    /// </summary>
    public Vector3 AsShotWhiteBalance { get; set; } = Vector3.One;

    /// <summary>
    /// Gets or sets where <see cref="AsShotWhiteBalance"/> comes from.
    /// </summary>
    public Cr2WhiteBalanceSource WhiteBalanceSource { get; set; } = Cr2WhiteBalanceSource.Fallback;

    /// <summary>
    /// Gets or sets which colour matrix development used.
    /// </summary>
    public Cr2ColorMatrixSource ColorMatrixSource { get; set; }

    /// <inheritdoc/>
    public IDeepCloneable DeepClone() => new Cr2Metadata(this);
}
