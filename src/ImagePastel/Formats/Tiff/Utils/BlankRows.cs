// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Tiff.Utils;

/// <summary>
/// Fills the rows at the end of a band whose data is all zeros, such as the rows after the end of the data. They all
/// have the same pixels, so one of them is converted for the whole image, and the others are copies of it.
/// </summary>
/// <typeparam name="TPixel">The pixel format.</typeparam>
internal struct BlankRows<TPixel>
    where TPixel : unmanaged, IPixel<TPixel>
{
    private const int MaxStepBytes = 1024;

    private const int MaxStepPixels = 4096;

    private readonly Buffer2D<TPixel> pixels;

    private readonly int rowsPerBlock;

    private int? convertedRow;

    /// <summary>
    /// Initializes a new instance of the <see cref="BlankRows{TPixel}"/> struct.
    /// </summary>
    /// <param name="pixels">The pixels of the image.</param>
    /// <param name="rowsPerBlock">The number of rows in a block of data, which are converted together.</param>
    public BlankRows(Buffer2D<TPixel> pixels, int rowsPerBlock)
    {
        this.pixels = pixels;
        this.rowsPerBlock = rowsPerBlock;
        this.convertedRow = null;
    }

    /// <summary>
    /// Counts the rows of a band up to the last block that has a byte other than zero.
    /// </summary>
    /// <param name="data">The data of the band, or of one plane of it.</param>
    /// <param name="bytesPerBlock">The size (in bytes) of one row of blocks.</param>
    /// <param name="height">The number of rows in the band.</param>
    /// <returns>The number of rows.</returns>
    public int CountRowsWithData(ReadOnlySpan<byte> data, int bytesPerBlock, int height)
    {
        int blocks = (int)Numerics.DivideCeil((uint)height, (uint)this.rowsPerBlock);

        // Many narrow rows are compared at a time.
        int step = Math.Max(MaxStepBytes / bytesPerBlock, 1);
        while (step > 1 && blocks >= step && TiffUtils.IsFilledWith(data.Slice((blocks - step) * bytesPerBlock, step * bytesPerBlock), 0))
        {
            blocks -= step;
        }

        while (blocks > 0 && TiffUtils.IsFilledWith(data.Slice((blocks - 1) * bytesPerBlock, bytesPerBlock), 0))
        {
            blocks--;
        }

        return Math.Min(blocks * this.rowsPerBlock, height);
    }

    /// <summary>
    /// Gets the number of rows of a band to convert before the call to <see cref="Fill"/>.
    /// </summary>
    /// <param name="rowsWithData">The number of rows up to the last one with data.</param>
    /// <param name="height">The number of rows in the band.</param>
    /// <returns>The number of rows.</returns>
    public int GetRowsToConvert(int rowsWithData, int height)
        => this.convertedRow is null ? Math.Min(rowsWithData + this.rowsPerBlock, height) : rowsWithData;

    /// <summary>
    /// Fills the rows of a band after the last one with data.
    /// </summary>
    /// <param name="top">The first row of the band.</param>
    /// <param name="rowsWithData">The number of rows up to the last one with data.</param>
    /// <param name="height">The number of rows in the band.</param>
    public void Fill(int top, int rowsWithData, int height)
    {
        if (rowsWithData == height)
        {
            return;
        }

        int firstRow = top + this.GetRowsToConvert(rowsWithData, height);
        this.convertedRow ??= top + rowsWithData;
        Span<TPixel> source = this.pixels.DangerousGetRowSpan(this.convertedRow.Value);

        // Many narrow rows are copied at a time.
        int maxCopy = Math.Max(MaxStepPixels / source.Length, 1) * source.Length;
        long position = (long)firstRow * source.Length;
        long end = (long)(top + height) * source.Length;
        while (position < end)
        {
            Span<TPixel> target = this.pixels.FastMemoryGroup.GetRemainingSliceOfBuffer(position);
            target = target.Slice(0, (int)Math.Min(target.Length, end - position));
            position += target.Length;
            source.CopyTo(target);
            for (int filled = source.Length; filled < target.Length;)
            {
                int length = Math.Min(Math.Min(filled, maxCopy), target.Length - filled);
                target.Slice(0, length).CopyTo(target.Slice(filled));
                filled += length;
            }
        }
    }
}
