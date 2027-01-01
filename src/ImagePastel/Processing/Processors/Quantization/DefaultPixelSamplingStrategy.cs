// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Processing.Processors.Quantization;

/// <summary>
/// A pixel sampling strategy that enumerates a limited amount of rows from different frames,
/// if the total number of pixels is over a threshold.
/// </summary>
public class DefaultPixelSamplingStrategy : IPixelSamplingStrategy
{
    // TODO: This value shall be determined by benchmarking.
    // A smaller value should likely work well, providing better perf.
    private const int DefaultMaximumPixels = 4096 * 4096;

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultPixelSamplingStrategy"/> class.
    /// </summary>
    public DefaultPixelSamplingStrategy()
        : this(DefaultMaximumPixels, 0.1)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultPixelSamplingStrategy"/> class.
    /// </summary>
    /// <param name="maximumPixels">The maximum number of pixels to process.</param>
    /// <param name="minimumScanRatio">
    /// Always scan at least this portion of total pixels within the image, from 0 to 1. With 0, only <paramref name="maximumPixels"/>
    /// limits the scan, but at least one row is always scanned. No ratio scans fewer rows than 0 does.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="maximumPixels"/> is not greater than 0, or <paramref name="minimumScanRatio"/> is less than 0, greater than 1 or NaN.
    /// </exception>
    public DefaultPixelSamplingStrategy(int maximumPixels, double minimumScanRatio)
    {
        Guard.MustBeGreaterThan(maximumPixels, 0, nameof(maximumPixels));
        Guard.MustBeBetweenOrEqualTo(minimumScanRatio, 0, 1, nameof(minimumScanRatio));
        this.MaximumPixels = maximumPixels;
        this.MinimumScanRatio = minimumScanRatio;
    }

    /// <summary>
    /// Gets the maximum number of pixels to process. (The threshold.)
    /// </summary>
    public long MaximumPixels { get; }

    /// <summary>
    /// Gets a value indicating: always scan at least this portion of total pixels within the image.
    /// The default is 0.1 (10%).
    /// </summary>
    public double MinimumScanRatio { get; }

    /// <inheritdoc />
    public IEnumerable<Buffer2DRegion<TPixel>> EnumeratePixelRegions<TPixel>(Image<TPixel> image)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        long maximumPixels = Math.Min(this.MaximumPixels, (long)image.Width * image.Height * image.Frames.Count);
        long maxNumberOfRows = maximumPixels / image.Width;
        long totalNumberOfRows = (long)image.Height * image.Frames.Count;

        if (totalNumberOfRows <= maxNumberOfRows)
        {
            // Enumerate all pixels
            foreach (ImageFrame<TPixel> frame in image.Frames)
            {
                yield return frame.PixelBuffer.GetRegion();
            }
        }
        else
        {
            double r = maxNumberOfRows / (double)totalNumberOfRows;

            // Use a rough approximation to make sure we don't leave out large contiguous regions:
            if (maxNumberOfRows > 200)
            {
                r = Math.Round(r, 2);
            }
            else
            {
                r = Math.Round(r, 1);
            }

            // The rows to scan without a minimum ratio. If the ratio rounds to zero, that is as many as the maximum allows.
            long numberOfRows = r == 0 ? Math.Max(1, maxNumberOfRows) : CountRows(new Rational(r));

            var ratio = new Rational(Math.Max(this.MinimumScanRatio, r)); // always visit the minimum defined portion of the image.

            long rowsOfRatio = CountRows(ratio);

            // The loop below takes adjacent rows of each group. In a group of more than 100 rows, that leaves out a large part of the image.
            if (ratio.Denominator > 100 || rowsOfRatio < numberOfRows)
            {
                // The ratio is exact only to a millionth, so its rows can be fewer than the minimum asks for.
                long minimumRows = (long)Math.Ceiling(totalNumberOfRows * this.MinimumScanRatio);
                numberOfRows = Math.Max(numberOfRows, Math.Max(rowsOfRatio, minimumRows));

                // Take one row from each of that many equal parts.
                double partSize = totalNumberOfRows / (double)numberOfRows;
                for (long i = 0; i < numberOfRows; i++)
                {
                    // Steps of the golden ratio vary the place within the part. A fixed place could give the same row of every frame.
                    double place = (0.5 + (i * 0.6180339887498949)) % 1;
                    yield return GetRow((long)((i * partSize) + (place * (partSize - 1))));
                }

                yield break;
            }

            for (long pos = 0; pos < totalNumberOfRows; pos++)
            {
                if (pos % ratio.Denominator < ratio.Numerator)
                {
                    yield return GetRow(pos);
                }
            }

            long CountRows(Rational ratio)
                => (totalNumberOfRows / ratio.Denominator * ratio.Numerator) + Math.Min(totalNumberOfRows % ratio.Denominator, ratio.Numerator);

            Buffer2DRegion<TPixel> GetRow(long pos)
            {
                int frameIdx = (int)(pos / image.Height);
                int y = (int)(pos % image.Height);
                return image.Frames[frameIdx].PixelBuffer.GetRegion(0, y, image.Width, 1);
            }
        }
    }
}
