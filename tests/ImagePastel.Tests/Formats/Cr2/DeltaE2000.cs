// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.ColorSpaces;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>CIEDE2000 as given in Sharma, Wu and Dalal, "The CIEDE2000 Color-Difference Formula" (2005).</summary>
internal static class DeltaE2000
{
    public static double Between(CieLab first, CieLab second)
        => Between(first.L, first.A, first.B, second.L, second.A, second.B);

    public static double Between(double l1, double a1, double b1, double l2, double a2, double b2)
    {
        double c1 = Math.Sqrt((a1 * a1) + (b1 * b1));
        double c2 = Math.Sqrt((a2 * a2) + (b2 * b2));
        double cMean = (c1 + c2) / 2;
        double cMean7 = Math.Pow(cMean, 7);
        double g = 0.5 * (1 - Math.Sqrt(cMean7 / (cMean7 + Math.Pow(25, 7))));
        double a1p = (1 + g) * a1;
        double a2p = (1 + g) * a2;
        double c1p = Math.Sqrt((a1p * a1p) + (b1 * b1));
        double c2p = Math.Sqrt((a2p * a2p) + (b2 * b2));
        double h1p = HueDegrees(b1, a1p);
        double h2p = HueDegrees(b2, a2p);

        double dLp = l2 - l1;
        double dCp = c2p - c1p;
        double dhp = 0;
        if (c1p * c2p != 0)
        {
            dhp = h2p - h1p;
            if (dhp > 180)
            {
                dhp -= 360;
            }
            else if (dhp < -180)
            {
                dhp += 360;
            }
        }

        double dHp = 2 * Math.Sqrt(c1p * c2p) * Math.Sin(ToRadians(dhp / 2));

        double lpMean = (l1 + l2) / 2;
        double cpMean = (c1p + c2p) / 2;
        double hpMean = h1p + h2p;
        if (c1p * c2p != 0)
        {
            hpMean = Math.Abs(h1p - h2p) <= 180
                ? (h1p + h2p) / 2
                : (h1p + h2p < 360 ? (h1p + h2p + 360) / 2 : (h1p + h2p - 360) / 2);
        }

        double t = 1
            - (0.17 * Math.Cos(ToRadians(hpMean - 30)))
            + (0.24 * Math.Cos(ToRadians(2 * hpMean)))
            + (0.32 * Math.Cos(ToRadians((3 * hpMean) + 6)))
            - (0.20 * Math.Cos(ToRadians((4 * hpMean) - 63)));
        double dTheta = 30 * Math.Exp(-Math.Pow((hpMean - 275) / 25, 2));
        double cpMean7 = Math.Pow(cpMean, 7);
        double rc = 2 * Math.Sqrt(cpMean7 / (cpMean7 + Math.Pow(25, 7)));
        double lOffset = Math.Pow(lpMean - 50, 2);
        double sl = 1 + (0.015 * lOffset / Math.Sqrt(20 + lOffset));
        double sc = 1 + (0.045 * cpMean);
        double sh = 1 + (0.015 * cpMean * t);
        double rt = -Math.Sin(ToRadians(2 * dTheta)) * rc;

        double l = dLp / sl;
        double c = dCp / sc;
        double h = dHp / sh;
        return Math.Sqrt((l * l) + (c * c) + (h * h) + (rt * c * h));
    }

    private static double HueDegrees(double b, double ap)
    {
        if (b == 0 && ap == 0)
        {
            return 0;
        }

        double degrees = Math.Atan2(b, ap) * 180 / Math.PI;
        return degrees < 0 ? degrees + 360 : degrees;
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180;
}
