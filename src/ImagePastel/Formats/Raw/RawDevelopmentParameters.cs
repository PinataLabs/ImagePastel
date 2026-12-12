// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// What a container knows about a raw image that development needs besides the mosaic itself.
/// </summary>
internal sealed class RawDevelopmentParameters
{
    /// <summary>
    /// Initializes a new instance of the <see cref="RawDevelopmentParameters"/> class.
    /// </summary>
    /// <param name="cameraToXyz">
    /// The matrix from linear camera RGB to CIE XYZ under D65, with the black level subtracted and 1 as the white
    /// level. It is normalised so that the camera's response to a D65 neutral maps to the D65 white point, which
    /// is the chromaticity 0.3127, 0.3290 at Y = 1.
    /// </param>
    /// <param name="asShotWhiteBalance">
    /// The multipliers the camera recorded, or null when the file has none or they are unknown.
    /// </param>
    public RawDevelopmentParameters(RawColorMatrix cameraToXyz, RawWhiteBalanceMultipliers? asShotWhiteBalance)
    {
        this.CameraToXyz = cameraToXyz;
        this.AsShotWhiteBalance = asShotWhiteBalance;
    }

    public RawColorMatrix CameraToXyz { get; }

    public RawWhiteBalanceMultipliers? AsShotWhiteBalance { get; }
}
