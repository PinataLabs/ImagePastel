// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Numerics;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Turns the stored image of an sRAW or mRAW file into linear camera RGB, with the black level subtracted
/// and 1 as the saturation level, as <see cref="RawDeveloper"/> takes it after demosaicing.
/// </summary>
/// <remarks>
/// Every number here comes from the sample files (build/cr2-sraw.md), fitted against the output of
/// LibRaw 0.22.3 and checked against raw files of the same scenes.
/// </remarks>
internal static class Cr2SRawConverter
{
    private const int RowBand = 32;

    /// <summary>
    /// The highest luma that can be a clipped highlight. On the cameras with a sample, the stored image
    /// times <see cref="Cr2SRawColor.CameraScale"/> is in the counts of the camera's 14-bit raw mosaic.
    /// </summary>
    private const int MaxLuma = (1 << 14) - 1;

    /// <summary>
    /// How far a channel may lie from luma where a colour difference counts as colourless, as a share of the
    /// range from black to white. For each blown pixel of the measured files, the least coloured of the stored colour
    /// differences around it has a share of at most 0.076, and most blown pixels of the EOS-1D X Mark II have 0.063
    /// (build/cr2-sraw.md). The EOS 7D is the exception: its blown pixels keep a colour.
    /// </summary>
    private const float ColourlessTolerance = 1 / 12F;

    // Rows are red, green and blue; columns are luma, the blue difference and the red difference.
    // Residuals of the fit: at most 5.3 of 65535 on any sample.
    private static readonly float[] FullDifference =
    {
        1, 0, 1,
        1, -0.18992F, -0.49994F,
        1, 1, 0,
    };

    private static readonly float[] QuarterDifference =
    {
        1, 0.01283F, 5.59836F,
        1, -1.37654F, -2.86862F,
        1, 7.09112F, -0.02427F,
    };

    /// <summary>
    /// Gets the coefficients of a matrix.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <returns>Rows for red, green and blue, each of luma, the blue difference and the red difference.</returns>
    public static ReadOnlySpan<float> GetCoefficients(Cr2SRawMatrix matrix)
        => matrix == Cr2SRawMatrix.QuarterDifference ? QuarterDifference : FullDifference;

    /// <summary>
    /// Finds the luma at which the camera clipped the highlights.
    /// </summary>
    /// <remarks>
    /// The camera stores a blown highlight as one luma value with little or no colour: 13450 on the 5D Mark III
    /// sample, 12932 on the 50D sRAW sample and 12930 to 12932 on the 50D mRAW sample. That value is close
    /// to where the sensor saturates in a raw file of the same camera (13417 and 12117 to 12409 above
    /// black), so it is the saturation level of the developed image, as the clip of the photosites is for
    /// a mosaic.
    /// </remarks>
    /// <param name="image">The stored image.</param>
    /// <param name="activeArea">The active area.</param>
    /// <param name="color">How the file stores its colours.</param>
    /// <param name="allocator">The memory allocator.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The luma of white, which is above that of black.</returns>
    public static int DetectWhite(Cr2YccImage image, Rectangle activeArea, Cr2SRawColor color, MemoryAllocator allocator, CancellationToken cancellationToken)
    {
        var black = new CfaBlackLevel(color.LumaBlack, color.LumaBlack, color.LumaBlack, color.LumaBlack);
        int white = RawWhiteLevel.Detect(image.Luma, activeArea, black, MaxLuma, allocator, cancellationToken);
        return white < MaxLuma ? white : color.UnclippedWhite;
    }

    /// <summary>
    /// Converts the active area of the stored image.
    /// </summary>
    /// <remarks>
    /// A colour difference belongs to the left pixel of its pair, and in an mRAW file to the upper line of
    /// its pair. The pixels between take the mean of their two neighbours, and the last one repeats its
    /// neighbour. LibRaw 0.22.3 places them so. The 40D sample supports the horizontal placing on its own, for
    /// the blue difference: its detail follows the luma of the left pixel, not the right one. No sample
    /// shows the vertical placing.
    /// </remarks>
    /// <param name="image">The stored image.</param>
    /// <param name="activeArea">The active area, inside the image.</param>
    /// <param name="color">How the file stores its colours.</param>
    /// <param name="white">The luma of white, from <see cref="DetectWhite"/>.</param>
    /// <param name="allocator">The allocator, whose limits apply.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The planes, the size of the active area. The caller disposes them.</returns>
    /// <exception cref="InvalidMemoryOperationException">The planes are too large to allocate.</exception>
    public static RawRgbPlanes ToCameraRgb(
        Cr2YccImage image,
        Rectangle activeArea,
        Cr2SRawColor color,
        int white,
        MemoryAllocator allocator,
        CancellationToken cancellationToken)
    {
        ReadOnlySpan<float> m = GetCoefficients(color.Matrix);
        Vector3 scale = color.CameraScale / (white - color.LumaBlack);
        float tolerance = ColourlessTolerance * (white - color.LumaBlack);
        int chromaWidth = image.Cb.Width;

        RawRgbPlanes planes = RawRgbPlanes.Allocate(allocator, activeArea.Width, activeArea.Height);
        try
        {
            using IMemoryOwner<float> scratch = allocator.Allocate<float>(chromaWidth * 2);
            Span<float> cb = scratch.Memory.Span.Slice(0, chromaWidth);
            Span<float> cr = scratch.Memory.Span.Slice(chromaWidth, chromaWidth);

            for (int y = 0; y < activeArea.Height; y++)
            {
                if (y % RowBand == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                int row = activeArea.Y + y;
                ReadChromaRow(image.Cb, row, image.ChromaRowStep, color.ChromaZero, cb);
                ReadChromaRow(image.Cr, row, image.ChromaRowStep, color.ChromaZero, cr);

                ReadOnlySpan<ushort> luma = image.Luma.DangerousGetRowSpan(row).Slice(activeArea.X, activeArea.Width);
                Span<float> red = planes.Plane(0).DangerousGetRowSpan(y);
                Span<float> green = planes.Plane(1).DangerousGetRowSpan(y);
                Span<float> blue = planes.Plane(2).DangerousGetRowSpan(y);
                for (int x = 0; x < luma.Length; x++)
                {
                    int column = activeArea.X + x;
                    int left = column >> 1;
                    int right = Math.Min(left + (column & 1), chromaWidth - 1);
                    float blueDifference = (cb[left] + cb[right]) / 2;
                    float redDifference = (cr[left] + cr[right]) / 2;

                    float value = luma[x] - color.LumaBlack;
                    float r = (value + (m[1] * blueDifference) + (m[2] * redDifference)) * scale.X;
                    float g = (value + (m[4] * blueDifference) + (m[5] * redDifference)) * scale.Y;
                    float b = (value + (m[7] * blueDifference) + (m[8] * redDifference)) * scale.Z;

                    // The camera left no colour in a blown highlight, so the scaling that is undone above
                    // gives it one: a channel with a small factor stays below 1 and white balance cannot
                    // lift it to white. Every photosite of such a pixel was saturated, which is 1 or more. A bright
                    // pixel that has a colour is not blown.
                    if (luma[x] >= white && IsColourless(image, column, row, color.ChromaZero, m, tolerance))
                    {
                        r = Math.Max(r, 1);
                        g = Math.Max(g, 1);
                        b = Math.Max(b, 1);
                    }

                    red[x] = r;
                    green[x] = g;
                    blue[x] = b;
                }
            }

            return planes;
        }
        catch
        {
            planes.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Says whether any stored colour difference that a pixel takes its colour from is colourless. At the edge of
    /// a blown highlight the mean of them has a colour that is not the pixel's own.
    /// </summary>
    private static bool IsColourless(Cr2YccImage image, int column, int row, int zero, ReadOnlySpan<float> m, float tolerance)
    {
        int step = image.ChromaRowStep;
        int bottom = Math.Min((row + step - 1) / step, image.Cb.Height - 1);
        int right = Math.Min((column + 1) / 2, image.Cb.Width - 1);
        for (int y = row / step; y <= bottom; y++)
        {
            for (int x = column / 2; x <= right; x++)
            {
                int blueDifference = image.Cb[x, y] - zero;
                int redDifference = image.Cr[x, y] - zero;
                if (Math.Abs((m[1] * blueDifference) + (m[2] * redDifference)) <= tolerance
                    && Math.Abs((m[4] * blueDifference) + (m[5] * redDifference)) <= tolerance
                    && Math.Abs((m[7] * blueDifference) + (m[8] * redDifference)) <= tolerance)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Reads the colour differences of one image row, less the value of zero. A row between two stored
    /// rows is their mean, and the row after the last stored one repeats it.
    /// </summary>
    private static void ReadChromaRow(Buffer2D<ushort> plane, int row, int rowStep, int zero, Span<float> destination)
    {
        int stored = row / rowStep;
        ReadOnlySpan<ushort> upper = plane.DangerousGetRowSpan(stored);
        ReadOnlySpan<ushort> lower = row % rowStep == 0 ? upper : plane.DangerousGetRowSpan(Math.Min(stored + 1, plane.Height - 1));
        for (int x = 0; x < destination.Length; x++)
        {
            destination[x] = ((upper[x] + lower[x]) / 2F) - zero;
        }
    }
}
