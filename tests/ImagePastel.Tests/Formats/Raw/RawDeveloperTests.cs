// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.ColorSpaces.Conversion;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Raw;

// The theory data are strings because the types are internal and the test methods are public.
[Trait("Format", "Cr2")]
public class RawDeveloperTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private const float Tolerance = 1e-5F;

    // The linear sRGB to XYZ matrix of IEC 61966-2-1, as published (D65, rounded to seven places).
    private static readonly RawColorMatrix SrgbToXyz = new(0.4124564F, 0.3575761F, 0.1804375F, 0.2126729F, 0.7151522F, 0.0721750F, 0.0193339F, 0.1191920F, 0.9503041F);

    // The sRGB matrix with its columns divided by (0.5, 1, 0.8), so that a camera whose D65 neutral reads
    // (0.5, 1, 0.8) maps that reading to the D65 white.
    private static readonly RawColorMatrix CameraWithD65Neutral = new(0.8249128F, 0.3575761F, 0.2255469F, 0.4253458F, 0.7151522F, 0.0902188F, 0.0386678F, 0.1191920F, 1.1878801F);

    public static TheoryData<string> Phases => new() { "Rggb", "Bggr", "Grbg", "Gbrg" };

    [Theory]
    [MemberData(nameof(Phases))]
    public void Develop_Levels_SubtractBlackAndScaleToWhite(string patternName)
    {
        var pattern = Enum.Parse<CfaPattern>(patternName);

        // The black level differs by colour, and sits at each colour's own places in the block.
        float BlackOf(CfaColor c) => c switch { CfaColor.Red => 100, CfaColor.Green => 200, _ => 300 };
        var black = new CfaBlackLevel(
            BlackOf(pattern.ColorAt(0, 0)),
            BlackOf(pattern.ColorAt(0, 1)),
            BlackOf(pattern.ColorAt(1, 0)),
            BlackOf(pattern.ColorAt(1, 1)));
        using RawMosaic mosaic = RawTestMosaic.Flat(6, 6, pattern, 2100, 5200, 7300, black, white: 9100);

        using Image<RgbaVector> image = Develop(mosaic, new RawDevelopmentOptions { ColorSpace = RawOutputColorSpace.CameraRgb, WhiteBalance = RawWhiteBalance.Custom, CustomWhiteBalance = new RawWhiteBalanceMultipliers(1, 1, 1) });

        AssertPixel(image, 2, 3, 2000 / 9000F, 5000 / 8900F, 7000 / 8800F);
    }

    [Fact]
    public void Develop_CustomWhiteBalance_ScalesChannelsRelativeToTheLowestMultiplier()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(6, 6, CfaPattern.Rggb, 1000, 2000, 1500);

        using Image<RgbaVector> image = Develop(mosaic, CameraRgb(new RawWhiteBalanceMultipliers(4, 2, 3)));

        // The multipliers (4, 2, 3) become (2, 1, 1.5): the lowest is the channel that clips first.
        AssertPixel(image, 3, 3, 0.2F, 0.2F, 0.225F);
    }

    [Fact]
    public void Develop_AsShotWhiteBalance_UsesTheParameters()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 1000, 2000, 1500);
        var options = new RawDevelopmentOptions { ColorSpace = RawOutputColorSpace.CameraRgb, WhiteBalance = RawWhiteBalance.AsShot };

        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(asShot: new RawWhiteBalanceMultipliers(2, 1, 1.5F)), options, Configuration.Default, Token);

        AssertPixel(image, 1, 1, 0.2F, 0.2F, 0.225F);
    }

    [Fact]
    public void Develop_DaylightWhiteBalance_MakesTheMatrixsD65NeutralEqualInAllChannels()
    {
        // Under this matrix a D65 neutral reads (0.25, 0.5, 0.4) of the response of the sRGB white.
        RawColorMatrix matrix = CameraWithD65Neutral;
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Grbg, 2500, 5000, 4000);
        var options = new RawDevelopmentOptions { ColorSpace = RawOutputColorSpace.LinearSrgb, WhiteBalance = RawWhiteBalance.Daylight };

        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(matrix), options, Configuration.Default, Token);

        AssertPixel(image, 2, 2, 0.5F, 0.5F, 0.5F, 1e-3F);
    }

    [Fact]
    public void Develop_AsShotWhiteBalanceMissing_FallsBackToDaylight()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 2000, 4000, 6000);
        var options = new RawDevelopmentOptions { ColorSpace = RawOutputColorSpace.CameraRgb };
        var daylight = new RawDevelopmentOptions { ColorSpace = RawOutputColorSpace.CameraRgb, WhiteBalance = RawWhiteBalance.Daylight };

        using Image<RgbaVector> asShot = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(), options, Configuration.Default, Token);
        using Image<RgbaVector> expected = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(), daylight, Configuration.Default, Token);

        Assert.Equal(expected[1, 1], asShot[1, 1]);
    }

    [Theory]
    [InlineData(1F, 0.5F, 1F)]
    [InlineData(-1F, 0.5F, 0.25F)]
    [InlineData(0.5F, 0.4F, 0.4F * 1.41421356F)]
    public void Develop_Exposure_ScalesLinearDataBeforeClipping(float ev, float input, float expected)
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, (ushort)(input * 10000), (ushort)(input * 10000), (ushort)(input * 10000));
        RawDevelopmentOptions options = CameraRgb(new RawWhiteBalanceMultipliers(1, 1, 1));
        options.ExposureEv = ev;

        using Image<RgbaVector> image = Develop(mosaic, options);

        AssertPixel(image, 1, 2, expected, expected, expected);
    }

    [Fact]
    public void Develop_ExposureAboveWhite_ClipsOrPreserves()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 7500, 7500, 7500);
        RawDevelopmentOptions clip = CameraRgb(new RawWhiteBalanceMultipliers(1, 1, 1));
        clip.ExposureEv = 1;
        RawDevelopmentOptions preserve = CameraRgb(new RawWhiteBalanceMultipliers(1, 1, 1));
        preserve.ExposureEv = 1;
        preserve.HighlightMode = RawHighlightMode.Preserve;

        using Image<RgbaVector> clipped = Develop(mosaic, clip);
        using Image<RgbaVector> kept = Develop(mosaic, preserve);

        AssertPixel(clipped, 1, 1, 1F, 1F, 1F);
        AssertPixel(kept, 1, 1, 1.5F, 1.5F, 1.5F);
    }

    [Fact]
    public void Develop_SaturatedSensorUnderExposure_GoesGreyNotWhite()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 10000, 10000, 10000);
        RawDevelopmentOptions options = CameraRgb(new RawWhiteBalanceMultipliers(2, 1, 1.5F));
        options.ExposureEv = -1;

        using Image<RgbaVector> image = Develop(mosaic, options);

        AssertPixel(image, 2, 2, 0.5F, 0.5F, 0.5F);
    }

    [Fact]
    public void Develop_ClipMode_ClipsEveryChannelAtTheLowestBalancedSaturation()
    {
        // The green sensor channel is full and red is not, yet balanced red (0.8 x 2) is above the green level.
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 8000, 10000, 4000);
        RawDevelopmentOptions options = CameraRgb(new RawWhiteBalanceMultipliers(2, 1, 1.5F));
        options.HighlightMode = RawHighlightMode.Clip;

        using Image<RgbaVector> image = Develop(mosaic, options);

        AssertPixel(image, 2, 2, 1F, 1F, 0.6F);
    }

    [Fact]
    public void Develop_ClipMode_MakesASaturatedPixelNeutralWhiteAfterTheMatrix()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 10000, 10000, 10000);
        var options = new RawDevelopmentOptions { ColorSpace = RawOutputColorSpace.LinearSrgb, WhiteBalance = RawWhiteBalance.Custom, CustomWhiteBalance = new RawWhiteBalanceMultipliers(2, 1, 1.5F) };

        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(SrgbToXyz), options, Configuration.Default, Token);

        AssertPixel(image, 1, 1, 1F, 1F, 1F, 2e-3F);
    }

    [Fact]
    public void Develop_ClippedNeutralHighlightWithTheDetectedWhiteLevel_IsNeutralInClipMode()
    {
        // The sensor clips at 9000 in every channel, short of the 10000 the bit depth allows.
        using RawMosaic clipped = RawTestMosaic.Flat(16, 16, CfaPattern.Rggb, 9000, 9000, 9000);
        int detected = RawWhiteLevel.Detect(clipped.Samples, clipped.ActiveArea, clipped.BlackLevel, RawTestMosaic.White, Configuration.Default.MemoryAllocator, Token);
        using RawMosaic detectedMosaic = RawTestMosaic.Flat(16, 16, CfaPattern.Rggb, 9000, 9000, 9000, white: detected, maximum: RawTestMosaic.White);
        RawDevelopmentOptions options = CameraRgb(new RawWhiteBalanceMultipliers(2, 1, 1.5F));
        options.HighlightMode = RawHighlightMode.Clip;

        using Image<RgbaVector> withBitDepth = Develop(clipped, options);
        using Image<RgbaVector> withDetected = Develop(detectedMosaic, options);

        Assert.Equal(9000, detected);

        // Treated as unclipped, the highlight stays below white and the balance tints it. With the detected
        // level every channel clips at the saturation, 0.9 of the encoding range, and the highlight is neutral.
        AssertPixel(withBitDepth, 8, 8, 1F, 0.9F, 1F);
        AssertPixel(withDetected, 8, 8, 0.9F, 0.9F, 0.9F);
    }

    [Fact]
    public void Develop_ClippedAndUnclippedFrameWithTheSameMidtones_DevelopToTheSameMidtones()
    {
        // The left half is a mid-tone. The right half is highlight: the sensor clips at 9000 in one frame
        // and reaches the 10000 limit in the other.
        using RawMosaic unclipped = RawTestMosaic.Create(24, 24, CfaPattern.Rggb, (_, x) => x < 12 ? (ushort)3000 : (ushort)10000, black: new CfaBlackLevel(100, 100, 100, 100));
        using RawMosaic clipped = RawTestMosaic.Create(24, 24, CfaPattern.Rggb, (_, x) => x < 12 ? (ushort)3000 : (ushort)9000, black: new CfaBlackLevel(100, 100, 100, 100), white: 9000, maximum: 10000);
        RawDevelopmentOptions options = CameraRgb(new RawWhiteBalanceMultipliers(2, 1, 1.5F));
        options.HighlightMode = RawHighlightMode.Clip;

        using Image<RgbaVector> a = Develop(unclipped, options);
        using Image<RgbaVector> b = Develop(clipped, options);

        (float r, float g, float bl) = RawTestMosaic.At(a, 3, 12);
        AssertPixel(b, 3, 12, r, g, bl);
        Assert.Equal(2900 / 9900F, g, 4);
    }

    [Fact]
    public void Develop_PreserveMode_KeepsBalancedValuesAboveOne()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 8000, 10000, 4000);
        RawDevelopmentOptions options = CameraRgb(new RawWhiteBalanceMultipliers(2, 1, 1.5F));
        options.HighlightMode = RawHighlightMode.Preserve;

        using Image<RgbaVector> image = Develop(mosaic, options);

        AssertPixel(image, 2, 2, 1.6F, 1F, 0.6F);
    }

    [Fact]
    public void Develop_PreserveMode_StillClampsNegativeValuesToZero()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 100, 2000, 100, new CfaBlackLevel(500, 500, 500, 500));
        RawDevelopmentOptions options = CameraRgb(new RawWhiteBalanceMultipliers(1, 1, 1));
        options.HighlightMode = RawHighlightMode.Preserve;

        using Image<RgbaVector> image = Develop(mosaic, options);

        (float r, float _, float b) = RawTestMosaic.At(image, 1, 1);
        Assert.Equal(0F, r);
        Assert.Equal(0F, b);
    }

    [Fact]
    public void Develop_Matrix_MapsAWhiteBalancedNeutralToWhiteWhateverTheCameraResponse()
    {
        // The camera sees a D65 neutral as (0.5, 1, 0.8) times its brightness. This matrix maps that to the D65 white.
        RawColorMatrix matrix = CameraWithD65Neutral;

        // Tungsten-like multipliers: the neutral reads (1/3, 1, 2/3) and the balance makes it grey.
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 1111, 3333, 2222);
        var options = new RawDevelopmentOptions { ColorSpace = RawOutputColorSpace.LinearSrgb, WhiteBalance = RawWhiteBalance.Custom, CustomWhiteBalance = new RawWhiteBalanceMultipliers(3, 1, 1.5F) };

        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(matrix), options, Configuration.Default, Token);

        AssertPixel(image, 2, 1, 0.3333F, 0.3333F, 0.3333F, 2e-3F);
    }

    [Fact]
    public void Develop_Matrix_ConvertsLinearSrgbToDisplayP3()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 2000, 4000, 6000);
        var options = new RawDevelopmentOptions
        {
            ColorSpace = RawOutputColorSpace.DisplayP3,
            WhiteBalance = RawWhiteBalance.Custom,
            CustomWhiteBalance = new RawWhiteBalanceMultipliers(1, 1, 1),
        };

        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(SrgbToXyz), options, Configuration.Default, Token);

        // Linear sRGB to linear Display P3 (CSS Color 4, section 10.2), then the sRGB curve.
        float r = SrgbEncode((0.8224621F * 0.2F) + (0.1775380F * 0.4F));
        float g = SrgbEncode((0.0331941F * 0.2F) + (0.9668058F * 0.4F));
        float b = SrgbEncode((0.0170827F * 0.2F) + (0.0723974F * 0.4F) + (0.9105199F * 0.6F));
        AssertPixel(image, 2, 2, r, g, b, 2e-3F);
    }

    [Fact]
    public void Develop_ProPhoto_AdaptsD65WhiteToD50WithBradford()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 5000, 5000, 5000);
        var options = new RawDevelopmentOptions { ColorSpace = RawOutputColorSpace.ProPhotoRgb, WhiteBalance = RawWhiteBalance.Custom, CustomWhiteBalance = new RawWhiteBalanceMultipliers(1, 1, 1) };

        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(SrgbToXyz), options, Configuration.Default, Token);

        // Without adaptation, the D65 white would not be neutral in ProPhoto's D50 primaries.
        float expected = (float)Math.Pow(0.5, 1 / 1.8);
        AssertPixel(image, 2, 2, expected, expected, expected, 2e-3F);
    }

    [Fact]
    public void BradfordAdaptation_D65ToD50_MatchesThePublishedMatrix()
    {
        // B. Lindbloom, "Chromatic Adaptation", Bradford D65 to D50 (CIE white points, to seven places).
        double[] expected = { 1.0478112, 0.0228866, -0.0501270, 0.0295424, 0.9904844, -0.0170491, -0.0092345, 0.0150436, 0.7521316 };

        double[] actual = RawColorMath.BradfordAdaptation(new[] { 0.95047, 1, 1.08883 }, new[] { 0.96422, 1, 0.82521 });

        for (int i = 0; i < 9; i++)
        {
            Assert.Equal(expected[i], actual[i], 1e-5);
        }
    }

    [Fact]
    public void RgbToXyz_ForSrgbPrimaries_MatchesThePublishedMatrix()
    {
        double[] actual = RawColorMath.RgbToXyz(new (double, double)[] { (0.64, 0.33), (0.30, 0.60), (0.15, 0.06) }, RawColorMath.WhiteXyz(0.3127, 0.3290));

        double[] expected = { 0.4124564, 0.3575761, 0.1804375, 0.2126729, 0.7151522, 0.0721750, 0.0193339, 0.1191920, 0.9503041 };
        for (int i = 0; i < 9; i++)
        {
            Assert.Equal(expected[i], actual[i], 5e-4);
        }
    }

    [Theory]
    [InlineData("Srgb", false)]
    [InlineData("LinearSrgb", true)]
    [InlineData("DisplayP3", true)]
    [InlineData("AdobeRgb", true)]
    [InlineData("ProPhotoRgb", true)]
    [InlineData("Rec2020", true)]
    [InlineData("CameraRgb", false)]
    public void Develop_OutputSpace_AttachesItsPixelProfile(string spaceName, bool hasProfile)
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 2000, 4000, 6000);
        var options = new RawDevelopmentOptions { ColorSpace = Enum.Parse<RawOutputColorSpace>(spaceName) };

        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(SrgbToXyz), options, Configuration.Default, Token);

        Assert.Equal(hasProfile, image.Metadata.IccProfile is not null);
        if (hasProfile)
        {
            IccProfile expected = spaceName switch
            {
                "LinearSrgb" => IccProfileFactory.CreateLinearSrgb(),
                "DisplayP3" => IccProfileFactory.CreateDisplayP3(),
                "AdobeRgb" => IccProfileFactory.CreateAdobeRgbCompatible(),
                "Rec2020" => IccProfileFactory.CreateRec2020(),
                _ => ProPhotoProfile(),
            };
            Assert.Equal(expected.ToByteArray(), image.Metadata.IccProfile.ToByteArray());
        }
    }

    [Theory]
    [InlineData("Srgb", 0.7353569F)]
    [InlineData("LinearSrgb", 0.5F)]
    [InlineData("AdobeRgb", 0.7297F)]
    [InlineData("Rec2020", 0.7055F)]
    public void Develop_OutputSpace_EncodesHalfLinearWithItsTransferCurve(string spaceName, float encoded)
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 5000, 5000, 5000);
        var options = new RawDevelopmentOptions { ColorSpace = Enum.Parse<RawOutputColorSpace>(spaceName), WhiteBalance = RawWhiteBalance.Custom, CustomWhiteBalance = new RawWhiteBalanceMultipliers(1, 1, 1) };

        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(SrgbToXyz), options, Configuration.Default, Token);

        AssertPixel(image, 2, 2, encoded, encoded, encoded, 2e-3F);
    }

    [Fact]
    public void Develop_CameraRgbEntryPoint_JoinsAfterDemosaicing()
    {
        using RawRgbPlanes planes = RawRgbPlanes.Allocate(Configuration.Default.MemoryAllocator, 3, 2);
        planes.Plane(0).DangerousGetRowSpan(1).Fill(0.2F);
        planes.Plane(1).DangerousGetRowSpan(1).Fill(0.4F);
        planes.Plane(2).DangerousGetRowSpan(1).Fill(0.8F);
        RawDevelopmentOptions options = CameraRgb(new RawWhiteBalanceMultipliers(2, 1, 1.5F));

        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(planes, RawTestMosaic.Parameters(), options, Configuration.Default, Token);

        Assert.Equal(3, image.Width);
        Assert.Equal(2, image.Height);
        AssertPixel(image, 1, 1, 0.4F, 0.4F, 1F);
    }

    [Fact]
    public void Develop_Rgb48_RoundsEncodedValuesToSixteenBits()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 2500, 2500, 2500);
        var options = new RawDevelopmentOptions { ColorSpace = RawOutputColorSpace.LinearSrgb, WhiteBalance = RawWhiteBalance.Custom, CustomWhiteBalance = new RawWhiteBalanceMultipliers(1, 1, 1) };

        using Image<Rgb48> image = RawDeveloper.Develop<Rgb48>(mosaic, RawTestMosaic.Parameters(SrgbToXyz), options, Configuration.Default, Token);

        Rgb48 pixel = image[2, 2];
        Assert.InRange(pixel.R, 16383, 16385);
        Assert.InRange(pixel.G, 16383, 16385);
        Assert.InRange(pixel.B, 16383, 16385);
    }

    [Fact]
    public void Develop_WhiteLevelNotAboveBlackLevel_ThrowsInvalidImageContentException()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 100, 100, 100, new CfaBlackLevel(0, 0, 0, 12000));

        Assert.Throws<InvalidImageContentException>(() => Develop(mosaic, new RawDevelopmentOptions()));
    }

    [Theory]
    [InlineData(0F, 1F, 1F)]
    [InlineData(1F, -1F, 1F)]
    [InlineData(1F, 1F, float.NaN)]
    [InlineData(float.PositiveInfinity, 1F, 1F)]
    public void Develop_AsShotMultipliersThatAreNotPositiveNumbers_ThrowInvalidImageContentException(float r, float g, float b)
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 100, 100, 100);

        Assert.Throws<InvalidImageContentException>(
            () => RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(asShot: new RawWhiteBalanceMultipliers(r, g, b)), new RawDevelopmentOptions(), Configuration.Default, Token));
    }

    [Fact]
    public void Develop_OversizeFrame_ThrowsInvalidMemoryOperationException()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(1024, 1024, CfaPattern.Rggb, 100, 100, 100);
        var configuration = Configuration.Default.Clone();
        configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 1 });

        Assert.Throws<InvalidMemoryOperationException>(
            () => RawDeveloper.Develop<Rgb48>(mosaic, RawTestMosaic.Parameters(), new RawDevelopmentOptions(), configuration, Token));
    }

    [Fact]
    public void Develop_CancelledToken_ThrowsOperationCanceledException()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(64, 64, CfaPattern.Rggb, 100, 100, 100);
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.Throws<OperationCanceledException>(
            () => RawDeveloper.Develop<Rgb48>(mosaic, RawTestMosaic.Parameters(), new RawDevelopmentOptions(), Configuration.Default, source.Token));
    }

    [Fact]
    public void Options_ExposureOutsideTheRange_Throws()
    {
        var options = new RawDevelopmentOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.ExposureEv = float.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.ExposureEv = 17);
    }

    [Fact]
    public void Develop_CustomWhiteBalanceWithoutMultipliers_Throws()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 100, 100, 100);

        Assert.Throws<ArgumentException>(() => Develop(mosaic, new RawDevelopmentOptions { WhiteBalance = RawWhiteBalance.Custom }));
    }

    // ROMM RGB, ISO 22028-2: primaries, D50 white and a gamma of 1.8.
    private static IccProfile ProPhotoProfile()
        => IccProfileFactory.CreateRgb(
            new RgbPrimariesChromaticityCoordinates(new CieXyChromaticityCoordinates(0.7347F, 0.2653F), new CieXyChromaticityCoordinates(0.1596F, 0.8404F), new CieXyChromaticityCoordinates(0.0366F, 0.0001F)),
            new CieXyChromaticityCoordinates(0.3457F, 0.3585F),
            IccToneCurve.Gamma(1.8F),
            description: "ProPhoto RGB");

    private static RawDevelopmentOptions CameraRgb(RawWhiteBalanceMultipliers multipliers)
        => new() { ColorSpace = RawOutputColorSpace.CameraRgb, WhiteBalance = RawWhiteBalance.Custom, CustomWhiteBalance = multipliers };

    private static Image<RgbaVector> Develop(RawMosaic mosaic, RawDevelopmentOptions options)
        => RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(), options, Configuration.Default, Token);

    private static void AssertPixel(Image<RgbaVector> image, int x, int y, float r, float g, float b, float tolerance = Tolerance)
    {
        (float actualR, float actualG, float actualB) = RawTestMosaic.At(image, x, y);
        Assert.True(
            Math.Abs(r - actualR) <= tolerance && Math.Abs(g - actualG) <= tolerance && Math.Abs(b - actualB) <= tolerance,
            $"Expected ({r}, {g}, {b}) but got ({actualR}, {actualG}, {actualB}) at ({x}, {y}).");
    }

    private static float SrgbEncode(float linear)
        => linear <= 0.0031308F ? 12.92F * linear : (1.055F * MathF.Pow(linear, 1 / 2.4F)) - 0.055F;
}
