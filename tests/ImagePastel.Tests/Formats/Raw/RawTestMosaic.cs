// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Tests.Formats.Raw;

internal static class RawTestMosaic
{
    public const int White = 10000;

    /// <summary>
    /// Builds a mosaic whose active area is surrounded by <paramref name="margin"/> masked photosites.
    /// </summary>
    /// <param name="width">The width of the active area.</param>
    /// <param name="height">The height of the active area.</param>
    /// <param name="pattern">The CFA pattern, named from the active area's top-left photosite.</param>
    /// <param name="sample">The count of a photosite, by row and column counted from the active area's top-left.</param>
    /// <param name="margin">The masked photosites on each side.</param>
    /// <param name="masked">The count of every masked photosite.</param>
    /// <param name="black">The black level, or null for 0.</param>
    /// <param name="white">The white level.</param>
    /// <returns>The mosaic.</returns>
    public static RawMosaic Create(
        int width,
        int height,
        CfaPattern pattern,
        Func<int, int, ushort> sample,
        int margin = 0,
        ushort masked = 0,
        CfaBlackLevel? black = null,
        int white = White,
        int? maximum = null)
    {
        var buffer = Configuration.Default.MemoryAllocator.Allocate2D<ushort>(width + (2 * margin), height + (2 * margin));
        for (int y = 0; y < buffer.Height; y++)
        {
            Span<ushort> row = buffer.DangerousGetRowSpan(y);
            for (int x = 0; x < buffer.Width; x++)
            {
                bool inside = x >= margin && x < margin + width && y >= margin && y < margin + height;
                row[x] = inside ? sample(y - margin, x - margin) : masked;
            }
        }

        return new RawMosaic(buffer, new Rectangle(margin, margin, width, height), pattern, black ?? new CfaBlackLevel(0, 0, 0, 0), white, maximum ?? white);
    }

    /// <summary>
    /// Builds a mosaic whose photosites measure a constant per colour.
    /// </summary>
    public static RawMosaic Flat(int width, int height, CfaPattern pattern, ushort red, ushort green, ushort blue, CfaBlackLevel? black = null, int white = White, int? maximum = null)
        => Create(width, height, pattern, (y, x) => pattern.ColorAt(y, x) switch { CfaColor.Red => red, CfaColor.Green => green, _ => blue }, black: black, white: white, maximum: maximum);

    public static RawDevelopmentParameters Parameters(RawColorMatrix? matrix = null, RawWhiteBalanceMultipliers? asShot = null)
        => new(matrix ?? RawColorMatrix.Identity, asShot);

    public static (float R, float G, float B) At(Image<RgbaVector> image, int x, int y)
    {
        RgbaVector pixel = image[x, y];
        return (pixel.R, pixel.G, pixel.B);
    }
}
