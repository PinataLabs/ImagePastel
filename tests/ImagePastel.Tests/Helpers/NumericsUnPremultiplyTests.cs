// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Helpers;

public class NumericsUnPremultiplyTests
{
    private static readonly float[] Colors = { 0F, -0F, 0.3F, 1F, -1F, float.Epsilon };

    private static readonly float[] Alphas = { 0F, -0F, 0.7F, 1F, float.Epsilon };

    [Fact]
    public void UnPremultiply_DividesExceptZeroByZero()
        => FeatureTestRunner.RunWithHwIntrinsicsFeature(
            RunTest,
            HwIntrinsics.AllowAll | HwIntrinsics.DisableAVX2 | HwIntrinsics.DisableHWIntrinsic);

    private static void RunTest()
    {
        Vector4[] source = (from w in Alphas from x in Colors from y in Colors from z in Colors select new Vector4(x, y, z, w)).ToArray();
        int[] expected = source.SelectMany(v => new[] { Divide(v.X, v.W), Divide(v.Y, v.W), Divide(v.Z, v.W), v.W }).Select(BitConverter.SingleToInt32Bits).ToArray();

        var single = (Vector4[])source.Clone();
        for (int i = 0; i < single.Length; i++)
        {
            Numerics.UnPremultiply(ref single[i]);
        }

        Assert.Equal(expected, ToBits(single));

        foreach (int length in new[] { 1, 2, 3, 4, 5, 8, 9, source.Length })
        {
            var spans = (Vector4[])source.Clone();
            for (int i = 0; i < spans.Length; i += length)
            {
                Numerics.UnPremultiply(spans.AsSpan(i, Math.Min(length, spans.Length - i)));
            }

            Assert.Equal(expected, ToBits(spans));
        }
    }

    private static float Divide(float color, float alpha) => color == 0 && alpha == 0 ? 0 : color / alpha;

    private static IEnumerable<int> ToBits(Vector4[] vectors)
        => vectors.SelectMany(v => new[] { v.X, v.Y, v.Z, v.W }).Select(BitConverter.SingleToInt32Bits);
}
