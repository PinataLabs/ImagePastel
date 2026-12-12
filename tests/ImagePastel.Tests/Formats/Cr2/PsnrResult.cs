// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

internal readonly record struct PsnrResult(double Red, double Green, double Blue, double Overall)
{
    public static PsnrResult Mean(IReadOnlyCollection<PsnrResult> results)
        => new(
            results.Average(r => r.Red),
            results.Average(r => r.Green),
            results.Average(r => r.Blue),
            results.Average(r => r.Overall));

    /// <summary>
    /// Gets the mean of the three channels' PSNR, the figure the demosaicing literature averages.
    /// </summary>
    public double ChannelMean => (this.Red + this.Green + this.Blue) / 3;

    /// <summary>
    /// Compares two images of one size, leaving out a border.
    /// </summary>
    /// <param name="reference">The reference image.</param>
    /// <param name="actual">The image to score.</param>
    /// <param name="border">The width of the border to leave out, in pixels.</param>
    /// <returns>The PSNR of each channel and of all three, for a peak of 65535.</returns>
    public static PsnrResult Compare(RgbRaster reference, RgbRaster actual, int border = 0)
    {
        if (reference.Width != actual.Width || reference.Height != actual.Height)
        {
            throw new ArgumentException($"Size {actual.Width}x{actual.Height} differs from the reference {reference.Width}x{reference.Height}.");
        }

        Span<double> squares = stackalloc double[3];
        for (int y = border; y < reference.Height - border; y++)
        {
            int end = ((y * reference.Width) + reference.Width - border) * 3;
            for (int i = ((y * reference.Width) + border) * 3; i < end; i++)
            {
                double d = reference.Samples[i] - actual.Samples[i];
                squares[i % 3] += d * d;
            }
        }

        int perChannel = (reference.Width - (2 * border)) * (reference.Height - (2 * border));
        return new PsnrResult(
            FromMeanSquare(squares[0] / perChannel),
            FromMeanSquare(squares[1] / perChannel),
            FromMeanSquare(squares[2] / perChannel),
            FromMeanSquare((squares[0] + squares[1] + squares[2]) / (3.0 * perChannel)));
    }

    private static double FromMeanSquare(double meanSquare)
        => meanSquare == 0 ? double.PositiveInfinity : 10 * Math.Log10(65535.0 * 65535.0 / meanSquare);
}
