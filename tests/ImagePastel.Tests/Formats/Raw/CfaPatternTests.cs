// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Raw;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Raw;

// The theory data are strings because the types are internal and the test methods are public.
public class CfaPatternTests
{
    [Theory]
    [InlineData("Rggb", "Red Green Green Blue")]
    [InlineData("Bggr", "Blue Green Green Red")]
    [InlineData("Grbg", "Green Red Blue Green")]
    [InlineData("Gbrg", "Green Blue Red Green")]
    public void ColorAt_ReadsTheBlockRowByRow_AndRepeatsEveryTwoPhotosites(string patternName, string colorNames)
    {
        CfaPattern pattern = Enum.Parse<CfaPattern>(patternName);
        CfaColor[] expected = colorNames.Split(' ').Select(Enum.Parse<CfaColor>).ToArray();

        Assert.Equal(expected, new[] { pattern.ColorAt(0, 0), pattern.ColorAt(0, 1), pattern.ColorAt(1, 0), pattern.ColorAt(1, 1) });
        Assert.Equal(expected, new[] { pattern.ColorAt(6, 4), pattern.ColorAt(6, 5), pattern.ColorAt(7, 4), pattern.ColorAt(7, 5) });
    }

    [Theory]
    [InlineData("Rggb", 0, 0, "Rggb")]
    [InlineData("Rggb", 0, 1, "Grbg")]
    [InlineData("Rggb", 1, 0, "Gbrg")]
    [InlineData("Rggb", 1, 1, "Bggr")]
    [InlineData("Gbrg", 1, 0, "Rggb")]
    [InlineData("Gbrg", 56, 72, "Gbrg")]
    [InlineData("Bggr", 23, 40, "Grbg")]
    [InlineData("Grbg", 1, 1, "Gbrg")]
    public void Shift_NamesThePatternFromAnotherPhotosite(string patternName, int rows, int columns, string expectedName)
    {
        CfaPattern pattern = Enum.Parse<CfaPattern>(patternName);

        CfaPattern shifted = pattern.Shift(rows, columns);

        Assert.Equal(Enum.Parse<CfaPattern>(expectedName), shifted);
        Assert.Equal(pattern.ColorAt(rows, columns), shifted.ColorAt(0, 0));
        Assert.Equal(pattern.ColorAt(rows + 1, columns), shifted.ColorAt(1, 0));
    }

    [Fact]
    public void BlackLevel_At_GivesTheLevelOfThePhotositesPlaceInTheBlock()
    {
        var blackLevel = new CfaBlackLevel(1, 2, 3, 4);

        Assert.Equal(new float[] { 1, 2, 3, 4, 1, 4 }, new[] { blackLevel.At(0, 0), blackLevel.At(0, 1), blackLevel.At(1, 0), blackLevel.At(1, 1), blackLevel.At(8, 6), blackLevel.At(9, 7) });
    }
}
