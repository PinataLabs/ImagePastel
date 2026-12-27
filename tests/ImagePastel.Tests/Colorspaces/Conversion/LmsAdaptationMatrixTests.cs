// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Numerics;
using PinataLabs.ImagePastel.ColorSpaces.Conversion;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Colorspaces.Conversion;

/// <summary>
/// The published matrices are normalized so that a reference white gives three equal cone responses of 1.
/// A wrong digit breaks this, although white still adapts to white.
/// </summary>
[Trait("Color", "Conversion")]
public class LmsAdaptationMatrixTests
{
    private static readonly Vector3 EqualEnergy = Vector3.One;

    private static readonly Vector3 D65 = new(0.95047F, 1F, 1.08883F);

    [Fact]
    public void VonKriesHPEAdjusted_IsNormalizedToD65() => AssertUnitResponse(D65, LmsAdaptationMatrix.VonKriesHPEAdjusted);

    [Fact]
    public void VonKriesHPE_IsNormalizedToEqualEnergy() => AssertUnitResponse(EqualEnergy, LmsAdaptationMatrix.VonKriesHPE);

    [Fact]
    public void Bradford_IsNormalizedToEqualEnergy() => AssertUnitResponse(EqualEnergy, LmsAdaptationMatrix.Bradford);

    [Fact]
    public void BradfordSharp_IsNormalizedToEqualEnergy() => AssertUnitResponse(EqualEnergy, LmsAdaptationMatrix.BradfordSharp);

    [Fact]
    public void CMCCAT2000_IsNormalizedToEqualEnergy() => AssertUnitResponse(EqualEnergy, LmsAdaptationMatrix.CMCCAT2000);

    [Fact]
    public void CAT02_IsNormalizedToEqualEnergy() => AssertUnitResponse(EqualEnergy, LmsAdaptationMatrix.CAT02);

    private static void AssertUnitResponse(Vector3 white, Matrix4x4 matrix)
    {
        Vector3 response = Vector3.Transform(white, matrix);

        Assert.Equal(1F, response.X, 0.0005F);
        Assert.Equal(1F, response.Y, 0.0005F);
        Assert.Equal(1F, response.Z, 0.0005F);
    }
}
