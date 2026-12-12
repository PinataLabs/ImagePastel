// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// Hamilton-Adams demosaicing: green is interpolated along the direction with the smaller gradient, and red and
/// blue are interpolated as differences from green.
/// </summary>
/// <remarks>
/// The equations are those of J. F. Hamilton Jr. and J. E. Adams Jr., "Adaptive color plane interpolation in single
/// sensor color electronic camera", US patent 5,629,734 (Eastman Kodak, filed 1995, expired). Where the patent
/// leaves a tie to a default, this code averages the two directions. Pixels outside the planes are read as a
/// mirror image about the edge pixel, which keeps the colour of every photosite.
/// </remarks>
internal sealed class HamiltonAdamsDemosaicer : IRawDemosaicer
{
    private const int RowBand = 32;
    private const int Red = 0;
    private const int Green = 1;
    private const int Blue = 2;

    public static HamiltonAdamsDemosaicer Instance { get; } = new();

    /// <inheritdoc/>
    public void Demosaic(RawRgbPlanes planes, CfaPattern pattern, CancellationToken cancellationToken)
    {
        InterpolateGreen(planes, pattern, cancellationToken);
        InterpolateChromaAtGreen(planes, pattern, cancellationToken);
        InterpolateChromaAtChroma(planes, pattern, cancellationToken);
    }

    // Green at a red or blue photosite. A is the colour measured there, laid out as in the patent:
    //        A1
    //   A3   A5   A7     with G2, G4, G6, G8 the greens next to A5, and A1, A3, A7, A9 two photosites away.
    //        A9
    private static void InterpolateGreen(RawRgbPlanes planes, CfaPattern pattern, CancellationToken cancellationToken)
    {
        int width = planes.Width;
        int height = planes.Height;
        Buffer2D<float> green = planes.Plane(Green);
        for (int y = 0; y < height; y++)
        {
            ThrowIfCancelled(y, cancellationToken);

            int first = pattern.ColorAt(y, 0) == CfaColor.Green ? 1 : 0;
            CfaColor color = pattern.ColorAt(y, first);
            Buffer2D<float> chroma = planes.Plane(color == CfaColor.Red ? Red : Blue);

            Span<float> g = green.DangerousGetRowSpan(y);
            ReadOnlySpan<float> gAbove = green.DangerousGetRowSpan(Mirror(y - 1, height));
            ReadOnlySpan<float> gBelow = green.DangerousGetRowSpan(Mirror(y + 1, height));
            ReadOnlySpan<float> a = chroma.DangerousGetRowSpan(y);
            ReadOnlySpan<float> aAbove = chroma.DangerousGetRowSpan(Mirror(y - 2, height));
            ReadOnlySpan<float> aBelow = chroma.DangerousGetRowSpan(Mirror(y + 2, height));

            for (int x = first; x < width; x += 2)
            {
                int left = Mirror(x - 1, width);
                int right = Mirror(x + 1, width);
                float a5 = a[x];
                float horizontal = (-a[Mirror(x - 2, width)]) + (2 * a5) - a[Mirror(x + 2, width)];
                float vertical = (-aAbove[x]) + (2 * a5) - aBelow[x];
                float g4 = g[left];
                float g6 = g[right];
                float g2 = gAbove[x];
                float g8 = gBelow[x];

                float dh = MathF.Abs(horizontal) + MathF.Abs(g4 - g6);
                float dv = MathF.Abs(vertical) + MathF.Abs(g2 - g8);
                if (dh < dv)
                {
                    g[x] = ((g4 + g6) / 2) + (horizontal / 4);
                }
                else if (dv < dh)
                {
                    g[x] = ((g2 + g8) / 2) + (vertical / 4);
                }
                else
                {
                    g[x] = ((g2 + g4 + g6 + g8) / 4) + ((horizontal + vertical) / 8);
                }
            }
        }
    }

    // Red and blue at a green photosite: each has two measured neighbours, in its row or in its column,
    // and the green difference across them corrects their mean (the patent's cases 1 and 2).
    private static void InterpolateChromaAtGreen(RawRgbPlanes planes, CfaPattern pattern, CancellationToken cancellationToken)
    {
        int width = planes.Width;
        int height = planes.Height;
        Buffer2D<float> green = planes.Plane(Green);
        for (int y = 0; y < height; y++)
        {
            ThrowIfCancelled(y, cancellationToken);

            int first = pattern.ColorAt(y, 0) == CfaColor.Green ? 0 : 1;
            int above = Mirror(y - 1, height);
            int below = Mirror(y + 1, height);
            CfaColor inRow = pattern.ColorAt(y, first + 1);
            Buffer2D<float> rowChroma = planes.Plane(inRow == CfaColor.Red ? Red : Blue);
            Buffer2D<float> columnChroma = planes.Plane(inRow == CfaColor.Red ? Blue : Red);

            ReadOnlySpan<float> g = green.DangerousGetRowSpan(y);
            ReadOnlySpan<float> gAbove = green.DangerousGetRowSpan(above);
            ReadOnlySpan<float> gBelow = green.DangerousGetRowSpan(below);
            Span<float> inRowPlane = rowChroma.DangerousGetRowSpan(y);
            Span<float> inColumnPlane = columnChroma.DangerousGetRowSpan(y);
            ReadOnlySpan<float> columnAbove = columnChroma.DangerousGetRowSpan(above);
            ReadOnlySpan<float> columnBelow = columnChroma.DangerousGetRowSpan(below);

            for (int x = first; x < width; x += 2)
            {
                int left = Mirror(x - 1, width);
                int right = Mirror(x + 1, width);
                float g5 = g[x];
                inRowPlane[x] = ((inRowPlane[left] + inRowPlane[right]) / 2) + (((2 * g5) - g[left] - g[right]) / 2);
                inColumnPlane[x] = ((columnAbove[x] + columnBelow[x]) / 2) + (((2 * g5) - gAbove[x] - gBelow[x]) / 2);
            }
        }
    }

    // Red at a blue photosite and blue at a red one: the four diagonal neighbours carry the colour, and the
    // diagonal with the smaller gradient wins (the patent's case 3, with its classifiers DN and DP).
    private static void InterpolateChromaAtChroma(RawRgbPlanes planes, CfaPattern pattern, CancellationToken cancellationToken)
    {
        int width = planes.Width;
        int height = planes.Height;
        Buffer2D<float> green = planes.Plane(Green);
        for (int y = 0; y < height; y++)
        {
            ThrowIfCancelled(y, cancellationToken);

            int first = pattern.ColorAt(y, 0) == CfaColor.Green ? 1 : 0;
            CfaColor here = pattern.ColorAt(y, first);
            Buffer2D<float> other = planes.Plane(here == CfaColor.Red ? Blue : Red);

            int above = Mirror(y - 1, height);
            int below = Mirror(y + 1, height);
            ReadOnlySpan<float> g = green.DangerousGetRowSpan(y);
            ReadOnlySpan<float> gAbove = green.DangerousGetRowSpan(above);
            ReadOnlySpan<float> gBelow = green.DangerousGetRowSpan(below);
            ReadOnlySpan<float> aAbove = other.DangerousGetRowSpan(above);
            ReadOnlySpan<float> aBelow = other.DangerousGetRowSpan(below);
            Span<float> output = other.DangerousGetRowSpan(y);

            for (int x = first; x < width; x += 2)
            {
                int left = Mirror(x - 1, width);
                int right = Mirror(x + 1, width);
                float g5 = g[x];

                // Positions 1, 3, 7 and 9 of the patent's 3x3 neighbourhood: upper left, upper right,
                // lower left and lower right.
                float a1 = aAbove[left];
                float a3 = aAbove[right];
                float a7 = aBelow[left];
                float a9 = aBelow[right];
                float g1 = gAbove[left];
                float g3 = gAbove[right];
                float g7 = gBelow[left];
                float g9 = gBelow[right];

                float dn = MathF.Abs((-g1) + (2 * g5) - g9) + MathF.Abs(a1 - a9);
                float dp = MathF.Abs((-g3) + (2 * g5) - g7) + MathF.Abs(a3 - a7);
                if (dn < dp)
                {
                    output[x] = ((a1 + a9) / 2) + (((2 * g5) - g1 - g9) / 2);
                }
                else if (dp < dn)
                {
                    output[x] = ((a3 + a7) / 2) + (((2 * g5) - g3 - g7) / 2);
                }
                else
                {
                    output[x] = ((a1 + a3 + a7 + a9) / 4) + (((4 * g5) - g1 - g3 - g7 - g9) / 4);
                }
            }
        }
    }

    /// <summary>
    /// Reflects an index about the first and last pixel of a row or column. A reflection keeps the index's
    /// parity, so the mirrored photosite has the colour the unmirrored one would have had.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Mirror(int index, int length)
    {
        if ((uint)index < (uint)length)
        {
            return index;
        }

        while ((uint)index >= (uint)length)
        {
            index = index < 0 ? -index : (2 * (length - 1)) - index;
        }

        return index;
    }

    private static void ThrowIfCancelled(int row, CancellationToken cancellationToken)
    {
        if (row % RowBand == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
