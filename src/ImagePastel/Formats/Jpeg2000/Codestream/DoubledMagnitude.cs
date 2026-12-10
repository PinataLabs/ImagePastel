// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// The form in which tier-1 hands coefficients to dequantization: twice the magnitude, so that bit 0 stands for
/// half a unit of the lowest bit-plane. A coefficient whose lower bit-planes were not decoded then sits at the
/// midpoint of the interval it is known to lie in (T.800 E.1.1.2).
/// </summary>
internal static class DoubledMagnitude
{
    /// <summary>Gets the doubled magnitude of a coefficient that becomes significant in a bit-plane: that bit set, plus half a unit.</summary>
    /// <param name="bitPlane">The bit-plane.</param>
    /// <returns>The doubled magnitude.</returns>
    public static int OfNewlySignificant(int bitPlane) => 3 << bitPlane;

    /// <summary>Gets the doubled-magnitude change that a refinement bit in a bit-plane makes: plus or minus half a unit of that bit-plane.</summary>
    /// <param name="bitPlane">The bit-plane.</param>
    /// <returns>The size of the change.</returns>
    public static int RefinementStep(int bitPlane) => 1 << bitPlane;

    /// <summary>Converts a signed doubled magnitude to the integer it reconstructs, dropping the half unit.</summary>
    /// <param name="doubled">The signed doubled magnitude.</param>
    /// <returns>The integer coefficient.</returns>
    public static int ToInteger(int doubled) => doubled / 2;
}
