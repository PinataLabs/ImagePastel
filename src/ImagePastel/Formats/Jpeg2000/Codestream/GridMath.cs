// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>The ceiling divisions that T.800 Annex B uses to map between grids.</summary>
internal static class GridMath
{
    public static long CeilingDivide(long value, long divisor) => (value + divisor - 1) / divisor;

    /// <summary>Divides by 2^<paramref name="shift"/> and rounds up. The value may be negative.</summary>
    public static long CeilingShift(long value, int shift) => (value + (1L << shift) - 1) >> shift;

    public static int FloorLog2(int value)
    {
        int log = 0;
        while ((value >>= 1) != 0)
        {
            log++;
        }

        return log;
    }
}
