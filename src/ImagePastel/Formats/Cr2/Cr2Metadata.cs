// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Numerics;
using PinataLabs.ImagePastel.Formats.Raw;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// What a CR2 file says about its raw image. The decoder fills it whether or not it ignores the Exif and
/// XMP profiles. Only <see cref="BlackLevels"/> and <see cref="WhiteLevel"/> can be null: they are measured
/// on the raw image data, which <c>Identify</c> and <see cref="Cr2DecodeTarget.EmbeddedPreview"/> do not read.
/// </summary>
public sealed class Cr2Metadata : IDeepCloneable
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
    /// Gets or sets the size of the whole sensor, with the covered border that receives no light.
    /// </summary>
    public Size SensorSize { get; set; }

    /// <summary>
    /// Gets or sets the active area: the photosites that form the camera's own image.
    /// </summary>
    public Rectangle ActiveArea { get; set; }

    /// <summary>
    /// Gets or sets the colour filter pattern of the sensor, named from the top-left photosite of
    /// <see cref="ActiveArea"/>. An sRAW or mRAW file stores every colour for every pixel, so the pattern
    /// says nothing about its image.
    /// </summary>
    public CfaPattern CfaPattern { get; set; }

    /// <summary>
    /// Gets or sets the black level at each place of the repeating 2x2 block of <see cref="CfaPattern"/>, in raw
    /// counts: X is the top left, Y the top right, Z the bottom left and W the bottom right. The decoder measures
    /// it on the sensor's covered border, so it is null when the decoder did not read the raw image data: after
    /// <c>Identify</c>, and with the embedded preview target. An sRAW or mRAW file has no covered border: all
    /// four values are the luminance value of black, which the file's layout fixes (512 for the layout
    /// of the EOS 40D, and 0 for every other).
    /// </summary>
    public Vector4? BlackLevels { get; set; }

    /// <summary>
    /// Gets or sets the white level, in raw counts: the value at which the sensor saturates. The file does not
    /// record it, so the decoder measures it from clipped highlights in the image, and uses the largest value
    /// <see cref="BitsPerSample"/> allows when the image has none. Development makes this level white,
    /// so an image with clipped highlights can come out brighter than one without from the same camera. It is null
    /// when the decoder did not read the raw image data: after <c>Identify</c>, and with the embedded preview target.
    /// For an sRAW or mRAW file it is the luminance value at which the camera clipped the highlights. When the
    /// image shows none, it is a fixed value for the camera's file layout, from 12930 to 14860.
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
    /// Gets or sets which colour matrix converts the camera's colours for the developed image. <c>Identify</c>
    /// with <see cref="Cr2DecodeTarget.Developed"/> reports the matrix for the camera. It is
    /// <see cref="Cr2ColorMatrixSource.None"/> with the other targets, and when the output colour space is
    /// <see cref="Formats.Raw.RawOutputColorSpace.CameraRgb"/>.
    /// </summary>
    public Cr2ColorMatrixSource ColorMatrixSource { get; set; }

    /// <inheritdoc/>
    public IDeepCloneable DeepClone() => new Cr2Metadata(this);
}
