// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Numerics;
using PinataLabs.ImagePastel.Formats.Raw;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// What a CR3 file says about its raw image. <c>Identify</c> and the embedded preview target fill it, whether or
/// not the decoder ignores the Exif and XMP profiles. Only <see cref="BlackLevels"/> can be null.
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
    /// counts: X is the top left, Y the top right, Z the bottom left and W the bottom right. It is null when the
    /// file has none that can be read. The file does not name the channel of each of its four levels. The places
    /// of red and of the green in the blue rows are supported by sample files; the green in the red rows and blue
    /// could be the other way round.
    /// </summary>
    public Vector4? BlackLevels { get; set; }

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
    }
}
