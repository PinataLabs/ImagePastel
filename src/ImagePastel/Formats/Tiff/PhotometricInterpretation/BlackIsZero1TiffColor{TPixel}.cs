// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Tiff.PhotometricInterpretation;

/// <summary>
/// Implements the 'BlackIsZero' photometric interpretation (optimized for bilevel images).
/// </summary>
/// <typeparam name="TPixel">The pixel format.</typeparam>
internal class BlackIsZero1TiffColor<TPixel> : TiffBaseColorDecoder<TPixel>
    where TPixel : unmanaged, IPixel<TPixel>
{
    /// <inheritdoc/>
    public override void Decode(ReadOnlySpan<byte> data, Buffer2D<TPixel> pixels, int left, int top, int width, int height)
    {
        var zero = default(TPixel);
        zero.FromRgba32(Color.Black);
        var one = default(TPixel);
        one.FromRgba32(Color.White);

        int offset = 0;
        for (int y = top; y < top + height; y++)
        {
            Span<TPixel> pixelRow = pixels.DangerousGetRowSpan(y).Slice(left, width);
            for (int x = 0; x < pixelRow.Length; x += 8)
            {
                byte b = data[offset++];
                int maxShift = Math.Min(pixelRow.Length - x, 8);

                for (int shift = 0; shift < maxShift; shift++)
                {
                    int bit = (b >> (7 - shift)) & 1;

                    pixelRow[x + shift] = bit == 0 ? zero : one;
                }
            }
        }
    }
}
