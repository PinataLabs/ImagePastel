// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using Xunit;

namespace PinataLabs.ImagePastel.Tests;

/// <summary>
/// Tests the <see cref="SignedRational"/> struct.
/// </summary>
public class SignedRationalTests
{
    /// <summary>
    /// Tests the equality operators for equality.
    /// </summary>
    [Fact]
    public void AreEqual()
    {
        var r1 = new SignedRational(3, 2);
        var r2 = new SignedRational(3, 2);

        Assert.Equal(r1, r2);
        Assert.True(r1 == r2);

        var r3 = new SignedRational(7.55);
        var r4 = new SignedRational(755, 100);
        var r5 = new SignedRational(151, 20);

        Assert.Equal(r3, r4);
        Assert.Equal(r4, r5);
    }

    /// <summary>
    /// Tests the equality operators for inequality.
    /// </summary>
    [Fact]
    public void AreNotEqual()
    {
        var first = new SignedRational(0, 100);
        var second = new SignedRational(100, 100);

        Assert.NotEqual(first, second);
        Assert.True(first != second);
    }

    /// <summary>
    /// Tests whether the Rational constructor correctly assign properties.
    /// </summary>
    [Fact]
    public void ConstructorAssignsProperties()
    {
        var rational = new SignedRational(7, -55);
        Assert.Equal(7, rational.Numerator);
        Assert.Equal(-55, rational.Denominator);

        rational = new SignedRational(-755, 100);
        Assert.Equal(-151, rational.Numerator);
        Assert.Equal(20, rational.Denominator);

        rational = new SignedRational(-755, -100, false);
        Assert.Equal(-755, rational.Numerator);
        Assert.Equal(-100, rational.Denominator);

        rational = new SignedRational(-151, -20);
        Assert.Equal(-151, rational.Numerator);
        Assert.Equal(-20, rational.Denominator);

        rational = new SignedRational(-7.55);
        Assert.Equal(-151, rational.Numerator);
        Assert.Equal(20, rational.Denominator);

        rational = new SignedRational(7);
        Assert.Equal(7, rational.Numerator);
        Assert.Equal(1, rational.Denominator);
    }

    [Theory]
    [InlineData(100, 1)]
    [InlineData(-100, 1)]
    [InlineData(-1, 1)]
    [InlineData(1, 1)]
    [InlineData(0, 0)]
    public void NumeratorZero_IsZeroUnlessTheDenominatorIsZero(int denominator, int expectedDenominator)
    {
        var rational = new SignedRational(0, denominator);

        Assert.Equal(0, rational.Numerator);
        Assert.Equal(expectedDenominator, rational.Denominator);
    }

    [Fact]
    public void NegativeZero_IsZero()
    {
        var zero = new SignedRational(0, 1, false);

        Assert.Equal(zero, new SignedRational(-0d));
        Assert.Equal(zero, new SignedRational(-0d, true));
    }

    [Theory]
    [InlineData(-96, false, -96, 1)]
    [InlineData(-1 / 3d, false, -1, 3)]
    [InlineData(-1 / 8000d, true, -1, 8000)]
    [InlineData(-118.11, true, -11811, 100)]
    [InlineData(-21474836.47, false, -2147483647, 100)]
    [InlineData(int.MaxValue, false, int.MaxValue, 1)]
    [InlineData(int.MinValue, false, int.MinValue, 1)]
    [InlineData(0, false, 0, 1)]
    [InlineData(-1e-7, false, 0, 1)]
    [InlineData(double.NaN, false, 0, 0)]
    [InlineData(double.NegativeInfinity, false, -1, 0)]
    public void FromDouble_GivesTheSmallestDenominatorWithinTheTolerance(double value, bool bestPrecision, int numerator, int denominator)
        => Assert.Equal(new SignedRational(numerator, denominator, false), SignedRational.FromDouble(value, bestPrecision));

    [Theory]
    [InlineData(2147483648, false, int.MaxValue, 1)]
    [InlineData(-2147483649, false, int.MinValue, 1)]
    [InlineData(double.MaxValue, true, int.MaxValue, 1)]
    [InlineData(double.MinValue, false, int.MinValue, 1)]
    [InlineData(-715827882.7, false, int.MinValue, 3)]
    [InlineData(-314159.26535897932, true, -848858335, 2702)]
    [InlineData(-4e-10, true, -1, int.MaxValue)]
    public void FromDouble_ValueThatDoesNotFit_GivesTheNearestFraction(double value, bool bestPrecision, int numerator, int denominator)
        => Assert.Equal(new SignedRational(numerator, denominator, false), SignedRational.FromDouble(value, bestPrecision));

    [Fact]
    public void Fraction()
    {
        var first = new SignedRational(1.0 / 1600);
        var second = new SignedRational(1.0 / 1600, true);
        Assert.False(first.Equals(second));
    }

    [Fact]
    public void ToDouble()
    {
        var rational = new SignedRational(0, 0);
        Assert.Equal(double.NaN, rational.ToDouble());

        rational = new SignedRational(2, 0);
        Assert.Equal(double.PositiveInfinity, rational.ToDouble());

        rational = new SignedRational(-2, 0);
        Assert.Equal(double.NegativeInfinity, rational.ToDouble());
    }

    [Fact]
    public void ToStringRepresentation()
    {
        var rational = new SignedRational(0, 0);
        Assert.Equal("[ Indeterminate ]", rational.ToString());

        rational = new SignedRational(double.PositiveInfinity);
        Assert.Equal("[ PositiveInfinity ]", rational.ToString());

        rational = new SignedRational(double.NegativeInfinity);
        Assert.Equal("[ NegativeInfinity ]", rational.ToString());

        rational = new SignedRational(0, 1);
        Assert.Equal("0", rational.ToString());

        rational = new SignedRational(2, 1);
        Assert.Equal("2", rational.ToString());

        rational = new SignedRational(1, 2);
        Assert.Equal("1/2", rational.ToString());
    }
}
