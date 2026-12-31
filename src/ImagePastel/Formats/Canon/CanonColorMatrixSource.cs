// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Canon;

/// <summary>
/// Which colour matrix a Canon camera model got.
/// </summary>
internal enum CanonColorMatrixSource
{
    /// <summary>
    /// The matrix made for this camera model.
    /// </summary>
    Model,

    /// <summary>
    /// The matrix of another camera model with the same sensor.
    /// </summary>
    SensorSibling,

    /// <summary>
    /// The average over the cameras that write the same raw format, for a model without a matrix.
    /// </summary>
    Average,
}
