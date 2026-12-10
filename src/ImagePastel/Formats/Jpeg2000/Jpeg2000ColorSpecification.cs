// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>One colour specification (<c>colr</c>) box.</summary>
public sealed class Jpeg2000ColorSpecification
{
    internal Jpeg2000ColorSpecification(Jpeg2000ColorMethod method, sbyte precedence, byte approximation, uint enumeratedColorSpace, byte[] data)
    {
        this.Method = method;
        this.Precedence = precedence;
        this.Approximation = approximation;
        this.EnumeratedColorSpace = enumeratedColorSpace;
        this.Data = data;
    }

    /// <summary>Gets the method.</summary>
    public Jpeg2000ColorMethod Method { get; }

    /// <summary>Gets the precedence. Zero in JP2.</summary>
    public sbyte Precedence { get; }

    /// <summary>Gets the colour space approximation. Zero in JP2.</summary>
    public byte Approximation { get; }

    /// <summary>
    /// Gets the enumerated colour space (<c>EnumCS</c>), such as 16 for sRGB, 17 for greyscale, 18 for sYCC or 12
    /// for CMYK, when <see cref="Method"/> is <see cref="Jpeg2000ColorMethod.Enumerated"/>; otherwise 0.
    /// </summary>
    public uint EnumeratedColorSpace { get; }

    /// <summary>
    /// Gets the ICC profile bytes for the ICC methods, the vendor bytes for <see cref="Jpeg2000ColorMethod.Vendor"/>,
    /// or any parameters that follow an enumerated colour space, such as those of CIELab. Empty when there are none.
    /// </summary>
    public ReadOnlyMemory<byte> Data { get; }
}
