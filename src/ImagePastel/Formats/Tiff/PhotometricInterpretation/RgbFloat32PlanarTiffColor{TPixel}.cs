// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Numerics;
using PinataLabs.ImagePastel.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Tiff.PhotometricInterpretation;

/// <summary>
/// Implements the 'RGB' photometric interpretation with 'Planar' layout for 32-bit floating point samples, with or
/// without an alpha channel.
/// </summary>
internal class RgbFloat32PlanarTiffColor<TPixel> : TiffBasePlanarColorDecoder<TPixel>
    where TPixel : unmanaged, IPixel<TPixel>
{
    private readonly bool hasAssociatedAlpha;

    private readonly bool isBigEndian;

    /// <summary>
    /// Initializes a new instance of the <see cref="RgbFloat32PlanarTiffColor{TPixel}" /> class.
    /// </summary>
    /// <param name="extraSamplesType">The type of the extra samples.</param>
    /// <param name="isBigEndian">if set to <c>true</c> decodes the pixel data as big endian, otherwise as little endian.</param>
    public RgbFloat32PlanarTiffColor(TiffExtraSampleType? extraSamplesType, bool isBigEndian)
    {
        this.hasAssociatedAlpha = extraSamplesType == TiffExtraSampleType.AssociatedAlphaData;
        this.isBigEndian = isBigEndian;
    }

    /// <inheritdoc/>
    public override void Decode(IMemoryOwner<byte>[] data, Buffer2D<TPixel> pixels, int left, int top, int width, int height)
    {
        // Note: due to an issue with netcore 2.1 and default values and unpredictable behavior with those,
        // we define our own defaults as a workaround. See: https://github.com/dotnet/runtime/issues/55623
        var color = default(TPixel);
        color.FromScaledVector4(TiffUtils.Vector4Default);

        Span<byte> redData = data[0].GetSpan();
        Span<byte> greenData = data[1].GetSpan();
        Span<byte> blueData = data[2].GetSpan();
        Span<byte> alphaData = data.Length > 3 ? data[3].GetSpan() : default;

        int offset = 0;
        for (int y = top; y < top + height; y++)
        {
            Span<TPixel> pixelRow = pixels.DangerousGetRowSpan(y).Slice(left, width);
            for (int x = 0; x < pixelRow.Length; x++)
            {
                var vector = new Vector4(
                    this.ReadSample(redData, offset),
                    this.ReadSample(greenData, offset),
                    this.ReadSample(blueData, offset),
                    alphaData.IsEmpty ? 1F : this.ReadSample(alphaData, offset));
                offset += 4;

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

    private float ReadSample(ReadOnlySpan<byte> plane, int offset)
    {
        ReadOnlySpan<byte> sample = plane.Slice(offset, 4);
        return BitConverter.Int32BitsToSingle((int)(this.isBigEndian ? TiffUtils.ConvertToUIntBigEndian(sample) : TiffUtils.ConvertToUIntLittleEndian(sample)));
    }
}
