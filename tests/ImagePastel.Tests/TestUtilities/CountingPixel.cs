// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Numerics;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Tests.TestUtilities;

/// <summary>
/// An <see cref="Rgba32"/> pixel that counts the colors that a decoder converts on the current thread.
/// </summary>
internal struct CountingPixel : IPixel<CountingPixel>
{
    [ThreadStatic]
    public static int ConversionCount;

    public Rgba32 Value;

    public readonly PixelOperations<CountingPixel> CreatePixelOperations() => new();

    public readonly bool Equals(CountingPixel other) => this.Value == other.Value;

    public readonly Vector4 ToScaledVector4() => this.Value.ToScaledVector4();

    public readonly Vector4 ToVector4() => this.Value.ToVector4();

    public readonly void ToRgba32(ref Rgba32 dest) => dest = this.Value;

    public void FromScaledVector4(Vector4 vector)
    {
        ConversionCount++;
        this.Value.FromScaledVector4(vector);
    }

    public void FromVector4(Vector4 vector)
    {
        ConversionCount++;
        this.Value.FromVector4(vector);
    }

    public void FromArgb32(Argb32 source)
    {
        ConversionCount++;
        this.Value.FromArgb32(source);
    }

    public void FromBgra5551(Bgra5551 source)
    {
        ConversionCount++;
        this.Value.FromBgra5551(source);
    }

    public void FromBgr24(Bgr24 source)
    {
        ConversionCount++;
        this.Value.FromBgr24(source);
    }

    public void FromBgra32(Bgra32 source)
    {
        ConversionCount++;
        this.Value.FromBgra32(source);
    }

    public void FromAbgr32(Abgr32 source)
    {
        ConversionCount++;
        this.Value.FromAbgr32(source);
    }

    public void FromL8(L8 source)
    {
        ConversionCount++;
        this.Value.FromL8(source);
    }

    public void FromL16(L16 source)
    {
        ConversionCount++;
        this.Value.FromL16(source);
    }

    public void FromLa16(La16 source)
    {
        ConversionCount++;
        this.Value.FromLa16(source);
    }

    public void FromLa32(La32 source)
    {
        ConversionCount++;
        this.Value.FromLa32(source);
    }

    public void FromRgb24(Rgb24 source)
    {
        ConversionCount++;
        this.Value.FromRgb24(source);
    }

    public void FromRgba32(Rgba32 source)
    {
        ConversionCount++;
        this.Value.FromRgba32(source);
    }

    public void FromRgb48(Rgb48 source)
    {
        ConversionCount++;
        this.Value.FromRgb48(source);
    }

    public void FromRgba64(Rgba64 source)
    {
        ConversionCount++;
        this.Value.FromRgba64(source);
    }
}
