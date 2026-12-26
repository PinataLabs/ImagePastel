// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Numerics;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Helpers;

public class NumericsCubeRootTests
{
    [Fact]
    public void CubeRootOnXYZ_ReturnsTheCubeRootAndKeepsW()
        => FeatureTestRunner.RunWithHwIntrinsicsFeature(
            () =>
            {
                float[] values = { 0F, 1e-20F, 1e-6F, 0.5F, 1F, 8F, 1e30F };
                foreach (float value in values)
                {
                    // Each channel is tested on its own, next to channels with another value.
                    var vectors = new Vector4[] { new(value, 1, 1, 0.3F), new(1, value, 1, 0), new(1, 1, value, 1) };

                    Numerics.CubeRootOnXYZ(vectors);

                    // A value of 0 has a tolerance of 0.
                    float expected = MathF.Cbrt(value);
                    float tolerance = expected * 2e-5F;
                    Assert.InRange(vectors[0].X, expected - tolerance, expected + tolerance);
                    Assert.InRange(vectors[1].Y, expected - tolerance, expected + tolerance);
                    Assert.InRange(vectors[2].Z, expected - tolerance, expected + tolerance);
                    Assert.Equal(new[] { 0.3F, 0, 1 }, new[] { vectors[0].W, vectors[1].W, vectors[2].W });
                }
            },
            HwIntrinsics.AllowAll | HwIntrinsics.DisableHWIntrinsic);
}
