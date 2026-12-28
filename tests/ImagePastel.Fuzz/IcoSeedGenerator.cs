// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using PinataLabs.ImagePastel.Formats.Ico;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Ico;

namespace PinataLabs.ImagePastel.Fuzz;

/// <summary>
/// Writes the seeds of the <c>ico</c> target: small icons and cursors with each kind of entry, from the builder that
/// the decoder tests use.
/// </summary>
internal static class IcoSeedGenerator
{
    private static readonly uint[] BitFields = [0xFF0000, 0xFF00, 0xFF, 0xFF000000];

    public static void Write(string corpus)
    {
        Directory.CreateDirectory(corpus);
        foreach (int bits in new[] { 1, 4, 8, 16, 24, 32 })
        {
            Save(corpus, $"bmp-{bits}.ico", new IconBuilder().Add(9, 6, Bmp(9, 6, bits), 1, bits));
        }

        Save(corpus, "bmp-32-no-alpha.ico", new IconBuilder().Add(8, 8, IconBuilder.Bmp(8, 8, 32, (x, y) => (uint)(x * y), (x, _) => x == 2)));
        Save(corpus, "bmp-32-v5.ico", new IconBuilder().Add(8, 8, IconBuilder.Bmp(8, 8, 32, Pixel, (_, _) => true, headerSize: 124, bitFields: BitFields)));
        Save(corpus, "bmp-16-bitfields.ico", new IconBuilder().Add(8, 8, IconBuilder.Bmp(8, 8, 16, (x, y) => (uint)((x * 999) + y) & 0xFFFF, (x, _) => x == 7, bitFields: [0xF800, 0x07E0, 0x001F]), 1, 16));
        Save(corpus, "bmp-24-top-down.ico", new IconBuilder().Add(5, 7, IconBuilder.Bmp(5, 7, 24, (x, y) => Pixel(x, y) & 0xFFFFFF, (x, y) => x == y, topDown: true), 1, 24));
        Save(corpus, "png.ico", new IconBuilder().Add(7, 5, Png(7, 5)));
        Save(corpus, "png-256.ico", new IconBuilder().Add(0, 0, Png(new Image<Rgba32>(256, 256, new Rgba32(9, 8, 7, 200)))));
        Save(corpus, "mixed.ico", new IconBuilder().Add(4, 4, Bmp(4, 4, 32)).Add(9, 9, Png(9, 9)).Add(6, 6, Bmp(6, 6, 8), 1, 8));
        Save(corpus, "cursor.cur", new IconBuilder(2).Add(8, 8, Bmp(8, 8, 32), 3, 4).Add(5, 5, Bmp(5, 5, 1), 1, 2));
    }

    private static uint Pixel(int x, int y) => (uint)((x * 0x37050301) + (y * 0x110D0B09)) | 0x01000000;

    private static byte[] Bmp(int width, int height, int bits)
    {
        uint[] palette = null;
        if (bits <= 8)
        {
            palette = new uint[1 << bits];
            for (int i = 0; i < palette.Length; i++)
            {
                palette[i] = (uint)(i * 0x3B1D07) & 0xFFFFFF;
            }
        }

        uint limit = bits == 32 ? uint.MaxValue : (1U << bits) - 1;
        return IconBuilder.Bmp(width, height, bits, (x, y) => Pixel(x, y) & limit, (x, y) => (x + y) % 4 == 0, palette);
    }

    private static byte[] Png(int width, int height)
    {
        var image = new Image<Rgba32>(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                image[x, y] = new Rgba32(Pixel(x, y));
            }
        }

        return Png(image);
    }

    private static byte[] Png(Image<Rgba32> image)
    {
        using (image)
        using (MemoryStream stream = new())
        {
            image.SaveAsPng(stream);
            return stream.ToArray();
        }
    }

    private static void Save(string corpus, string name, IconBuilder builder) => File.WriteAllBytes(Path.Combine(corpus, name), builder.Build());
}
