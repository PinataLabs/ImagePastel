// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using PinataLabs.ImagePastel.ColorSpaces;
using PinataLabs.ImagePastel.ColorSpaces.Conversion;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// Mean and 95th-percentile CIEDE2000 between two sRGB images, taken after both are box-downscaled so that
/// single-pixel demosaic differences do not count. The defaults are the limits from issue #391.
/// </summary>
internal readonly record struct DeltaEResult(double Mean, double P95, double Max)
{
    public const double DefaultMaxMean = 4;

    public const double DefaultMaxP95 = 8;

    public const int DefaultDownscale = 8;

    private static readonly ColorSpaceConverter Converter = new(new ColorSpaceConverterOptions
    {
        WhitePoint = Illuminants.D65,
        TargetLabWhitePoint = Illuminants.D65,
        TargetRgbWorkingSpace = RgbWorkingSpaces.SRgb,
    });

    public bool IsWithin(double maxMean = DefaultMaxMean, double maxP95 = DefaultMaxP95)
        => this.Mean <= maxMean && this.P95 <= maxP95;

    public override string ToString() => $"mean {this.Mean:F3}, p95 {this.P95:F3}, max {this.Max:F3}";

    public static DeltaEResult Compare(RgbRaster expected, RgbRaster actual, int downscale = DefaultDownscale)
    {
        if (expected.Width != actual.Width || expected.Height != actual.Height)
        {
            throw new ArgumentException($"Size {actual.Width}x{actual.Height} differs from the expected {expected.Width}x{expected.Height}.");
        }

        RgbRaster a = expected.BoxDownscale(downscale);
        RgbRaster b = actual.BoxDownscale(downscale);
        double[] deltas = new double[a.Width * a.Height];
        for (int y = 0; y < a.Height; y++)
        {
            for (int x = 0; x < a.Width; x++)
            {
                deltas[(y * a.Width) + x] = DeltaE2000.Between(ToLab(a, y, x), ToLab(b, y, x));
            }
        }

        Array.Sort(deltas);
        int p95Index = (int)Math.Ceiling(0.95 * deltas.Length) - 1;
        return new DeltaEResult(deltas.Average(), deltas[p95Index], deltas[^1]);
    }

    private static CieLab ToLab(RgbRaster raster, int row, int column)
        => Converter.ToCieLab(new Rgb(
            raster[row, column, RgbChannel.Red] / 65535f,
            raster[row, column, RgbChannel.Green] / 65535f,
            raster[row, column, RgbChannel.Blue] / 65535f));
}
