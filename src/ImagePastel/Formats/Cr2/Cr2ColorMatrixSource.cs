// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Which colour matrix converts the camera's colours to the output colour space.
/// </summary>
public enum Cr2ColorMatrixSource
{
    /// <summary>
    /// No colour matrix: the image stays in the camera's own colours, or it is not a developed image.
    /// </summary>
    None,

    /// <summary>
    /// The matrix made for this camera model.
    /// </summary>
    Model,

    /// <summary>
    /// The matrix of another camera model with the same sensor.
    /// </summary>
    SensorSibling,

    /// <summary>
    /// An average over Canon cameras, for a model without a matrix. Colours are less accurate.
    /// </summary>
    CanonAverage,
}
