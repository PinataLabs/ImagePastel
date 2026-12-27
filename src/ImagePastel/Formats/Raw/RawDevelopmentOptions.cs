// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Numerics;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// How a raw image is developed into an RGB image.
/// </summary>
public sealed class RawDevelopmentOptions
{
    /// <summary>
    /// The most exposure compensation either way, in stops.
    /// </summary>
    internal const float MaxExposureEv = 16;

    private float exposureEv;

    /// <summary>
    /// Gets or sets the colour space of the developed image. The default is <see cref="RawOutputColorSpace.Srgb"/>.
    /// </summary>
    public RawOutputColorSpace OutputColorSpace { get; set; } = RawOutputColorSpace.Srgb;

    /// <summary>
    /// Gets or sets where the white balance comes from. The default is <see cref="RawWhiteBalance.AsShot"/>.
    /// </summary>
    public RawWhiteBalance WhiteBalance { get; set; } = RawWhiteBalance.AsShot;

    /// <summary>
    /// Gets or sets the white balance multipliers used when <see cref="WhiteBalance"/> is
    /// <see cref="RawWhiteBalance.Custom"/>: X scales red, Y green and Z blue. Only their ratios matter.
    /// The default is null, which is not set.
    /// </summary>
    /// <remarks>
    /// With <see cref="RawWhiteBalance.Custom"/>, decoding throws <see cref="ArgumentException"/> when the value
    /// is null, when a multiplier is not a positive finite number, or when the highest multiplier is more than
    /// 100 times the lowest.
    /// </remarks>
    public Vector3? CustomWhiteBalance { get; set; }

    /// <summary>
    /// Gets or sets the exposure compensation in stops, from -16 to 16: each stop doubles or halves the light
    /// before highlights are handled. The image is never brightened by itself: the default is 0.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below -16, above 16 or not a number.</exception>
    public float ExposureEv
    {
        get => this.exposureEv;
        set
        {
            if (!(Math.Abs(value) <= MaxExposureEv))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, $"The exposure must be within ±{MaxExposureEv} EV.");
            }

            this.exposureEv = value;
        }
    }

    /// <summary>
    /// Gets or sets how highlights are handled. The default is <see cref="RawHighlightMode.Clip"/>.
    /// </summary>
    public RawHighlightMode Highlights { get; set; } = RawHighlightMode.Clip;

    /// <summary>
    /// Gets or sets the trade between quality and speed when the missing colours of each pixel are
    /// reconstructed (demosaicing). The default is <see cref="RawDemosaicQuality.Quality"/>. It has no effect on
    /// a file that stores every colour for each pixel, such as a Canon sRAW or mRAW file.
    /// </summary>
    public RawDemosaicQuality Demosaic { get; set; } = RawDemosaicQuality.Quality;
}
