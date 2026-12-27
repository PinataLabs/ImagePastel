// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using ImageMagick;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// Magick.NET ignores a <c>dng:</c> define it does not know without saying so, so
/// <see cref="DecodePinned"/> first checks that the defines it relies on change the output.
/// </summary>
internal static class MagickCr2Reference
{
    private static readonly object Gate = new();

    private static bool definesChecked;

    public static RgbRaster Decode(string path, Cr2Development development)
    {
        var settings = new MagickReadSettings();
        settings.SetDefine(MagickFormat.Dng, "no-auto-bright", !development.AutoBrighten);
        settings.SetDefine(MagickFormat.Dng, "use-camera-wb", development.CameraWhiteBalance);
        settings.SetDefine(MagickFormat.Dng, "output-color", ((int)development.OutputColor).ToString(CultureInfo.InvariantCulture));

        using var image = new MagickImage(path, settings);
        using IUnsafePixelCollection<ushort> pixels = image.GetPixelsUnsafe();
        return new RgbRaster((int)image.Width, (int)image.Height, pixels.ToShortArray(PixelMapping.RGB));
    }

    /// <summary>
    /// Develops with the pinned settings, as sRGB samples.
    /// </summary>
    /// <param name="path">The CR2 file.</param>
    /// <param name="autoMaximumScale">
    /// The factor by which LibRaw brightens this file to its own highest sample, which is undone. Magick.NET has
    /// no define that turns it off.
    /// </param>
    public static RgbRaster DecodePinned(string path, double autoMaximumScale = 1)
    {
        EnsureDefinesTakeEffect(path);
        return ToSrgb(Decode(path, Cr2Development.Pinned), autoMaximumScale);
    }

    public static double MeanSample(RgbRaster raster)
    {
        double sum = 0;
        foreach (ushort sample in raster.Samples)
        {
            sum += sample;
        }

        return sum / raster.Samples.Length / ushort.MaxValue;
    }

    // The output colour sets the primaries only. LibRaw encodes with the BT.709 curve unless told otherwise
    // (https://www.libraw.org/docs/API-datastruct.html, gamm[]), and Magick.NET has no define for it.
    private static RgbRaster ToSrgb(RgbRaster raster, double scale)
    {
        var table = new ushort[ushort.MaxValue + 1];
        for (int i = 0; i < table.Length; i++)
        {
            double value = i / (double)ushort.MaxValue;
            double linear = value < 0.081 ? value / 4.5 : Math.Pow((value + 0.099) / 1.099, 1 / 0.45);
            linear /= scale;
            double srgb = linear <= 0.0031308 ? 12.92 * linear : (1.055 * Math.Pow(linear, 1 / 2.4)) - 0.055;
            table[i] = (ushort)Math.Round(srgb * ushort.MaxValue);
        }

        return new RgbRaster(raster.Width, raster.Height, Array.ConvertAll(raster.Samples, x => table[x]));
    }

    private static void EnsureDefinesTakeEffect(string path)
    {
        lock (Gate)
        {
            if (definesChecked)
            {
                return;
            }

            double pinned = MeanSample(Decode(path, Cr2Development.Pinned));
            double brightened = MeanSample(Decode(path, Cr2Development.Pinned with { AutoBrighten = true }));
            if (brightened <= pinned)
            {
                throw new InvalidOperationException($"Magick.NET ignored dng:no-auto-bright: mean sample {pinned:F4} pinned, {brightened:F4} with auto-brightening.");
            }

            definesChecked = true;
        }
    }
}
