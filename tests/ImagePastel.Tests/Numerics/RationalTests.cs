// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using Xunit;

namespace PinataLabs.ImagePastel.Tests;

/// <summary>
/// Tests the <see cref="Rational"/> struct.
/// </summary>
public class RationalTests
{
    /// <summary>
    /// Tests the equality operators for equality.
    /// </summary>
    [Fact]
    public void AreEqual()
    {
        var r1 = new Rational(3, 2);
        var r2 = new Rational(3, 2);

        Assert.Equal(r1, r2);
        Assert.True(r1 == r2);

        var r3 = new Rational(7.55);
        var r4 = new Rational(755, 100);
        var r5 = new Rational(151, 20);

        Assert.Equal(r3, r4);
        Assert.Equal(r4, r5);
    }

    /// <summary>
    /// Tests the equality operators for inequality.
    /// </summary>
    [Fact]
    public void AreNotEqual()
    {
        var first = new Rational(0, 100);
        var second = new Rational(100, 100);

        Assert.NotEqual(first, second);
        Assert.True(first != second);
    }

    /// <summary>
    /// Tests whether the Rational constructor correctly assign properties.
    /// </summary>
    [Fact]
    public void ConstructorAssignsProperties()
    {
        var rational = new Rational(7, 55);
        Assert.Equal(7U, rational.Numerator);
        Assert.Equal(55U, rational.Denominator);

        rational = new Rational(755, 100);
        Assert.Equal(151U, rational.Numerator);
        Assert.Equal(20U, rational.Denominator);

        rational = new Rational(755, 100, false);
        Assert.Equal(755U, rational.Numerator);
        Assert.Equal(100U, rational.Denominator);

        rational = new Rational(-7.55);
        Assert.Equal(151U, rational.Numerator);
        Assert.Equal(20U, rational.Denominator);

        rational = new Rational(7);
        Assert.Equal(7U, rational.Numerator);
        Assert.Equal(1U, rational.Denominator);
    }

    [Fact]
    public void NumeratorZero_IsZero()
    {
        var zero = new Rational(0, 1, false);

        Assert.Equal(zero, new Rational(0, 100));
        Assert.Equal(zero, new Rational(0u));
        Assert.Equal("0", new Rational(0, 100).ToString());
        Assert.Equal(zero, new Rational(0d));
        Assert.Equal(zero, new Rational(-0d));
        Assert.Equal(zero, new Rational(-0d, true));
    }

    [Fact]
    public void DenominatorZero_IsNotZero()
    {
        var rational = new Rational(0, 0);
        Assert.Equal(0U, rational.Numerator);
        Assert.Equal(0U, rational.Denominator);

        rational = new Rational(0, 100, false);
        Assert.Equal(0U, rational.Numerator);
        Assert.Equal(100U, rational.Denominator);
    }

    [Theory]
    [InlineData(96, 96, 1)]
    [InlineData(2834.6456692913384, 360000, 127)]
    [InlineData(37.795275590551178, 4800, 127)]
    [InlineData(118.11, 11811, 100)]
    [InlineData(28.35, 567, 20)]
    [InlineData(1 / 3d, 1, 3)]
    [InlineData(1 / 125d, 1, 125)]
    [InlineData(1 / 8000d, 1, 7937)]
    [InlineData(Math.PI, 355, 113)]
    [InlineData(42949672.91, 4294967291, 100)]
    [InlineData(4294967295, 4294967295, 1)]
    [InlineData(-0.5, 1, 2)]
    [InlineData(0, 0, 1)]
    [InlineData(1e-7, 0, 1)]
    [InlineData(double.NaN, 0, 0)]
    [InlineData(double.PositiveInfinity, 1, 0)]
    public void FromDouble_GivesTheSmallestDenominatorWithinTheTolerance(double value, uint numerator, uint denominator)
        => Assert.Equal(new Rational(numerator, denominator, false), Rational.FromDouble(value));

    [Theory]
    [InlineData(1 / 8000d, 1, 8000)]
    [InlineData(118.11, 11811, 100)]
    [InlineData(4294967295, 4294967295, 1)]
    [InlineData(1 / 4294967295d, 1, 4294967295)]
    [InlineData(0, 0, 1)]
    [InlineData(double.NaN, 0, 0)]
    public void FromDouble_BestPrecision_GivesTheExactFraction(double value, uint numerator, uint denominator)
        => Assert.Equal(new Rational(numerator, denominator, false), Rational.FromDouble(value, true));

    [Fact]
    public void FromDouble_Hundredths_AreExact()
    {
        for (uint i = 1; i <= 100_000; i++)
        {
            var expected = new Rational(i, 100);
            Assert.Equal(expected, Rational.FromDouble(i / 100d));
            Assert.Equal(expected, Rational.FromDouble(i / 100d, true));
        }
    }

    [Theory]
    [InlineData(4294967296, false, 4294967295, 1)]
    [InlineData(double.MaxValue, false, 4294967295, 1)]
    [InlineData(-double.MaxValue, true, 4294967295, 1)]
    [InlineData(1431655765.2, false, 1431655765, 1)]
    [InlineData(1431655765.4, false, 2863311531, 2)]
    [InlineData(100_000 * Math.PI, true, 848858335, 2702)]
    [InlineData(3e-10, true, 1, 3333333333)]
    [InlineData(2e-10, true, 1, 4294967295)]
    [InlineData(1e-10, true, 0, 1)]
    public void FromDouble_ValueThatDoesNotFit_GivesTheNearestFraction(double value, bool bestPrecision, uint numerator, uint denominator)
        => Assert.Equal(new Rational(numerator, denominator, false), Rational.FromDouble(value, bestPrecision));

    [Fact]
    public void Fraction()
    {
        var first = new Rational(1.0 / 1600);
        var second = new Rational(1.0 / 1600, true);
        Assert.False(first.Equals(second));
    }

    [Fact]
    public void ToDouble()
    {
        var rational = new Rational(0, 0);
        Assert.Equal(double.NaN, rational.ToDouble());

        rational = new Rational(2, 0);
        Assert.Equal(double.PositiveInfinity, rational.ToDouble());
    }

    [Fact]
    public void ToStringRepresentation()
    {
        var rational = new Rational(0, 0);
        Assert.Equal("[ Indeterminate ]", rational.ToString());

        rational = new Rational(double.PositiveInfinity);
        Assert.Equal("[ PositiveInfinity ]", rational.ToString());

        rational = new Rational(double.NegativeInfinity);
        Assert.Equal("[ PositiveInfinity ]", rational.ToString());

        rational = new Rational(0, 1);
        Assert.Equal("0", rational.ToString());

        rational = new Rational(2, 1);
        Assert.Equal("2", rational.ToString());

        rational = new Rational(1, 2);
        Assert.Equal("1/2", rational.ToString());
    }
}
