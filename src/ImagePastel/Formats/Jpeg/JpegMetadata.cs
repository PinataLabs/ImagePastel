// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Jpeg.Components;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;

namespace PinataLabs.ImagePastel.Formats.Jpeg;

/// <summary>
/// Provides Jpeg specific metadata information for the image.
/// </summary>
public class JpegMetadata : IDeepCloneable
{
    /// <summary>
    /// Backing field for <see cref="LuminanceQuality"/>
    /// </summary>
    private int? luminanceQuality;

    /// <summary>
    /// Backing field for <see cref="ChrominanceQuality"/>
    /// </summary>
    private int? chrominanceQuality;

    /// <summary>
    /// Initializes a new instance of the <see cref="JpegMetadata"/> class.
    /// </summary>
    public JpegMetadata()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JpegMetadata"/> class.
    /// </summary>
    /// <param name="other">The metadata to create an instance from.</param>
    private JpegMetadata(JpegMetadata other)
    {
        this.ColorType = other.ColorType;
        this.Lossless = other.Lossless;
        this.Precision = other.Precision;
        this.Predictor = other.Predictor;
        this.EmbeddedIccProfile = other.EmbeddedIccProfile?.DeepClone();

        this.luminanceQuality = other.luminanceQuality;
        this.chrominanceQuality = other.chrominanceQuality;
    }

    /// <summary>
    /// Gets or sets the jpeg luminance quality.
    /// </summary>
    /// <remarks>
    /// This value might not be accurate if it was calculated during jpeg decoding
    /// with non-complient ITU quantization tables.
    /// </remarks>
    internal int LuminanceQuality
    {
        get => this.luminanceQuality ?? Quantization.DefaultQualityFactor;
        set => this.luminanceQuality = value;
    }

    /// <summary>
    /// Gets or sets the jpeg chrominance quality.
    /// </summary>
    /// <remarks>
    /// This value might not be accurate if it was calculated during jpeg decoding
    /// with non-complient ITU quantization tables.
    /// </remarks>
    internal int ChrominanceQuality
    {
        get => this.chrominanceQuality ?? Quantization.DefaultQualityFactor;
        set => this.chrominanceQuality = value;
    }

    /// <summary>
    /// Gets or sets the encoded quality.
    /// </summary>
    /// <remarks>
    /// Note that jpeg image can have different quality for luminance and chrominance components.
    /// This property returns maximum value of luma/chroma qualities.
    /// </remarks>
    public int Quality
    {
        get
        {
            // Jpeg always has a luminance table thus it must have a luminance quality derived from it
            if (!this.luminanceQuality.HasValue)
            {
                return Quantization.DefaultQualityFactor;
            }

            int lumaQuality = this.luminanceQuality.Value;

            // Jpeg might not have a chrominance table - return luminance quality (grayscale images)
            if (!this.chrominanceQuality.HasValue)
            {
                return lumaQuality;
            }

            int chromaQuality = this.chrominanceQuality.Value;

            // Theoretically, luma quality would always be greater or equal to chroma quality
            // But we've already encountered images which can have higher quality of chroma components
            return Math.Max(lumaQuality, chromaQuality);
        }

        set
        {
            this.LuminanceQuality = value;
            this.ChrominanceQuality = value;
        }
    }

    /// <summary>
    /// Gets or sets the color type.
    /// </summary>
    public JpegColorType? ColorType { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the file is a lossless JPEG (ITU T.81 process 14, frame
    /// marker SOF3), which has no DCT and no quantization, so <see cref="Quality"/> does not describe it.
    /// </summary>
    public bool Lossless { get; set; }

    /// <summary>
    /// Gets or sets the sample precision in bits from the frame header: 8 or 12 for a DCT JPEG, 2 to 16
    /// for a lossless one. <see langword="null"/> when the metadata did not come from a decoder.
    /// </summary>
    public int? Precision { get; set; }

    /// <summary>
    /// Gets or sets the predictor (1 to 7, ITU T.81 Table H.1) of the first scan of a lossless JPEG, which is
    /// the scan header's start of spectral selection. <see langword="null"/> for a DCT JPEG.
    /// </summary>
    public int? Predictor { get; set; }

    /// <summary>
    /// Gets or sets the embedded ICC profile, exactly as the file stores it, or <see langword="null"/>
    /// when there is none, it is not a valid profile, or metadata is ignored. It is not always the
    /// pixel profile (<c>ImageMetadata.IccProfile</c>): a CMYK profile describes the file's CMYK or
    /// YCCK samples, not the decoded RGB pixels, so a CMYK image keeps it only here, and a converted
    /// image has the target profile (or none) as its pixel profile.
    /// </summary>
    public IccProfile EmbeddedIccProfile { get; set; }

    /// <inheritdoc/>
    public IDeepCloneable DeepClone() => new JpegMetadata(this);
}
