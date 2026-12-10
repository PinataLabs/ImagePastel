// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Transform;

/// <summary>The inverse multiple component transforms of T.800 Annex G, on a tile's first three components.</summary>
internal static class ComponentTransform
{
    /// <summary>The inverse reversible component transform (T.800 G.2.2), in place.</summary>
    public static void InverseReversible(Span<int> c0, Span<int> c1, Span<int> c2)
    {
        for (int i = 0; i < c0.Length; i++)
        {
            int green = c0[i] - ((c2[i] + c1[i]) >> 2);
            int red = c2[i] + green;
            int blue = c1[i] + green;
            c0[i] = red;
            c1[i] = green;
            c2[i] = blue;
        }
    }

    /// <summary>The inverse irreversible component transform (T.800 G.3.2), in place.</summary>
    public static void InverseIrreversible(Span<float> c0, Span<float> c1, Span<float> c2)
    {
        for (int i = 0; i < c0.Length; i++)
        {
            float luma = c0[i];
            float blueDifference = c1[i];
            float redDifference = c2[i];
            c0[i] = luma + (1.402f * redDifference);
            c1[i] = luma - (0.34413f * blueDifference) - (0.71414f * redDifference);
            c2[i] = luma + (1.772f * blueDifference);
        }
    }
}
