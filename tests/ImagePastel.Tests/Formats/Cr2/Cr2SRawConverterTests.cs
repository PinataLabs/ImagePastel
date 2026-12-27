// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Numerics;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// The conversion of a stored sRAW or mRAW image to camera RGB, on images small enough to work out by hand.
/// </summary>
[Trait("Format", "Cr2")]
public class Cr2SRawConverterTests
{
    private const int Zero = Cr2SRawColor.ChromaMidpoint;

    private const float Tolerance = 1e-5F;

    private static readonly Cr2SRawColor Full = new(0, Cr2SRawColor.ReferenceWhite, Zero, Cr2SRawMatrix.FullDifference, Vector3.One);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static MemoryAllocator Allocator => Configuration.Default.MemoryAllocator;

    [Fact]
    public void ToCameraRgb_FullDifference_AddsTheRedDifferenceToRedAndTheBlueToBlue()
    {
        using Cr2YccImage image = Image(new ushort[,] { { 1000, 1000 } }, new[,] { { 100 } }, new[,] { { -50 } });

        using RawRgbPlanes planes = Convert(image, Full, white: 2000);

        AssertPixel(planes, 0, 0, 950 / 2000F, (1000 - 18.992F + 24.997F) / 2000F, 1100 / 2000F);
    }

    [Fact]
    public void ToCameraRgb_QuarterDifference_UsesItsOwnMatrix()
    {
        var color = new Cr2SRawColor(0, Cr2SRawColor.ReferenceWhite, Zero, Cr2SRawMatrix.QuarterDifference, Vector3.One);
        using Cr2YccImage image = Image(new ushort[,] { { 1000, 1000 } }, new[,] { { 10 } }, new[,] { { -20 } });

        using RawRgbPlanes planes = Convert(image, color, white: 2000);

        AssertPixel(
            planes,
            0,
            0,
            (1000 + 0.1283F - 111.9672F) / 2000F,
            (1000 - 13.7654F + 57.3724F) / 2000F,
            (1000 + 70.9112F + 0.4854F) / 2000F);
    }

    [Fact]
    public void ToCameraRgb_LevelsOfTheFile_AreSubtractedAndScaled()
    {
        // Luma has black at 512 and the colour differences are zero at 16380, so only luma is left.
        var color = new Cr2SRawColor(512, Cr2SRawColor.ReferenceWhite, 16380, Cr2SRawMatrix.FullDifference, new Vector3(0.5F, 1, 2));
        using Cr2YccImage image = Image(new ushort[,] { { 1512, 1512 } }, new[,] { { -4 } }, new[,] { { -4 } });

        using RawRgbPlanes planes = Convert(image, color, white: 4512);

        AssertPixel(planes, 0, 0, 0.125F, 0.25F, 0.5F);
    }

    [Fact]
    public void ToCameraRgb_PixelBetweenTwoColourDifferences_TakesTheirMeanAndTheLastRepeats()
    {
        using Cr2YccImage image = Image(new ushort[,] { { 1000, 1000, 1000, 1000 } }, new[,] { { 100, 300 } }, new[,] { { 0, 0 } });

        using RawRgbPlanes planes = Convert(image, Full, white: 2000);

        AssertBlueRow(planes, 1100 / 2000F, 1200 / 2000F, 1300 / 2000F, 1300 / 2000F);
    }

    [Fact]
    public void ToCameraRgb_MRawLineBetweenTwoStoredLines_TakesTheirMeanAndTheLastRepeats()
    {
        using Cr2YccImage image = Flat(2, 4, 1000, lumaRows: 2);
        image.Cr[0, 0] = Zero + 100;
        image.Cr[0, 1] = Zero + 300;

        using RawRgbPlanes planes = Convert(image, Full, white: 2000);

        Assert.Equal(2, image.ChromaRowStep);
        Assert.Equal(1100 / 2000F, planes.Plane(0)[0, 0], Tolerance);
        Assert.Equal(1200 / 2000F, planes.Plane(0)[0, 1], Tolerance);
        Assert.Equal(1300 / 2000F, planes.Plane(0)[0, 2], Tolerance);
        Assert.Equal(1300 / 2000F, planes.Plane(0)[0, 3], Tolerance);
    }

    [Fact]
    public void ToCameraRgb_ActiveAreaFromAnOddColumn_KeepsEachPixelsColourDifference()
    {
        using Cr2YccImage image = Image(new ushort[,] { { 1000, 1000, 1000, 1000 } }, new[,] { { 100, 300 } }, new[,] { { 0, 0 } });

        using RawRgbPlanes planes = Cr2SRawConverter.ToCameraRgb(image, new Rectangle(1, 0, 2, 1), Full, Vector3.One, 2000, Allocator, Token);

        AssertBlueRow(planes, 1200 / 2000F, 1300 / 2000F);
    }

    // The camera scale that is undone leaves red and blue of a colourless blown highlight below green.
    [Theory]
    [InlineData(1F, 1F, 1F)]
    [InlineData(2.5F, 1F, 1.2F)]
    [InlineData(1F, 1.5F, 3F)]
    public void BlownHighlight_DevelopsToNeutralWhiteUnderAnyWhiteBalance(float red, float green, float blue)
    {
        var color = new Cr2SRawColor(0, Cr2SRawColor.ReferenceWhite, Zero, Cr2SRawMatrix.FullDifference, new Vector3(0.8F, 1.14F, 0.45F));
        using Cr2YccImage image = Image(new ushort[,] { { 13450, 13450, 6000, 6000 } }, new[,] { { 0, 0 } }, new[,] { { 0, 0 } });

        using Image<Rgb48> developed = DevelopCameraRgb(image, color, 13450, new Vector3(red, green, blue));

        Assert.Equal(new Rgb48(ushort.MaxValue, ushort.MaxValue, ushort.MaxValue), developed[0, 0]);
        Assert.NotEqual(ushort.MaxValue, developed[2, 0].G);
    }

    [Fact]
    public void ToCameraRgb_LumaBelowWhite_KeepsTheScaledChannels()
    {
        var color = new Cr2SRawColor(0, Cr2SRawColor.ReferenceWhite, Zero, Cr2SRawMatrix.FullDifference, new Vector3(0.5F, 1, 0.5F));
        using Cr2YccImage image = Image(new ushort[,] { { 1999, 2000 } }, new[,] { { 0 } }, new[,] { { 0 } });

        using RawRgbPlanes planes = Convert(image, color, white: 2000);

        AssertPixel(planes, 0, 0, 1999 / 4000F, 1999 / 2000F, 1999 / 4000F);
        AssertPixel(planes, 1, 0, 1, 1, 1);
    }

    [Fact]
    public void DetectWhite_ManyPixelsAtOneHighLuma_IsThatLuma()
    {
        using Cr2YccImage image = Flat(64, 64, 3000);
        for (int x = 0; x < 40; x++)
        {
            image.Luma[x, 5] = 13450;
        }

        int white = Cr2SRawConverter.DetectWhite(image, new Rectangle(0, 0, 64, 64), Full, Allocator, Token);

        Assert.Equal(13450, white);
    }

    // 14348 above black is where LibRaw 0.22.3 puts white. The others are the lowest clip of the samples of the
    // same ColorData version (build/cr2-sraw.md).
    [Theory]
    [InlineData(3, 512 + 14348)]
    [InlineData(6, 12930)]
    [InlineData(7, 14348)]
    [InlineData(9, 14348)]
    [InlineData(10, 13354)]
    [InlineData(11, 14348)]
    [InlineData(12, 13408)]
    [InlineData(13, 13920)]
    [InlineData(15, 14348)]
    [InlineData(8, 14348)]
    public void DetectWhite_NoClippedHighlight_IsThatOfTheColorDataVersion(ushort version, int expected)
    {
        using Cr2YccImage image = Flat(64, 64, 3000);

        int white = Cr2SRawConverter.DetectWhite(image, new Rectangle(0, 0, 64, 64), ReadColor(version), Allocator, Token);

        Assert.Equal(expected, white);
    }

    // The clip luma and the colour differences there of the 50D, 5D Mark III, EOS 6D, 5DS, EOS-1D X Mark II and
    // 5D Mark IV files (build/cr2-sraw.md).
    // Twenty pixels are five at each CFA place, too few for RawWhiteLevel.
    [Theory]
    [InlineData(6, 12930, 18, 24)]
    [InlineData(6, 12932, 19, 24)]
    [InlineData(10, 13450, 0, 0)]
    [InlineData(10, 13354, 0, 0)]
    [InlineData(12, 13408, 0, 0)]
    [InlineData(13, 13920, 876, 876)]
    [InlineData(13, 14708, 384, 384)]
    public void FewBlownPixels_DevelopToNeutralWhiteUnderAnyWhiteBalance(ushort version, ushort clip, int cb, int cr)
    {
        Cr2SRawColor color = ReadColor(version);
        using Cr2YccImage image = Flat(64, 64, 3000);
        for (int y = 20; y < 25; y++)
        {
            image.Luma.DangerousGetRowSpan(y).Slice(30, 4).Fill(clip);
            image.Cb.DangerousGetRowSpan(y).Slice(14, 4).Fill((ushort)(Zero + cb));
            image.Cr.DangerousGetRowSpan(y).Slice(14, 4).Fill((ushort)(Zero + cr));
        }

        int white = Cr2SRawConverter.DetectWhite(image, new Rectangle(0, 0, 64, 64), color, Allocator, Token);

        foreach (Vector3 balance in new[] { Vector3.One, new Vector3(1.65F, 1, 2.16F), new Vector3(1, 1.5F, 3) })
        {
            using Image<Rgb48> developed = DevelopCameraRgb(image, color, white, balance);
            Assert.Equal(new Rgb48(ushort.MaxValue, ushort.MaxValue, ushort.MaxValue), developed[30, 20]);
            Assert.Equal(new Rgb48(ushort.MaxValue, ushort.MaxValue, ushort.MaxValue), developed[33, 24]);
        }
    }

    // One luma value over a whole patch looks like a clip to RawWhiteLevel, but a clipped pixel has no colour. The
    // patch is orange.
    [Theory]
    [InlineData(6, -560, 600)]
    [InlineData(10, -2000, 3500)]
    public void UniformBrightColouredPatch_TakenForTheClip_KeepsItsColour(ushort version, int cb, int cr)
    {
        Cr2SRawColor color = ReadColor(version);
        using Cr2YccImage image = Flat(64, 64, 13000);
        Fill(image.Cb, Zero + cb);
        Fill(image.Cr, Zero + cr);

        int white = Cr2SRawConverter.DetectWhite(image, new Rectangle(0, 0, 64, 64), color, Allocator, Token);
        using Image<Rgb48> developed = DevelopCameraRgb(image, color, white, new Vector3(1.65F, 1, 2.16F));

        Assert.Equal(13000, white);
        Assert.Equal(ushort.MaxValue, developed[32, 32].R);
        Assert.InRange(developed[32, 32].B, ushort.MaxValue / 2, ushort.MaxValue * 8 / 10);
    }

    // The colour of a pixel between two stored colour differences is their mean, so a blown one beside a
    // coloured edge has a colour that is not its own.
    [Fact]
    public void ToCameraRgb_BlownPixelBetweenAColourlessAndAColouredOne_IsLifted()
    {
        var color = new Cr2SRawColor(0, Cr2SRawColor.ReferenceWhite, Zero, Cr2SRawMatrix.FullDifference, new Vector3(0.5F, 1, 0.5F));
        using Cr2YccImage image = Image(new ushort[,] { { 2000, 2000, 2000, 2000 } }, new[,] { { 0, 400 } }, new[,] { { 0, 0 } });

        using RawRgbPlanes planes = Convert(image, color, white: 2000);

        AssertPixel(planes, 1, 0, 1, 1, 1);
        AssertPixel(planes, 2, 0, 0.5F, (2000 - 75.968F) / 2000F, 0.6F);
    }

    [Fact]
    public void ToCameraRgb_BlownMRawPixelBetweenAColourlessAndAColouredLine_IsLifted()
    {
        var color = new Cr2SRawColor(0, Cr2SRawColor.ReferenceWhite, Zero, Cr2SRawMatrix.FullDifference, new Vector3(0.5F, 1, 0.5F));
        using Cr2YccImage image = Flat(2, 4, 2000, lumaRows: 2);
        image.Cb[0, 1] = Zero + 400;

        using RawRgbPlanes planes = Convert(image, color, white: 2000);

        AssertPixel(planes, 0, 1, 1, 1, 1);
        Assert.Equal(0.6F, planes.Plane(2)[0, 2], Tolerance);
    }

    // The tolerance is a twelfth of the range from black to white.
    [Theory]
    [InlineData(-166, true)]
    [InlineData(166, true)]
    [InlineData(-167, false)]
    [InlineData(167, false)]
    public void ToCameraRgb_LumaAtWhite_IsLiftedOnlyNearNoColour(int cr, bool lifted)
    {
        var color = new Cr2SRawColor(500, Cr2SRawColor.ReferenceWhite, Zero, Cr2SRawMatrix.FullDifference, new Vector3(0.5F, 1, 0.5F));
        using Cr2YccImage image = Image(new ushort[,] { { 2500, 2500 } }, new[,] { { 0 } }, new[,] { { cr } });

        using RawRgbPlanes planes = Convert(image, color, white: 2500);

        Assert.Equal(lifted ? 1 : 0.5F, planes.Plane(2)[0, 0], Tolerance);
    }

    [Fact]
    public void DetectWhite_LumaOutsideTheActiveArea_DoesNotCount()
    {
        using Cr2YccImage image = Flat(64, 64, 3000);
        for (int y = 0; y < 64; y++)
        {
            image.Luma[63, y] = 13450;
            image.Luma[62, y] = 13450;
        }

        int white = Cr2SRawConverter.DetectWhite(image, new Rectangle(0, 0, 62, 64), Full, Allocator, Token);

        Assert.Equal(14348, white);
    }

    // How the 40D sample is read once its ColorData has another version. Its own levels lie where versions 3 to 9 hold
    // them, and those of the 5D Mark III sample are put where a later version does.
    private static Cr2SRawColor ReadColor(ushort version)
    {
        Cr2FileEditor file = Cr2FileEditor.Load("eos-40d-sraw2");
        file.SetUInt16(file.ColorData, version);
        ushort[] levels = { 836, 1170, 1170, 437 };
        for (int i = 0; version >= 10 && i < levels.Length; i++)
        {
            file.SetUInt16(file.ColorData + (((version < 12 ? 0x7B : 0x80) + i) * sizeof(ushort)), levels[i]);
        }

        using var stream = new BufferedReadStream(Configuration.Default, new MemoryStream(file.Bytes));
        return Cr2Container.Read(stream, Allocator).SRawColor;
    }

    private static Image<Rgb48> DevelopCameraRgb(Cr2YccImage image, Cr2SRawColor color, int white, Vector3 balance)
    {
        using RawRgbPlanes planes = Convert(image, color, white);
        var options = new RawDevelopmentOptions
        {
            OutputColorSpace = RawOutputColorSpace.CameraRgb,
            WhiteBalance = RawWhiteBalance.Custom,
            CustomWhiteBalance = balance,
        };
        var parameters = new RawDevelopmentParameters(new RawColorMatrix(1, 0, 0, 0, 1, 0, 0, 0, 1), null);
        return RawDeveloper.Develop<Rgb48>(planes, parameters, options, Configuration.Default, Token);
    }

    private static void Fill(Buffer2D<ushort> plane, int value)
    {
        for (int y = 0; y < plane.Height; y++)
        {
            plane.DangerousGetRowSpan(y).Fill((ushort)value);
        }
    }

    private static RawRgbPlanes Convert(Cr2YccImage image, Cr2SRawColor color, int white)
        => Cr2SRawConverter.ToCameraRgb(image, new Rectangle(0, 0, image.Luma.Width, image.Luma.Height), color, color.CameraScale.Value, white, Allocator, Token);

    private static Cr2YccImage Flat(int width, int height, ushort luma, int lumaRows = 1)
    {
        Cr2YccImage image = Image(new ushort[height, width], new int[height / lumaRows, width / 2], new int[height / lumaRows, width / 2]);
        for (int y = 0; y < height; y++)
        {
            image.Luma.DangerousGetRowSpan(y).Fill(luma);
        }

        return image;
    }

    // The colour differences are given less the value of zero.
    private static Cr2YccImage Image(ushort[,] luma, int[,] cb, int[,] cr)
    {
        Buffer2D<ushort> Plane(int height, int width, Func<int, int, ushort> value)
        {
            Buffer2D<ushort> plane = Allocator.Allocate2D<ushort>(width, height);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    plane[x, y] = value(y, x);
                }
            }

            return plane;
        }

        return new Cr2YccImage(
            Plane(luma.GetLength(0), luma.GetLength(1), (y, x) => luma[y, x]),
            Plane(cb.GetLength(0), cb.GetLength(1), (y, x) => (ushort)(Zero + cb[y, x])),
            Plane(cr.GetLength(0), cr.GetLength(1), (y, x) => (ushort)(Zero + cr[y, x])));
    }

    private static void AssertBlueRow(RawRgbPlanes planes, params float[] expected)
    {
        float[] actual = planes.Plane(2).DangerousGetRowSpan(0).ToArray();
        Assert.Equal(expected.Length, actual.Length);
        for (int x = 0; x < expected.Length; x++)
        {
            Assert.Equal(expected[x], actual[x], Tolerance);
        }
    }

    private static void AssertPixel(RawRgbPlanes planes, int x, int y, float red, float green, float blue)
    {
        Assert.Equal(red, planes.Plane(0)[x, y], Tolerance);
        Assert.Equal(green, planes.Plane(1)[x, y], Tolerance);
        Assert.Equal(blue, planes.Plane(2)[x, y], Tolerance);
    }
}
