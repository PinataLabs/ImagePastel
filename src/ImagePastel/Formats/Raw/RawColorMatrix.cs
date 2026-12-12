// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// A 3x3 matrix, stored by rows and applied to a column vector.
/// </summary>
internal readonly struct RawColorMatrix
{
    private readonly float m11;
    private readonly float m12;
    private readonly float m13;
    private readonly float m21;
    private readonly float m22;
    private readonly float m23;
    private readonly float m31;
    private readonly float m32;
    private readonly float m33;

    public RawColorMatrix(float m11, float m12, float m13, float m21, float m22, float m23, float m31, float m32, float m33)
    {
        this.m11 = m11;
        this.m12 = m12;
        this.m13 = m13;
        this.m21 = m21;
        this.m22 = m22;
        this.m23 = m23;
        this.m31 = m31;
        this.m32 = m32;
        this.m33 = m33;
    }

    public static RawColorMatrix Identity => new(1, 0, 0, 0, 1, 0, 0, 0, 1);

    internal double[] ToRowMajor() => new double[] { this.m11, this.m12, this.m13, this.m21, this.m22, this.m23, this.m31, this.m32, this.m33 };
}
