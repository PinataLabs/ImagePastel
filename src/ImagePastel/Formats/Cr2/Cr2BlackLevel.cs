// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Measures the black level of a CR2 raw mosaic from its masked border.
/// </summary>
internal static class Cr2BlackLevel
{
    /// <summary>
    /// Measures the black level at each place of the CFA block.
    /// </summary>
    /// <param name="samples">The whole sensor.</param>
    /// <param name="sensorInfo">The sensor information of the file.</param>
    /// <returns>
    /// The black level. It is zero at a place that has no masked photosite, which leaves that place as it is.
    /// </returns>
    public static CfaBlackLevel Measure(Buffer2D<ushort> samples, Cr2SensorInfo sensorInfo)
    {
        Rectangle activeArea = sensorInfo.ActiveArea;
        Rectangle masked = GetMaskedArea(sensorInfo);

        // One sum per masked column for each of the two rows of the CFA block.
        long[][] sums = { new long[masked.Width], new long[masked.Width] };
        int[] rowCounts = new int[2];
        for (int y = masked.Top; y < masked.Bottom; y++)
        {
            int blockRow = (y - activeArea.Top) & 1;
            rowCounts[blockRow]++;
            long[] rowSums = sums[blockRow];
            ReadOnlySpan<ushort> row = samples.DangerousGetRowSpan(y).Slice(masked.Left, masked.Width);
            for (int x = 0; x < row.Length; x++)
            {
                rowSums[x] += row[x];
            }
        }

        Span<float> levels = stackalloc float[CfaPosition.Count];
        var columnMeans = new List<float>(masked.Width);
        for (int blockRow = 0; blockRow < 2; blockRow++)
        {
            for (int blockColumn = 0; blockColumn < 2; blockColumn++)
            {
                columnMeans.Clear();
                for (int x = 0; x < masked.Width && rowCounts[blockRow] > 0; x++)
                {
                    if (((masked.Left + x - activeArea.Left) & 1) == blockColumn)
                    {
                        columnMeans.Add(sums[blockRow][x] / (float)rowCounts[blockRow]);
                    }
                }

                levels[CfaPosition.IndexOf(blockRow, blockColumn)] = Median(columnMeans);
            }
        }

        return new CfaBlackLevel(levels[0], levels[1], levels[2], levels[3]);
    }

    /// <summary>
    /// Chooses the photosites that measure the black level: the black mask the camera names, or else the
    /// columns to the left of the active area, on the rows of the active area.
    /// </summary>
    /// <remarks>
    /// The rows above and below the active area are left out because they are not all black: on the 40D
    /// sample the first three rows of the sensor have means near 8200, 3265 and 1049 against a black level
    /// of 1024, and the 350D, 1000D, 450D and 50D samples have such rows too.
    /// </remarks>
    private static Rectangle GetMaskedArea(Cr2SensorInfo sensorInfo)
    {
        Rectangle activeArea = sensorInfo.ActiveArea;
        Rectangle blackMask = sensorInfo.BlackMask;
        if (blackMask.Width > 0 && blackMask.Height > 0 && !blackMask.IntersectsWith(activeArea))
        {
            return blackMask;
        }

        return new Rectangle(0, activeArea.Top, activeArea.Left, activeArea.Height);
    }

    /// <summary>
    /// Takes the median of the column means, because the columns next to the active area receive light:
    /// on the 40D sample the active area starts at column 40 and the columns from 30 on are lit. Fewer
    /// than half of the border columns are lit on every sample, so the median is a masked column's mean.
    /// </summary>
    private static float Median(List<float> columnMeans)
    {
        if (columnMeans.Count == 0)
        {
            return 0;
        }

        columnMeans.Sort();
        return columnMeans[(columnMeans.Count - 1) / 2];
    }
}
