// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Tiff;

/// <summary>
/// One number of a TIFF entry of any numeric type.
/// </summary>
internal readonly struct EntryNumber
{
    public EntryNumber(long? integer, double real = double.NaN, bool isSingle = false, LongRational fraction = default)
    {
        this.Integer = integer;
        this.Real = real;
        this.IsSingle = isSingle;
        this.Fraction = fraction;
    }

    /// <summary>
    /// Gets the number as an integer, or null if it is not one.
    /// </summary>
    public long? Integer { get; }

    /// <summary>
    /// Gets the floating-point number, or NaN if the entry has another type.
    /// </summary>
    public double Real { get; }

    /// <summary>
    /// Gets a value indicating whether <see cref="Real"/> has single precision.
    /// </summary>
    public bool IsSingle { get; }

    /// <summary>
    /// Gets the numerator and the denominator as the file has them. The denominator is 0 if the entry has another type.
    /// </summary>
    public LongRational Fraction { get; }
}
