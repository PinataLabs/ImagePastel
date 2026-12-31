// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Numerics;
using PinataLabs.ImagePastel.Formats.Raw;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// What a CR3 file says about its raw image. The decoder fills it whether or not it ignores the Exif and XMP
/// profiles. Only <see cref="BlackLevels"/> and <see cref="WhiteLevel"/> can be null.
/// </summary>
/// <remarks>
/// The white balance and black levels come from the camera's ColorData, which has several versions. Sample files
/// confirm where the values lie in the versions this reader knows, except version 67.
/// </remarks>
public sealed class Cr3Metadata : IDeepCloneable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Cr3Metadata"/> class.
    /// </summary>
    public Cr3Metadata()
    {
    }

    private Cr3Metadata(Cr3Metadata other) => this.CopyFrom(other);

    /// <summary>
    /// Gets or sets how the raw image is compressed.
    /// </summary>
    public Cr3RawKind RawKind { get; set; }

    /// <summary>
    /// Gets or sets the size of the whole sensor, with the covered border that receives no light.
    /// </summary>
    public Size SensorSize { get; set; }

    /// <summary>
    /// Gets or sets the active area: the photosites that form the camera's own image.
    /// </summary>
    public Rectangle ActiveArea { get; set; }

    /// <summary>
    /// Gets or sets the colour filter pattern, named from the top-left photosite of <see cref="ActiveArea"/>.
    /// </summary>
    public CfaPattern CfaPattern { get; set; }

    /// <summary>
    /// Gets or sets the bits per sample of the raw image.
    /// </summary>
    public int BitsPerSample { get; set; }

    /// <summary>
    /// Gets or sets the as-shot white balance as red, green and blue multipliers, with green as 1. It is all 1
    /// when <see cref="WhiteBalanceSource"/> is <see cref="Cr3WhiteBalanceSource.Fallback"/>.
    /// </summary>
    public Vector3 AsShotWhiteBalance { get; set; } = Vector3.One;

    /// <summary>
    /// Gets or sets where <see cref="AsShotWhiteBalance"/> comes from.
    /// </summary>
    public Cr3WhiteBalanceSource WhiteBalanceSource { get; set; } = Cr3WhiteBalanceSource.Fallback;

    /// <summary>
    /// Gets or sets the black level at each place of the repeating 2x2 block of <see cref="CfaPattern"/>, in raw
    /// counts: X is the top left, Y the top right, Z the bottom left and W the bottom right. When the file
    /// has none that can be read, the decoder measures them on the sensor's covered border. That needs the raw image
    /// data, so they are then null after <c>Identify</c> and with the embedded preview target. The file does not
    /// name the channel of each of its four levels. The places of red and of the green in the blue rows are
    /// supported by sample files; the green in the red rows and blue could be the other way round.
    /// </summary>
    public Vector4? BlackLevels { get; set; }

    /// <summary>
    /// Gets or sets the white level, in raw counts: the value at which the sensor saturates. The decoder measures it
    /// from clipped highlights in the image, and uses the largest value <see cref="BitsPerSample"/> allows when the
    /// image has none. Development makes this level white, so an image with clipped highlights can come out brighter
    /// than one without from the same camera. It is null when the decoder did not read the raw image data: after
    /// <c>Identify</c>, and with the embedded preview target. The levels that the file records are not used, because
    /// photos have samples above them.
    /// </summary>
    public int? WhiteLevel { get; set; }

    /// <summary>
    /// Gets or sets which colour matrix converts the camera's colours for the developed image. <c>Identify</c> with
    /// <see cref="Cr3DecodeTarget.Developed"/> reports the matrix for the camera. It is
    /// <see cref="Cr3ColorMatrixSource.None"/> with the embedded preview target, and when the output colour space is
    /// <see cref="Formats.Raw.RawOutputColorSpace.CameraRgb"/>.
    /// </summary>
    public Cr3ColorMatrixSource ColorMatrixSource { get; set; }

    /// <inheritdoc/>
    public IDeepCloneable DeepClone() => new Cr3Metadata(this);

    internal void CopyFrom(Cr3Metadata other)
    {
        this.RawKind = other.RawKind;
        this.SensorSize = other.SensorSize;
        this.ActiveArea = other.ActiveArea;
        this.CfaPattern = other.CfaPattern;
        this.BitsPerSample = other.BitsPerSample;
        this.AsShotWhiteBalance = other.AsShotWhiteBalance;
        this.WhiteBalanceSource = other.WhiteBalanceSource;
        this.BlackLevels = other.BlackLevels;
        this.WhiteLevel = other.WhiteLevel;
        this.ColorMatrixSource = other.ColorMatrixSource;
    }
}
