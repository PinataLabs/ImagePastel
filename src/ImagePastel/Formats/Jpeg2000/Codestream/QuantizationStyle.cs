// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>The QCD or QCC parameters of one tile-component (T.800 A.6.4): guard bits and a step size per sub-band.</summary>
internal sealed class QuantizationStyle
{
    private const int NoQuantization = 0;
    private const int ScalarDerived = 1;
    private const int ScalarExpounded = 2;

    private readonly int style;
    private readonly int[] exponents;
    private readonly int[] mantissas;

    private QuantizationStyle(int style, int guardBits, int[] exponents, int[] mantissas)
    {
        this.style = style;
        this.GuardBits = guardBits;
        this.exponents = exponents;
        this.mantissas = mantissas;
    }

    public int GuardBits { get; }

    /// <summary>Reads <c>Sqcd</c> and the step sizes, which run to the end of the segment.</summary>
    public static QuantizationStyle Read(ref BigEndianReader reader)
    {
        int header = reader.ReadByte();
        int style = header & 0x1F;
        int guardBits = header >> 5;
        if (style > ScalarExpounded)
        {
            throw new InvalidImageContentException("The JPEG 2000 codestream declares an unknown quantization style.");
        }

        int count = style == NoQuantization ? reader.Remaining : style == ScalarDerived ? 1 : reader.Remaining / 2;
        if (count == 0)
        {
            throw new InvalidImageContentException("The JPEG 2000 quantization marker segment holds no step size.");
        }

        int[] exponents = new int[count];
        int[] mantissas = new int[count];
        for (int i = 0; i < count; i++)
        {
            if (style == NoQuantization)
            {
                exponents[i] = reader.ReadByte() >> 3;
            }
            else
            {
                int value = reader.ReadUInt16();
                exponents[i] = value >> 11;
                mantissas[i] = value & 0x7FF;
            }
        }

        return new QuantizationStyle(style, guardBits, exponents, mantissas);
    }

    /// <summary>Gets the exponent and mantissa of a sub-band's step size.</summary>
    /// <param name="resolution">The resolution level the sub-band belongs to.</param>
    /// <param name="orientation">The sub-band's orientation.</param>
    public (int Exponent, int Mantissa) StepSize(int resolution, SubbandOrientation orientation)
    {
        if (this.style == ScalarDerived)
        {
            // T.800 E.1.1.1 equation E-5: every sub-band derives its exponent from the LL band's.
            return (Math.Max(0, this.exponents[0] - Math.Max(0, resolution - 1)), this.mantissas[0]);
        }

        int index = resolution == 0 ? 0 : (3 * (resolution - 1)) + (int)orientation;
        if (index >= this.exponents.Length)
        {
            throw new InvalidImageContentException("The JPEG 2000 quantization marker segment has fewer step sizes than the tile-component has sub-bands.");
        }

        return (this.exponents[index], this.mantissas[index]);
    }
}
