// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>Peak signal-to-noise ratio in decibels, per channel and over all samples.</summary>
internal readonly record struct PsnrResult(double Red, double Green, double Blue, double Overall)
{
    public static PsnrResult Mean(IReadOnlyCollection<PsnrResult> results)
        => new(
            results.Average(r => r.Red),
            results.Average(r => r.Green),
            results.Average(r => r.Blue),
            results.Average(r => r.Overall));

    public static PsnrResult Compare(RgbRaster reference, RgbRaster actual)
    {
        if (reference.Width != actual.Width || reference.Height != actual.Height)
        {
            throw new ArgumentException($"Size {actual.Width}x{actual.Height} differs from the reference {reference.Width}x{reference.Height}.");
        }

        Span<double> squares = stackalloc double[3];
        for (int i = 0; i < reference.Samples.Length; i++)
        {
            double d = reference.Samples[i] - actual.Samples[i];
            squares[i % 3] += d * d;
        }

        int perChannel = reference.Width * reference.Height;
        return new PsnrResult(
            FromMeanSquare(squares[0] / perChannel),
            FromMeanSquare(squares[1] / perChannel),
            FromMeanSquare(squares[2] / perChannel),
            FromMeanSquare((squares[0] + squares[1] + squares[2]) / (3.0 * perChannel)));
    }

    private static double FromMeanSquare(double meanSquare)
        => meanSquare == 0 ? double.PositiveInfinity : 10 * Math.Log10(65535.0 * 65535.0 / meanSquare);
}
