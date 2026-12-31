// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Numerics;
using PinataLabs.ImagePastel.Formats.Canon;
using PinataLabs.ImagePastel.Formats.Raw;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Gives development the colour matrix for a CR2 file.
/// </summary>
internal static class Cr2ColorMatrices
{
    /// <summary>
    /// Chooses the matrix for a file, records which one in <paramref name="metadata"/> and gives development what
    /// it needs from the container.
    /// </summary>
    /// <param name="metadata">The file's CR2 metadata, whose <see cref="Cr2Metadata.ColorMatrixSource"/> is set.</param>
    /// <param name="model">The Exif Model, or null when the file has none or the caller ignored the Exif profile.</param>
    /// <returns>The parameters for <see cref="RawDeveloper"/>.</returns>
    public static RawDevelopmentParameters CreateParameters(Cr2Metadata metadata, string model)
    {
        Guard.NotNull(metadata, nameof(metadata));

        Vector3? asShot = metadata.WhiteBalanceSource == Cr2WhiteBalanceSource.AsShot ? metadata.AsShotWhiteBalance : null;
        RawDevelopmentParameters parameters = CanonColorMatrices.Cr2.CreateParameters(model, asShot, out CanonColorMatrixSource source);
        metadata.ColorMatrixSource = source switch
        {
            CanonColorMatrixSource.Model => Cr2ColorMatrixSource.Model,
            CanonColorMatrixSource.SensorSibling => Cr2ColorMatrixSource.SensorSibling,
            _ => Cr2ColorMatrixSource.CanonAverage,
        };
        return parameters;
    }
}
