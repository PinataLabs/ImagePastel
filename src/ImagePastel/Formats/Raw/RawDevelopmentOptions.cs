// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// How a raw image is developed.
/// </summary>
internal sealed class RawDevelopmentOptions
{
    /// <summary>
    /// The most exposure compensation either way, in stops.
    /// </summary>
    public const float MaxExposureEv = 16;

    private float exposureEv;

    /// <summary>
    /// Gets or sets the output colour space. The default is <see cref="RawOutputColorSpace.Srgb"/>.
    /// </summary>
    public RawOutputColorSpace ColorSpace { get; set; } = RawOutputColorSpace.Srgb;

    /// <summary>
    /// Gets or sets where the white balance comes from. The default is <see cref="RawWhiteBalance.AsShot"/>.
    /// </summary>
    public RawWhiteBalance WhiteBalance { get; set; } = RawWhiteBalance.AsShot;

    /// <summary>
    /// Gets or sets the multipliers used when <see cref="WhiteBalance"/> is <see cref="RawWhiteBalance.Custom"/>.
    /// </summary>
    public RawWhiteBalanceMultipliers? CustomWhiteBalance { get; set; }

    /// <summary>
    /// Gets or sets the exposure compensation in stops, applied to linear data before highlights are clipped. The
    /// image is never brightened by itself: the default is 0.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not within ±<see cref="MaxExposureEv"/>.</exception>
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
    public RawHighlightMode HighlightMode { get; set; } = RawHighlightMode.Clip;

    /// <summary>
    /// Gets or sets the demosaicing algorithm. The default is <see cref="RawDemosaicQuality.Quality"/>.
    /// </summary>
    public RawDemosaicQuality DemosaicQuality { get; set; } = RawDemosaicQuality.Quality;
}
