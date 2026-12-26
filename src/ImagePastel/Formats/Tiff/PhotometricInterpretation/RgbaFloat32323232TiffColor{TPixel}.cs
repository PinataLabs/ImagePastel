// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Numerics;
using PinataLabs.ImagePastel.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Tiff.PhotometricInterpretation;

/// <summary>
/// Implements the 'RGB' photometric interpretation with an alpha channel and with 32 bits for each channel.
/// </summary>
internal class RgbaFloat32323232TiffColor<TPixel> : TiffBaseColorDecoder<TPixel>
    where TPixel : unmanaged, IPixel<TPixel>
{
    private readonly bool hasAssociatedAlpha;

    private readonly bool isBigEndian;

    /// <summary>
    /// Initializes a new instance of the <see cref="RgbaFloat32323232TiffColor{TPixel}" /> class.
    /// </summary>
    /// <param name="extraSamplesType">The type of the extra samples.</param>
    /// <param name="isBigEndian">if set to <c>true</c> decodes the pixel data as big endian, otherwise as little endian.</param>
    public RgbaFloat32323232TiffColor(TiffExtraSampleType? extraSamplesType, bool isBigEndian)
    {
        this.hasAssociatedAlpha = extraSamplesType == TiffExtraSampleType.AssociatedAlphaData;
        this.isBigEndian = isBigEndian;
    }

    /// <inheritdoc/>
    public override void Decode(ReadOnlySpan<byte> data, Buffer2D<TPixel> pixels, int left, int top, int width, int height)
    {
        // Note: due to an issue with netcore 2.1 and default values and unpredictable behavior with those,
        // we define our own defaults as a workaround. See: https://github.com/dotnet/runtime/issues/55623
        var color = default(TPixel);
        color.FromScaledVector4(TiffUtils.Vector4Default);
        int offset = 0;

        for (int y = top; y < top + height; y++)
        {
            Span<TPixel> pixelRow = pixels.DangerousGetRowSpan(y).Slice(left, width);
            for (int x = 0; x < pixelRow.Length; x++)
            {
                var vector = new Vector4(
                    this.ReadSample(data, offset),
                    this.ReadSample(data, offset + 4),
                    this.ReadSample(data, offset + 8),
                    this.ReadSample(data, offset + 12));
                offset += 16;

                if (this.hasAssociatedAlpha)
                {
                    color = TiffUtils.UnPremultiply(ref vector, color);
                }
                else
                {
                    color.FromScaledVector4(vector);
                }

                pixelRow[x] = color;
            }
        }
    }

    private float ReadSample(ReadOnlySpan<byte> data, int offset)
    {
        ReadOnlySpan<byte> sample = data.Slice(offset, 4);
        return BitConverter.Int32BitsToSingle((int)(this.isBigEndian ? TiffUtils.ConvertToUIntBigEndian(sample) : TiffUtils.ConvertToUIntLittleEndian(sample)));
    }
}
