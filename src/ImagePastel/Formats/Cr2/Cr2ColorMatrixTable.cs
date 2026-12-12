// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Formats.Raw;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// The camera colour matrices fitted by <c>build/cr2-colour-matrices.py</c> from rawtoaces-data, and their
/// Canon average. Each matrix takes camera RGB to XYZ under D65 and is normalised the way
/// <see cref="RawDevelopmentParameters"/> asks: the camera's response to a D65 neutral, with green as 1, maps to
/// the D65 white.
/// </summary>
internal static partial class Cr2ColorMatrixTable
{
    private static readonly Lazy<RawColorMatrix> AverageMatrix = new(ComputeAverage);

    /// <summary>
    /// Gets the models that have a fitted matrix, named as the Exif Model without the "Canon " prefix.
    /// </summary>
    public static IEnumerable<string> Models
    {
        get
        {
            foreach (Entry entry in Entries)
            {
                yield return entry.Model;
            }
        }
    }

    /// <summary>
    /// Gets the mean of the table's matrices. It averages them white balanced, where each maps (1, 1, 1) to the
    /// white, so the mean does too, then goes back to camera RGB with the mean D65 response.
    /// </summary>
    public static RawColorMatrix CanonAverage => AverageMatrix.Value;

    /// <summary>
    /// Gets the fitted matrix of a model.
    /// </summary>
    /// <param name="model">The model, as <see cref="Models"/> names it.</param>
    /// <param name="matrix">The matrix.</param>
    /// <returns>True when the table has the model.</returns>
    public static bool TryGet(string model, out RawColorMatrix matrix)
    {
        foreach (Entry entry in Entries)
        {
            if (string.Equals(entry.Model, model, StringComparison.Ordinal))
            {
                matrix = entry.Matrix;
                return true;
            }
        }

        matrix = default;
        return false;
    }

    private static RawColorMatrix ComputeAverage()
    {
        double[] white = RawColorMath.WhiteXyz(0.3127, 0.3290);
        var balanced = new double[9];
        var response = new double[3];
        foreach (Entry entry in Entries)
        {
            double[] matrix = entry.Matrix.ToRowMajor();
            double[] neutral = RawColorMath.Transform(RawColorMath.Invert(matrix), white);
            double[] model = RawColorMath.Multiply(matrix, RawColorMath.Diagonal(neutral));
            for (int i = 0; i < 9; i++)
            {
                balanced[i] += model[i] / Entries.Length;
            }

            for (int i = 0; i < 3; i++)
            {
                response[i] += neutral[i] / Entries.Length;
            }
        }

        double[] average = RawColorMath.Multiply(balanced, RawColorMath.Diagonal(new[] { 1 / response[0], 1 / response[1], 1 / response[2] }));
        float[] f = Array.ConvertAll(average, v => (float)v);
        return new RawColorMatrix(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8]);
    }

    private readonly struct Entry
    {
        public Entry(string model, RawColorMatrix matrix)
        {
            this.Model = model;
            this.Matrix = matrix;
        }

        public string Model { get; }

        public RawColorMatrix Matrix { get; }
    }
}
