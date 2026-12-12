// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Which colour matrix development used.
/// </summary>
internal enum Cr2ColorMatrixSource
{
    /// <summary>
    /// No colour matrix: the image stays in camera RGB, or development has not chosen one.
    /// </summary>
    None,

    /// <summary>
    /// The fitted matrix of the camera model.
    /// </summary>
    Model,

    /// <summary>
    /// The matrix of a camera with the same sensor.
    /// </summary>
    SensorSibling,

    /// <summary>
    /// The average of the Canon matrices.
    /// </summary>
    CanonAverage,
}
