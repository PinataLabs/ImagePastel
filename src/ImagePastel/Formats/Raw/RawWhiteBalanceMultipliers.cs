// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// The factors that scale the red, green and blue channels of a raw image so that a neutral surface comes out neutral.
/// </summary>
internal readonly struct RawWhiteBalanceMultipliers
{
    public RawWhiteBalanceMultipliers(float red, float green, float blue)
    {
        this.Red = red;
        this.Green = green;
        this.Blue = blue;
    }

    public float Red { get; }

    public float Green { get; }

    public float Blue { get; }

    internal bool IsValid => IsFactor(this.Red) && IsFactor(this.Green) && IsFactor(this.Blue);

    private static bool IsFactor(float value) => value > 0 && !float.IsInfinity(value);
}
