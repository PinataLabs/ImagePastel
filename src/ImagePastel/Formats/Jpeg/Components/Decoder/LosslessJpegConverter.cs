// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Runtime.InteropServices;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.ColorConverters;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;
using PinataLabs.ImagePastel.Formats.Pbm;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;

/// <summary>
/// Turns the samples of a <see cref="LosslessJpegFrame"/> into pixels. One component becomes
/// <see cref="L8"/> or <see cref="L16"/>, three components become <see cref="Rgb24"/> or <see cref="Rgb48"/>.
/// Precisions up to 8 bits use the 8-bit type and the others the 16-bit type.
/// </summary>
internal static class LosslessJpegConverter
{
    /// <summary>
    /// Gets the bits per component of the pixel type a lossless frame of a precision decodes to.
    /// </summary>
    /// <param name="precision">The sample precision of the frame, from 2 to 16.</param>
    /// <returns>8 or 16.</returns>
    public static int OutputBitsPerComponent(int precision) => precision > 8 ? 16 : 8;

    /// <summary>
    /// Converts the samples of a frame to pixels.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format of the image.</typeparam>
    /// <param name="configuration">The configuration that supplies the memory allocator.</param>
    /// <param name="frame">The decoded frame, with one or three components.</param>
    /// <param name="colorSpace">
    /// <see cref="JpegColorSpace.YCbCr"/> to convert three components to RGB. Any other value copies the
    /// components to the pixel channels as they are.
    /// </param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The pixel buffer. The caller owns it.</returns>
    public static Buffer2D<TPixel> ToPixels<TPixel>(
        Configuration configuration,
        LosslessJpegFrame frame,
        JpegColorSpace colorSpace,
        CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        int componentCount = frame.Components.Length;
        DebugGuard.IsTrue(componentCount is 1 or 3, "A lossless frame converts from one or three components.");

        MemoryAllocator allocator = configuration.MemoryAllocator;
        int width = frame.Width;
        int height = frame.Height;
        int precision = frame.Precision;
        bool wide = precision > 8;
        int maxSample = (1 << precision) - 1;
        int outputMax = wide ? ushort.MaxValue : byte.MaxValue;
        bool convertYCbCr = componentCount == 3 && colorSpace == JpegColorSpace.YCbCr;

        int maxH = 1;
        int maxV = 1;
        int widestComponent = 0;
        foreach (LosslessJpegComponent component in frame.Components)
        {
            maxH = Math.Max(maxH, component.HorizontalSamplingFactor);
            maxV = Math.Max(maxV, component.VerticalSamplingFactor);
            widestComponent = Math.Max(widestComponent, component.Width);
        }

        // The sample scaling is the one the Netpbm decoder uses for any maxval: round to nearest, with 0 and
        // the largest sample at the ends of the output range. It is bit replication for 2, 4 and 8 bit samples
        // (x * 85, x * 17, x), and the identity at 8 and 16 bits. Samples above the precision (a corrupt scan
        // wraps modulo 2^16) count as the largest sample.
        using IMemoryOwner<ushort> scaleMemory = allocator.Allocate<ushort>(maxSample + 1);
        Span<ushort> scale = scaleMemory.GetSpan();
        for (int sample = 0; sample < scale.Length; sample++)
        {
            scale[sample] = (ushort)SampleScaler.Scale(sample, maxSample, outputMax);
        }

        using IMemoryOwner<ushort> componentMemory = allocator.Allocate<ushort>(widestComponent);
        using IMemoryOwner<ushort> planeMemory = allocator.Allocate<ushort>(componentCount * width);
        using IMemoryOwner<ushort> scaledMemory = allocator.Allocate<ushort>(componentCount * width);
        using IMemoryOwner<byte> narrowMemory = allocator.Allocate<byte>(wide ? 0 : componentCount * width);

        // The AVX converters work on whole vectors of 8 samples and leave a remainder unconverted.
        int paddedWidth = (width + 7) & ~7;
        using IMemoryOwner<float> floatMemory = allocator.Allocate<float>(convertYCbCr ? 3 * paddedWidth : 0, AllocationOptions.Clean);
        Span<ushort> componentRow = componentMemory.GetSpan();
        Span<ushort> planes = planeMemory.GetSpan();
        Span<ushort> scaled = scaledMemory.GetSpan();
        Span<byte> narrow = narrowMemory.GetSpan();
        Span<float> floats = floatMemory.GetSpan();

        JpegColorConverterBase converter = convertYCbCr
            ? precision is 8 or 12
                ? JpegColorConverterBase.GetConverter(JpegColorSpace.YCbCr, precision)
                : new JpegColorConverterBase.FromYCbCrScalar(precision)
            : null;

        Buffer2D<TPixel> pixels = allocator.Allocate2D<TPixel>(width, height, configuration.PreferContiguousImageBuffers, AllocationOptions.Clean);
        try
        {
            for (int y = 0; y < height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Subsampled components are upsampled by repeating each sample over the pixels it covers.
                for (int c = 0; c < componentCount; c++)
                {
                    LosslessJpegComponent component = frame.Components[c];
                    frame.CopyComponentRow(c, y * component.VerticalSamplingFactor / maxV, componentRow);
                    Span<ushort> plane = planes.Slice(c * width, width);
                    int h = component.HorizontalSamplingFactor;
                    for (int x = 0; x < width; x++)
                    {
                        plane[x] = (ushort)Math.Min((int)componentRow[x * h / maxH], maxSample);
                    }
                }

                if (convertYCbCr)
                {
                    ConvertYCbCr(converter, planes, floats, scaled, width, paddedWidth, outputMax);
                }
                else
                {
                    for (int x = 0; x < width; x++)
                    {
                        for (int c = 0; c < componentCount; c++)
                        {
                            scaled[(x * componentCount) + c] = scale[planes[(c * width) + x]];
                        }
                    }
                }

                Span<TPixel> destination = pixels.DangerousGetRowSpan(y);
                Pack(configuration, componentCount, wide, scaled, narrow, destination);
            }
        }
        catch
        {
            pixels.Dispose();
            throw;
        }

        return pixels;
    }

    private static void ConvertYCbCr(
        JpegColorConverterBase converter,
        ReadOnlySpan<ushort> planes,
        Span<float> floats,
        Span<ushort> scaled,
        int width,
        int paddedWidth,
        int outputMax)
    {
        for (int c = 0; c < 3; c++)
        {
            for (int x = 0; x < width; x++)
            {
                floats[(c * paddedWidth) + x] = planes[(c * width) + x];
            }
        }

        converter.ConvertToRgbInplace(new JpegColorConverterBase.ComponentValues(
            3,
            floats.Slice(0, paddedWidth),
            floats.Slice(paddedWidth, paddedWidth),
            floats.Slice(2 * paddedWidth, paddedWidth),
            default));

        // The converter returns each channel as a fraction of the largest sample.
        for (int x = 0; x < width; x++)
        {
            for (int c = 0; c < 3; c++)
            {
                float value = Math.Clamp(floats[(c * paddedWidth) + x], 0F, 1F);
                scaled[(x * 3) + c] = (ushort)MathF.Round(value * outputMax);
            }
        }
    }

    private static void Pack<TPixel>(
        Configuration configuration,
        int componentCount,
        bool wide,
        ReadOnlySpan<ushort> scaled,
        Span<byte> narrow,
        Span<TPixel> destination)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        PixelOperations<TPixel> operations = PixelOperations<TPixel>.Instance;
        int width = destination.Length;
        if (wide)
        {
            // The samples have the memory layout of L16 and Rgb48.
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(scaled);
            if (componentCount == 1)
            {
                operations.FromL16Bytes(configuration, bytes, destination, width);
            }
            else
            {
                operations.FromRgb48Bytes(configuration, bytes, destination, width);
            }

            return;
        }

        for (int i = 0; i < narrow.Length; i++)
        {
            narrow[i] = (byte)scaled[i];
        }

        if (componentCount == 1)
        {
            operations.FromL8Bytes(configuration, narrow, destination, width);
        }
        else
        {
            operations.FromRgb24Bytes(configuration, narrow, destination, width);
        }
    }
}
