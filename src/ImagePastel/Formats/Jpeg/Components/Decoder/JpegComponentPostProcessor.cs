// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NETCOREAPP3_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;

/// <summary>
/// Encapsulates spectral data to rgba32 processing for one component.
/// </summary>
internal class JpegComponentPostProcessor : IDisposable
{
    /// <summary>
    /// The size of the area in <see cref="ColorBuffer"/> corresponding to one 8x8 Jpeg block
    /// </summary>
    private readonly Size blockAreaSize;

    /// <summary>
    /// Jpeg frame instance containing required decoding metadata.
    /// </summary>
    private readonly JpegFrame frame;

    /// <summary>
    /// Gets the maximal number of block rows being processed in one step.
    /// </summary>
    private readonly int blockRowsPerStep;

    /// <summary>
    /// Gets the <see cref="JpegComponent"/> component containing decoding meta information.
    /// </summary>
    private readonly JpegComponent component;

    /// <summary>
    /// Gets the <see cref="IRawJpegData"/> instance containing decoding meta information.
    /// </summary>
    private readonly IRawJpegData rawJpeg;

    /// <summary>
    /// Whether <see cref="Smooth"/> interpolates the samples along the rows.
    /// </summary>
    private readonly bool smoothHorizontal;

    /// <summary>
    /// Whether <see cref="Smooth"/> interpolates the samples down the columns.
    /// </summary>
    private readonly bool smoothVertical;

    /// <summary>
    /// The last row of the stride before, in every component of a frame with a row delay, and null in other frames.
    /// </summary>
    private readonly IMemoryOwner<float> carriedRow;

    /// <summary>
    /// Initializes a new instance of the <see cref="JpegComponentPostProcessor"/> class.
    /// </summary>
    public JpegComponentPostProcessor(MemoryAllocator memoryAllocator, JpegFrame frame, IRawJpegData rawJpeg, Size postProcessorBufferSize, JpegComponent component, bool smooth = false)
    {
        this.frame = frame;

        this.component = component;
        this.rawJpeg = rawJpeg;
        this.blockAreaSize = this.component.SubSamplingDivisors * 8;
        this.ColorBuffer = memoryAllocator.Allocate2DOveraligned<float>(
            postProcessorBufferSize.Width,
            postProcessorBufferSize.Height,
            this.blockAreaSize.Height);

        this.blockRowsPerStep = postProcessorBufferSize.Height / 8 / this.component.SubSamplingDivisors.Height;

        if (smooth && IsSmoothed(this.component.SubSamplingDivisors))
        {
            this.smoothHorizontal = this.component.SubSamplingDivisors.Width == 2;
            this.smoothVertical = this.component.SubSamplingDivisors.Height == 2;
        }

        if (GetRowDelay(frame, smooth) > 0)
        {
            try
            {
                this.carriedRow = memoryAllocator.Allocate<float>(postProcessorBufferSize.Width);
            }
            catch
            {
                this.ColorBuffer.Dispose();
                throw;
            }
        }
    }

    /// <summary>
    /// Gets the temporary working buffer of color values.
    /// </summary>
    public Buffer2D<float> ColorBuffer { get; }

    /// <summary>
    /// Gets how many pixel rows the conversion of a frame runs behind its strides. It is 1 when a component is
    /// interpolated down its columns, because the last row of a stride then needs the first row of the next stride.
    /// </summary>
    public static int GetRowDelay(JpegFrame frame, bool smooth)
    {
        if (smooth)
        {
            foreach (JpegComponent component in frame.Components)
            {
                if (IsSmoothed(component.SubSamplingDivisors) && component.SubSamplingDivisors.Height == 2)
                {
                    return 1;
                }
            }
        }

        return 0;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.ColorBuffer.Dispose();
        this.carriedRow?.Dispose();
    }

    /// <summary>
    /// Convert raw spectral DCT data to color data and copy it to the color buffer <see cref="ColorBuffer"/>.
    /// </summary>
    /// <param name="spectralStep">Spectral stride index.</param>
    /// <param name="pixelRow">The pixel row of the image that the stride starts at.</param>
    public void CopyBlocksToColorBuffer(int spectralStep, int pixelRow)
    {
        if (this.carriedRow != null && pixelRow > 0)
        {
            // The converter leaves the last row of a stride alone until the next stride, which is this one.
            this.ColorBuffer.DangerousGetRowSpan(this.ColorBuffer.Height - 1).CopyTo(this.carriedRow.GetSpan());
        }

        Buffer2D<Block8x8> spectralBuffer = this.component.SpectralBlocks;

        float maximumValue = this.frame.MaxColorChannelValue;

        int destAreaStride = this.ColorBuffer.Width;

        int yBlockStart = spectralStep * this.blockRowsPerStep;

        Size subSamplingDivisors = this.component.SubSamplingDivisors;

        // A file that defines the table only after the scans of the component is not valid, but it still loads.
        Block8x8F dequantTable = this.component.QuantizationTable ?? this.rawJpeg.QuantizationTables[this.component.QuantizationTableIndex];
        Block8x8F workspaceBlock = default;

        for (int y = 0; y < this.blockRowsPerStep; y++)
        {
            int yBuffer = y * this.blockAreaSize.Height;

            Span<float> colorBufferRow = this.ColorBuffer.DangerousGetRowSpan(yBuffer);
            Span<Block8x8> blockRow = spectralBuffer.DangerousGetRowSpan(yBlockStart + y);

            for (int xBlock = 0; xBlock < spectralBuffer.Width; xBlock++)
            {
                // Integer to float
                workspaceBlock.LoadFrom(ref blockRow[xBlock]);

                // Dequantize
                workspaceBlock.MultiplyInPlace(ref dequantTable);

                // Convert from spectral to color
                FastFloatingPointDCT.TransformIDCT(ref workspaceBlock);

                // To conform better to libjpeg we actually NEED TO loose precision here.
                // This is because they store blocks as Int16 between all the operations.
                // To be "more accurate", we need to emulate this by rounding!
                workspaceBlock.NormalizeColorsAndRoundInPlace(maximumValue);

                // Write to color buffer acording to sampling factors
                int xColorBufferStart = xBlock * this.blockAreaSize.Width;
                workspaceBlock.ScaledCopyTo(
                    ref colorBufferRow[xColorBufferStart],
                    destAreaStride,
                    subSamplingDivisors.Width,
                    subSamplingDivisors.Height);
            }
        }

        if (this.smoothHorizontal || this.smoothVertical)
        {
            this.Smooth(pixelRow);
        }
    }

    public void ClearSpectralBuffers()
    {
        Buffer2D<Block8x8> spectralBlocks = this.component.SpectralBlocks;
        for (int i = 0; i < spectralBlocks.Height; i++)
        {
            spectralBlocks.DangerousGetRowSpan(i).Clear();
        }
    }

    /// <summary>
    /// Gets a row of color values.
    /// </summary>
    /// <param name="row">The row of the stride. In a frame with a row delay, -1 is the last row of the stride before.</param>
    public Span<float> GetColorBufferRowSpan(int row) =>
        row < 0 ? this.carriedRow.GetSpan() : this.ColorBuffer.DangerousGetRowSpan(row);

    /// <summary>
    /// A component is interpolated when it is stored at half the width, half the height or both. At other ratios
    /// libjpeg repeats the samples too, on both axes.
    /// </summary>
    private static bool IsSmoothed(Size subSamplingDivisors)
        => subSamplingDivisors is { Width: 2, Height: 1 or 2 } or { Width: 1, Height: 2 };

    /// <summary>
    /// Turns the repeated samples of the stride into a triangle filter of the stored samples.
    /// </summary>
    /// <remarks>
    /// JFIF puts a stored sample at the centre of the two pixels it covers on a halved axis. A pixel is then 1/4 of
    /// a sample away from its own stored sample and 3/4 away from the next one on its side, so it takes 3/4 of the
    /// first and 1/4 of the second. In the repeated samples that neighbour is the adjacent sample, so the pixels
    /// 2j - 1 and 2j blend with each other, and the first and the last pixel of the image keep their sample when
    /// they have no partner. Samples outside the image are padding and take no part. Every result is a sum of
    /// 16 parts of integers, which a float holds exactly, so the order of the operations does not change it.
    /// </remarks>
    private void Smooth(int pixelRow)
    {
        int width = this.frame.PixelWidth;
        int rows = Math.Min(this.ColorBuffer.Height, this.frame.PixelHeight - pixelRow);

        if (this.smoothHorizontal)
        {
            for (int y = 0; y < rows; y++)
            {
                BlendPairsInRow(this.ColorBuffer.DangerousGetRowSpan(y).Slice(0, width));
            }
        }

        if (this.smoothVertical)
        {
            // The partner of the first row is the carried row, which the stride before interpolated along its length.
            for (int y = pixelRow == 0 ? 2 : 0; y < rows; y += 2)
            {
                Span<float> above = y == 0 ? this.carriedRow.GetSpan() : this.ColorBuffer.DangerousGetRowSpan(y - 1);
                BlendRows(above.Slice(0, width), this.ColorBuffer.DangerousGetRowSpan(y).Slice(0, width));
            }
        }
    }

    /// <summary>
    /// Replaces each sample of both rows with 3/4 of itself plus 1/4 of the sample in the other row.
    /// </summary>
    private static void BlendRows(Span<float> first, Span<float> second)
    {
        ref float firstBase = ref MemoryMarshal.GetReference(first);
        ref float secondBase = ref MemoryMarshal.GetReference(second);
        int x = 0;

        if (Vector.IsHardwareAccelerated)
        {
            var three = new Vector<float>(3F);
            var quarter = new Vector<float>(0.25F);
            for (; x <= first.Length - Vector<float>.Count; x += Vector<float>.Count)
            {
                ref Vector<float> a = ref Unsafe.As<float, Vector<float>>(ref Unsafe.Add(ref firstBase, x));
                ref Vector<float> b = ref Unsafe.As<float, Vector<float>>(ref Unsafe.Add(ref secondBase, x));
                Vector<float> blended = ((a * three) + b) * quarter;
                b = ((b * three) + a) * quarter;
                a = blended;
            }
        }

        for (; x < first.Length; x++)
        {
            float a = Unsafe.Add(ref firstBase, x);
            float b = Unsafe.Add(ref secondBase, x);
            Unsafe.Add(ref firstBase, x) = ((a * 3F) + b) * 0.25F;
            Unsafe.Add(ref secondBase, x) = ((b * 3F) + a) * 0.25F;
        }
    }

    /// <summary>
    /// Replaces each sample of the pairs (1, 2), (3, 4) and so on with 3/4 of itself plus 1/4 of its partner.
    /// </summary>
    private static void BlendPairsInRow(Span<float> row)
    {
        ref float rowBase = ref MemoryMarshal.GetReference(row);
        int x = 1;

#if NETCOREAPP3_0_OR_GREATER
        if (Avx.IsSupported)
        {
            var three = Vector256.Create(3F);
            var quarter = Vector256.Create(0.25F);

            // A vector that starts at an odd index holds four whole pairs, and the permutation swaps the samples of each.
            for (; x + Vector256<float>.Count <= row.Length; x += Vector256<float>.Count)
            {
                ref Vector256<float> samples = ref Unsafe.As<float, Vector256<float>>(ref Unsafe.Add(ref rowBase, x));
                Vector256<float> partners = Avx.Permute(samples, 0b_10_11_00_01);
                samples = Avx.Multiply(Avx.Add(Avx.Multiply(samples, three), partners), quarter);
            }
        }
#endif

        for (; x + 1 < row.Length; x += 2)
        {
            float a = Unsafe.Add(ref rowBase, x);
            float b = Unsafe.Add(ref rowBase, x + 1);
            Unsafe.Add(ref rowBase, x) = ((a * 3F) + b) * 0.25F;
            Unsafe.Add(ref rowBase, x + 1) = ((b * 3F) + a) * 0.25F;
        }
    }
}
