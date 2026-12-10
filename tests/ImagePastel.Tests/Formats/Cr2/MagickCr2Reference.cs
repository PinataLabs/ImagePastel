// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using ImageMagick;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// Decodes a CR2 in process through Magick.NET into a developed 16-bit sRGB image, for cross-checks with a
/// tolerance. Magick.NET ignores a <c>dng:</c> define it does not know without saying so, so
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
        settings.SetDefine(MagickFormat.Dng, "output-color", development.OutputColor.ToString(CultureInfo.InvariantCulture));

        using var image = new MagickImage(path, settings);
        using IUnsafePixelCollection<ushort> pixels = image.GetPixelsUnsafe();
        return new RgbRaster((int)image.Width, (int)image.Height, pixels.ToShortArray(PixelMapping.RGB));
    }

    public static RgbRaster DecodePinned(string path)
    {
        EnsureDefinesTakeEffect(path);
        return Decode(path, Cr2Development.Pinned);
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
