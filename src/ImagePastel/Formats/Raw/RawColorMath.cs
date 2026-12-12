// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// 3x3 matrix maths in double precision. Matrices are row-major arrays of nine values.
/// </summary>
internal static class RawColorMath
{
    // The Bradford cone response matrix, as tabulated in K. M. Lam, "Metamerism and Colour Constancy"
    // (PhD thesis, University of Bradford, 1985) and in S. Süsstrunk, J. Buckley and S. Swen, "Standard RGB Color
    // Spaces", Proc. IS&T/SID 7th Color Imaging Conference, 1999.
    private static readonly double[] Bradford = { 0.8951, 0.2664, -0.1614, -0.7502, 1.7135, 0.0367, 0.0389, -0.0685, 1.0296 };

    public static double[] Multiply(double[] a, double[] b)
    {
        var result = new double[9];
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                double sum = 0;
                for (int k = 0; k < 3; k++)
                {
                    sum += a[(row * 3) + k] * b[(k * 3) + column];
                }

                result[(row * 3) + column] = sum;
            }
        }

        return result;
    }

    public static double[] Transform(double[] m, double[] v)
        => new[]
        {
            (m[0] * v[0]) + (m[1] * v[1]) + (m[2] * v[2]),
            (m[3] * v[0]) + (m[4] * v[1]) + (m[5] * v[2]),
            (m[6] * v[0]) + (m[7] * v[1]) + (m[8] * v[2]),
        };

    public static double[] Diagonal(double[] d) => new[] { d[0], 0, 0, 0, d[1], 0, 0, 0, d[2] };

    /// <summary>
    /// Inverts a matrix by its adjugate.
    /// </summary>
    /// <param name="m">The matrix.</param>
    /// <returns>The inverse, or null when the matrix is singular or not finite.</returns>
    public static double[] Invert(double[] m)
    {
        double c00 = (m[4] * m[8]) - (m[5] * m[7]);
        double c01 = (m[5] * m[6]) - (m[3] * m[8]);
        double c02 = (m[3] * m[7]) - (m[4] * m[6]);
        double det = (m[0] * c00) + (m[1] * c01) + (m[2] * c02);
        if (!(Math.Abs(det) > 1e-12) || double.IsInfinity(det))
        {
            return null;
        }

        return new[]
        {
            c00 / det,
            ((m[2] * m[7]) - (m[1] * m[8])) / det,
            ((m[1] * m[5]) - (m[2] * m[4])) / det,
            c01 / det,
            ((m[0] * m[8]) - (m[2] * m[6])) / det,
            ((m[2] * m[3]) - (m[0] * m[5])) / det,
            c02 / det,
            ((m[1] * m[6]) - (m[0] * m[7])) / det,
            ((m[0] * m[4]) - (m[1] * m[3])) / det,
        };
    }

    /// <summary>
    /// Gets the XYZ of a white point at Y = 1 from its chromaticity.
    /// </summary>
    /// <param name="x">The CIE x.</param>
    /// <param name="y">The CIE y.</param>
    /// <returns>X, Y and Z.</returns>
    public static double[] WhiteXyz(double x, double y) => new[] { x / y, 1, (1 - x - y) / y };

    /// <summary>
    /// Gets the matrix from linear RGB to XYZ for primaries and a white point, as B. Lindbloom tabulates it
    /// ("RGB/XYZ Matrices"): the primaries' columns, each scaled so that RGB (1, 1, 1) is the white point.
    /// </summary>
    /// <param name="primaries">The chromaticities of red, green and blue.</param>
    /// <param name="white">The white point's XYZ.</param>
    /// <returns>The matrix.</returns>
    public static double[] RgbToXyz((double X, double Y)[] primaries, double[] white)
    {
        var columns = new double[9];
        for (int i = 0; i < 3; i++)
        {
            double[] xyz = WhiteXyz(primaries[i].X, primaries[i].Y);
            columns[i] = xyz[0];
            columns[3 + i] = xyz[1];
            columns[6 + i] = xyz[2];
        }

        double[] scale = Transform(Invert(columns), white);
        return Multiply(columns, Diagonal(scale));
    }

    /// <summary>
    /// Gets the Bradford matrix that adapts XYZ from one white point to another: the cone responses of the
    /// two whites set the gains between the Bradford cone responses.
    /// </summary>
    /// <param name="source">The XYZ of the source white.</param>
    /// <param name="destination">The XYZ of the destination white.</param>
    /// <returns>The matrix.</returns>
    public static double[] BradfordAdaptation(double[] source, double[] destination)
    {
        double[] from = Transform(Bradford, source);
        double[] to = Transform(Bradford, destination);
        double[] gains = { to[0] / from[0], to[1] / from[1], to[2] / from[2] };
        return Multiply(Invert(Bradford), Multiply(Diagonal(gains), Bradford));
    }
}
