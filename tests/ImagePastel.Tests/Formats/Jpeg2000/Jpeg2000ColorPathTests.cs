// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Color;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>
/// The colour path on hand-built <see cref="Jpeg2000RawImage"/> values: no codestream is decoded.
/// </summary>
[Trait("Format", "Jpeg2000")]
public class Jpeg2000ColorPathTests
{
    private static Jpeg2000Component Component(int width, int height, int depth, bool isSigned, int[] samples, int xr = 1, int yr = 1)
        => new(width, height, xr, yr, depth, isSigned, samples);

    private static Jpeg2000Component Plane(int depth, params int[] samples) => Component(samples.Length, 1, depth, false, samples);

    private static Jpeg2000ColorSpecification Enumerated(uint colorSpace, sbyte precedence = 0)
        => new(Jpeg2000ColorMethod.Enumerated, precedence, 0, colorSpace, []);

    private static Jpeg2000ColorMetadata Metadata(
        Jpeg2000ColorSpecification[] colors = null,
        Jpeg2000Palette palette = null,
        Jpeg2000ComponentMapping[] mappings = null,
        Jpeg2000ChannelDefinition[] definitions = null)
        => new(colors ?? [], palette, mappings ?? [], definitions ?? []);

    private static Jpeg2000RawImage Raw(Jpeg2000ColorMetadata metadata, int width, int height, int originX, int originY, params Jpeg2000Component[] components)
        => new(width, height, components, metadata, originX, originY);

    private static Jpeg2000RawImage Row(Jpeg2000ColorMetadata metadata, params Jpeg2000Component[] components)
        => Raw(metadata, components[0].Width, components[0].Height, 0, 0, components);

    private static (Jpeg2000ColorConverter Converter, ushort[] Samples) Convert(Jpeg2000RawImage image)
    {
        Jpeg2000ColorLayout layout = Jpeg2000ColorLayout.Create(image.ColorMetadata, image.Components.Count);
        Jpeg2000ColorConverter converter = new(image, layout, null);
        ushort[] all = new ushort[converter.Width * converter.Height * converter.ChannelCount];
        for (int y = 0; y < converter.Height; y++)
        {
            converter.ConvertRow(y, all.AsSpan(y * converter.Width * converter.ChannelCount, converter.Width * converter.ChannelCount));
        }

        return (converter, all);
    }

    private static ushort[] U(params int[] values) => values.Select(v => (ushort)v).ToArray();

    // Full-range YCbCr to RGB at 8 bits, as IEC 61966-2-1 Amd 1 gives it, with the chroma centred on 128.
    private static int[] RgbFromSycc(int y, int cb, int cr)
    {
        double[] rgb =
        [
            y + (1.402 * (cr - 128)),
            y - (0.344136 * (cb - 128)) - (0.714136 * (cr - 128)),
            y + (1.772 * (cb - 128)),
        ];

        return rgb.Select(v => Math.Clamp((int)Math.Floor(v + 0.5), 0, 255)).ToArray();
    }

    [Fact]
    public void Grey_RawCodestream_ReadsOneComponentAsGrey()
    {
        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(Jpeg2000ColorMetadata.Empty, Plane(8, 0, 128, 255, 7)));

        Assert.True(c.IsGray);
        Assert.False(c.HasAlpha);
        Assert.Equal(8, c.Bits);
        Assert.Equal(U(0, 128, 255, 7), s);
    }

    [Fact]
    public void GreyAlpha_RawCodestream_ReadsTwoComponents()
    {
        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(Jpeg2000ColorMetadata.Empty, Plane(8, 10, 20), Plane(8, 255, 100)));

        Assert.True(c.IsGray);
        Assert.True(c.HasAlpha);
        Assert.Equal(U(10, 255, 20, 100), s);
    }

    [Fact]
    public void Rgb_RawCodestream_ReadsThreeComponents()
    {
        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(Jpeg2000ColorMetadata.Empty, Plane(8, 1, 4), Plane(8, 2, 5), Plane(8, 3, 6)));

        Assert.False(c.IsGray);
        Assert.False(c.HasAlpha);
        Assert.Equal(U(1, 2, 3, 4, 5, 6), s);
    }

    [Fact]
    public void Rgba_RawCodestream_TakesTheFourthComponentAsOpacityAndDropsTheRest()
    {
        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(Jpeg2000ColorMetadata.Empty, Plane(8, 1), Plane(8, 2), Plane(8, 3), Plane(8, 4), Plane(8, 99)));

        Assert.True(c.HasAlpha);
        Assert.Equal(U(1, 2, 3, 4), s);
    }

    [Fact]
    public void Srgb_WithOneExtraChannel_IsRgba()
    {
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(16)]);

        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(metadata, Plane(8, 1), Plane(8, 2), Plane(8, 3), Plane(8, 4)));

        Assert.True(c.HasAlpha);
        Assert.Equal(U(1, 2, 3, 4), s);
    }

    [Fact]
    public void Greyscale_WithExtraChannels_KeepsTheFirstAsOpacity()
    {
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(17)]);

        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(metadata, Plane(8, 9), Plane(8, 8), Plane(8, 7)));

        Assert.True(c.IsGray);
        Assert.Equal(U(9, 8), s);
    }

    [Fact]
    public void ColorSpaceWithTooFewChannels_FallsBackToTheChannelCount()
    {
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(16)]);

        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(metadata, Plane(8, 5)));

        Assert.True(c.IsGray);
        Assert.Equal(U(5), s);
    }

    [Fact]
    public void UnsupportedEnumeratedColorSpace_IsReadAsItsChannelCountImplies()
    {
        Jpeg2000ColorMetadata lab = Metadata([new Jpeg2000ColorSpecification(Jpeg2000ColorMethod.Enumerated, 0, 0, 14, new byte[8])]);

        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(lab, Plane(8, 50), Plane(8, 60), Plane(8, 70)));

        Assert.False(c.IsGray);
        Assert.Equal(U(50, 60, 70), s);
    }

    [Fact]
    public void Sycc_ConvertsToRgb()
    {
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(18)]);

        (_, ushort[] s) = Convert(Row(metadata, Plane(8, 128, 100), Plane(8, 100, 128), Plane(8, 200, 128)));

        Assert.Equal(U([.. RgbFromSycc(128, 100, 200), .. RgbFromSycc(100, 128, 128)]), s);
    }

    [Fact]
    public void Sycc_ClampsToTheRange()
    {
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(18)]);

        (_, ushort[] s) = Convert(Row(metadata, Plane(8, 255), Plane(8, 0), Plane(8, 255)));

        Assert.Equal(U(RgbFromSycc(255, 0, 255)), s);
    }

    [Fact]
    public void Cmyk_UsesTheCmykToRgbFormula()
    {
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(12)]);

        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(
            metadata,
            Plane(8, 0, 255, 51, 0),
            Plane(8, 0, 0, 102, 0),
            Plane(8, 0, 0, 0, 0),
            Plane(8, 0, 0, 0, 255)));

        Assert.False(c.IsGray);
        Assert.False(c.HasAlpha);
        Assert.Equal(U(255, 255, 255, 0, 255, 255, 204, 153, 255, 0, 0, 0), s);
    }

    [Fact]
    public void Cmyk_WithAnExtraChannel_KeepsItAsAlpha()
    {
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(12)]);

        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(metadata, Plane(8, 0), Plane(8, 0), Plane(8, 0), Plane(8, 255), Plane(8, 77)));

        Assert.True(c.HasAlpha);
        Assert.Equal(U(0, 0, 0, 77), s);
    }

    [Fact]
    public void Palette_MapsIndicesThroughTheColumnsInMappingOrder()
    {
        Jpeg2000Palette palette = new(3, [8, 8, 8], [false, false, false], [10, 20, 30, 40, 50, 60, 70, 80, 90]);
        Jpeg2000ColorMetadata metadata = Metadata(
            [Enumerated(16)],
            palette,
            [new(0, true, 0), new(0, true, 1), new(0, true, 2)]);

        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(metadata, Plane(8, 0, 1, 2, 1)));

        Assert.False(c.IsGray);
        Assert.Equal(U(10, 20, 30, 40, 50, 60, 70, 80, 90, 40, 50, 60), s);
    }

    [Fact]
    public void Palette_WithoutAMapping_UsesComponentZeroThroughEveryColumn()
    {
        Jpeg2000Palette palette = new(2, [8, 8, 8], [false, false, false], [1, 2, 3, 4, 5, 6]);

        (_, ushort[] s) = Convert(Row(Metadata(palette: palette), Plane(8, 1, 0)));

        Assert.Equal(U(4, 5, 6, 1, 2, 3), s);
    }

    [Fact]
    public void Palette_IndexPastTheTable_UsesTheLastEntry()
    {
        Jpeg2000Palette palette = new(2, [8], [false], [7, 9]);
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(17)], palette, [new(0, true, 0)]);

        (_, ushort[] s) = Convert(Row(metadata, Plane(8, 0, 1, 200)));

        Assert.Equal(U(7, 9, 9), s);
    }

    [Fact]
    public void Palette_ScalesEachColumnFromItsOwnDepth()
    {
        Jpeg2000Palette palette = new(2, [4, 12], [false, false], [15, 4095, 0, 2048]);
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(17)], palette, [new(0, true, 0), new(0, true, 1)]);

        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(metadata, Plane(8, 0, 1)));

        Assert.Equal(16, c.Bits);
        Assert.Equal(U(65535, 65535, 0, ScaleTo16(2048, 4095)), s);
    }

    [Fact]
    public void Palette_SignedColumnGetsTheOffset_AndDeepColumnsCountAs31Bits()
    {
        Jpeg2000Palette palette = new(2, [8, 38], [true, false], [-128, 0, 127, 0x7FFF_FFFF]);
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(17)], palette, [new(0, true, 0), new(0, true, 1)]);

        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(metadata, Plane(8, 0, 1)));

        Assert.Equal(16, c.Bits);
        Assert.Equal(U(ScaleTo16(0, 255), 0, ScaleTo16(255, 255), 65535), s);
    }

    [Fact]
    public void Palette_SignedIndexComponentGetsTheOffset()
    {
        Jpeg2000Palette palette = new(256, [8], [false], Enumerable.Range(0, 256).Select(i => 255 - i).ToArray());
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(17)], palette, [new(0, true, 0)]);

        (_, ushort[] s) = Convert(Row(metadata, Component(2, 1, 8, true, [-128, 127])));

        Assert.Equal(U(255, 0), s);
    }

    [Fact]
    public void ChannelDefinitions_ReorderTheColourChannels()
    {
        Jpeg2000ColorMetadata metadata = Metadata(
            [Enumerated(16)],
            definitions: [new(0, Jpeg2000ChannelType.Color, 3), new(1, Jpeg2000ChannelType.Color, 2), new(2, Jpeg2000ChannelType.Color, 1)]);

        (_, ushort[] s) = Convert(Row(metadata, Plane(8, 30), Plane(8, 20), Plane(8, 10)));

        Assert.Equal(U(10, 20, 30), s);
    }

    [Fact]
    public void ChannelDefinitions_OpacityMayComeFirst()
    {
        Jpeg2000ColorMetadata metadata = Metadata(
            [Enumerated(16)],
            definitions: [new(0, Jpeg2000ChannelType.Opacity, 0), new(1, Jpeg2000ChannelType.Color, 1), new(2, Jpeg2000ChannelType.Color, 2), new(3, Jpeg2000ChannelType.Color, 3)]);

        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(metadata, Plane(8, 200), Plane(8, 1), Plane(8, 2), Plane(8, 3)));

        Assert.True(c.HasAlpha);
        Assert.Equal(U(1, 2, 3, 200), s);
    }

    [Fact]
    public void ChannelDefinitions_DropUnspecifiedChannels()
    {
        Jpeg2000ColorMetadata metadata = Metadata(
            [Enumerated(17)],
            definitions: [new(0, Jpeg2000ChannelType.Unspecified, 65535), new(1, Jpeg2000ChannelType.Color, 1), new(2, Jpeg2000ChannelType.Opacity, 0)]);

        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(metadata, Plane(8, 99), Plane(8, 42), Plane(8, 7)));

        Assert.True(c.IsGray);
        Assert.Equal(U(42, 7), s);
    }

    [Fact]
    public void ChannelDefinitions_ThatMissAColourChannel_AreIgnored()
    {
        Jpeg2000ColorMetadata metadata = Metadata(
            [Enumerated(16)],
            definitions: [new(0, Jpeg2000ChannelType.Color, 1), new(1, Jpeg2000ChannelType.Color, 3)]);

        (_, ushort[] s) = Convert(Row(metadata, Plane(8, 1), Plane(8, 2), Plane(8, 3)));

        Assert.Equal(U(1, 2, 3), s);
    }

    [Fact]
    public void ChannelDefinitions_WithAPalette_AddressMappingEntries()
    {
        Jpeg2000Palette palette = new(2, [8, 8], [false, false], [10, 20, 30, 40]);
        Jpeg2000ColorMetadata metadata = Metadata(
            [Enumerated(17)],
            palette,
            [new(0, true, 0), new(0, true, 1)],
            [new(1, Jpeg2000ChannelType.Color, 1), new(0, Jpeg2000ChannelType.Opacity, 0)]);

        (_, ushort[] s) = Convert(Row(metadata, Plane(8, 0, 1)));

        Assert.Equal(U(20, 10, 40, 30), s);
    }

    [Fact]
    public void PremultipliedOpacity_IsDividedOutOfTheColour()
    {
        Jpeg2000ColorMetadata metadata = Metadata(
            [Enumerated(16)],
            definitions: [new(0, Jpeg2000ChannelType.Color, 1), new(1, Jpeg2000ChannelType.Color, 2), new(2, Jpeg2000ChannelType.Color, 3), new(3, Jpeg2000ChannelType.PremultipliedOpacity, 0)]);

        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(
            metadata,
            Plane(8, 100, 100, 5),
            Plane(8, 50, 50, 5),
            Plane(8, 0, 0, 5),
            Plane(8, 200, 0, 255)));

        Assert.True(c.HasAlpha);

        Assert.Equal(U(128, 64, 0, 200, 0, 0, 0, 0, 5, 5, 5, 255), s);
    }

    [Fact]
    public void Opacity_IsLeftAlone()
    {
        Jpeg2000ColorMetadata metadata = Metadata(
            [Enumerated(16)],
            definitions: [new(0, Jpeg2000ChannelType.Color, 1), new(1, Jpeg2000ChannelType.Color, 2), new(2, Jpeg2000ChannelType.Color, 3), new(3, Jpeg2000ChannelType.Opacity, 0)]);

        (_, ushort[] s) = Convert(Row(metadata, Plane(8, 100), Plane(8, 50), Plane(8, 0), Plane(8, 200)));

        Assert.Equal(U(100, 50, 0, 200), s);
    }

    [Fact]
    public void SignedSamples_GetTheOffset()
    {
        (_, ushort[] s) = Convert(Row(Jpeg2000ColorMetadata.Empty, Component(3, 1, 8, true, [-128, 0, 127])));

        Assert.Equal(U(0, 128, 255), s);
    }

    [Fact]
    public void SignedSamples_PastTheRange_AreClamped()
    {
        (_, ushort[] s) = Convert(Row(Jpeg2000ColorMetadata.Empty, Component(2, 1, 8, true, [-300, 300])));

        Assert.Equal(U(0, 255), s);
    }

    [Fact]
    public void TwelveBitSamples_ScaleTo16Bits()
    {
        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(Jpeg2000ColorMetadata.Empty, Plane(12, 0, 1, 2048, 4095)));

        Assert.Equal(16, c.Bits);
        Assert.Equal(U(0, ScaleTo16(1, 4095), ScaleTo16(2048, 4095), 65535), s);
    }

    [Fact]
    public void SixteenBitSamples_AreKept()
    {
        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(Jpeg2000ColorMetadata.Empty, Plane(16, 0, 1234, 65535)));

        Assert.Equal(16, c.Bits);
        Assert.Equal(U(0, 1234, 65535), s);
    }

    [Fact]
    public void ShallowSamples_ScaleTo8Bits()
    {
        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(Jpeg2000ColorMetadata.Empty, Plane(4, 0, 5, 15), Plane(1, 0, 1, 1)));

        Assert.Equal(8, c.Bits);
        Assert.Equal(U(0, 0, 85, 255, 255, 255), s);
    }

    [Fact]
    public void MixedDepths_ScaleEveryChannelToTheDeepest()
    {
        (Jpeg2000ColorConverter c, ushort[] s) = Convert(Row(Jpeg2000ColorMetadata.Empty, Plane(8, 255), Plane(12, 4095), Plane(8, 0), Plane(8, 128)));

        Assert.Equal(16, c.Bits);
        Assert.Equal(U(65535, 65535, 0, ScaleTo16(128, 255)), s);
    }

    [Fact]
    public void DroppedChannels_DoNotRaiseTheDepth()
    {
        (Jpeg2000ColorConverter c, _) = Convert(Row(Jpeg2000ColorMetadata.Empty, Plane(8, 1), Plane(8, 2), Plane(8, 3), Plane(8, 4), Plane(16, 5)));

        Assert.Equal(8, c.Bits);
    }

    [Fact]
    public void Subsampling_ReplicatesAcrossTheReferenceGrid()
    {
        Jpeg2000Component y = Component(4, 2, 8, false, [1, 2, 3, 4, 5, 6, 7, 8]);
        Jpeg2000Component cb = Component(2, 1, 8, false, [10, 20], 2, 2);
        Jpeg2000Component cr = Component(2, 1, 8, false, [30, 40], 2, 2);

        (_, ushort[] s) = Convert(Raw(Metadata([Enumerated(16)]), 4, 2, 0, 0, y, cb, cr));

        Assert.Equal(
            U(1, 10, 30, 2, 10, 30, 3, 20, 40, 4, 20, 40, 5, 10, 30, 6, 10, 30, 7, 20, 40, 8, 20, 40),
            s);
    }

    [Theory]
    [InlineData(0, new[] { 0, 0, 1, 1, 2 })]

    [InlineData(1, new[] { 0, 0, 0, 1, 1 })]
    [InlineData(2, new[] { 0, 0, 1, 1, 2 })]
    [InlineData(3, new[] { 0, 0, 0, 1, 1 })]
    public void Subsampling_RespectsTheImageOffset(int originX, int[] expected)
    {
        // Xsiz is origin + 5, so the component has ceil((origin + 5) / 2) - ceil(origin / 2) samples.
        int count = ((originX + 5 + 1) / 2) - ((originX + 1) / 2);
        Jpeg2000Component chroma = Component(count, 1, 8, false, Enumerable.Range(0, count).Select(i => 10 * (i + 1)).ToArray(), 2, 1);
        Jpeg2000Component full = Component(5, 1, 8, false, [0, 0, 0, 0, 0]);

        (_, ushort[] s) = Convert(Raw(Metadata([Enumerated(16)]), 5, 1, originX, 0, full, chroma, chroma));

        Assert.Equal(expected.Select(i => (ushort)(10 * (i + 1))).ToArray(), Enumerable.Range(0, 5).Select(x => s[(x * 3) + 1]).ToArray());
    }

    [Fact]
    public void Subsampling_RespectsTheVerticalImageOffset()
    {
        Jpeg2000Component full = Component(1, 4, 8, false, [0, 0, 0, 0]);
        Jpeg2000Component chroma = Component(1, 2, 8, false, [10, 20], 1, 2);

        (_, ushort[] s) = Convert(Raw(Metadata([Enumerated(16)]), 1, 4, 0, 1, full, chroma, chroma));

        Assert.Equal(U(10, 10, 10, 20), new[] { s[1], s[4], s[7], s[10] });
    }

    [Fact]
    public void ComponentMapping_PastTheCodestream_Throws()
    {
        Jpeg2000ColorMetadata metadata = Metadata(mappings: [new(1, false, 0)]);

        Assert.Throws<InvalidImageContentException>(() => Convert(Row(metadata, Plane(8, 1))));
    }

    [Fact]
    public void Layout_PicksTheColourSpecificationWithTheHighestPrecedence()
    {
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(17, 0), Enumerated(16, 1)]);

        Jpeg2000ColorLayout layout = Jpeg2000ColorLayout.Create(metadata, 3);

        Assert.Equal(Jpeg2000ColorKind.Rgb, layout.Kind);
    }

    [Fact]
    public void Layout_EqualPrecedence_PicksTheFirstColourSpecification()
    {
        Jpeg2000ColorMetadata metadata = Metadata([Enumerated(17, 0), Enumerated(12, 1), Enumerated(16, 1)]);

        Jpeg2000ColorLayout layout = Jpeg2000ColorLayout.Create(metadata, 4);

        Assert.Equal(Jpeg2000ColorKind.Cmyk, layout.Kind);
    }

    // Each specification that cannot be used started another scan of the list.
    [Fact]
    public void Layout_ManyUnusableColourSpecifications_ReadsEachAFixedNumberOfTimes()
    {
        const int Count = 1_000;
        CountedList<Jpeg2000ColorSpecification> colors = new([.. Enumerable.Repeat(Enumerated(20), Count), Enumerated(17)]);

        Jpeg2000ColorLayout layout = Jpeg2000ColorLayout.Create(new Jpeg2000ColorMetadata(colors, null, [], []), 1);

        Assert.Equal(Jpeg2000ColorKind.Gray, layout.Kind);
        Assert.InRange(colors.Reads, 1, 10 * Count);
    }

    [Fact]
    public void Layout_SkipsAnIccProfileThatIsNotValid()
    {
        Jpeg2000ColorMetadata metadata = Metadata([new Jpeg2000ColorSpecification(Jpeg2000ColorMethod.RestrictedIcc, 1, 0, 0, [1, 2, 3]), Enumerated(17, 0)]);

        Jpeg2000ColorLayout layout = Jpeg2000ColorLayout.Create(metadata, 1);

        Assert.Equal(Jpeg2000ColorKind.Gray, layout.Kind);
        Assert.Null(layout.Profile);
    }

    // T.803's file5.jp2 and file7.jp2: a restricted ICC profile, and the JPX code for ROMM-RGB (21) or e-sRGB (20)
    // at a higher precedence.
    [Theory]
    [InlineData(20u)]
    [InlineData(21u)]
    public void Layout_SkipsAnEnumeratedColourSpaceItCannotUse(uint colorSpace)
    {
        byte[] rgb = IccProfileFactory.CreateSrgb().ToByteArray();
        Jpeg2000ColorMetadata metadata = Metadata([new Jpeg2000ColorSpecification(Jpeg2000ColorMethod.RestrictedIcc, 0, 1, 0, rgb), Enumerated(colorSpace, 1)]);

        Jpeg2000ColorLayout layout = Jpeg2000ColorLayout.Create(metadata, 3);

        Assert.Equal(Jpeg2000ColorKind.Rgb, layout.Kind);
        Assert.Equal(rgb, layout.Profile.ToByteArray());
    }

    [Fact]
    public void Layout_ReadsTheColourSpaceOfAnIccProfile()
    {
        byte[] rgb = IccProfileFactory.CreateSrgb().ToByteArray();
        byte[] gray = IccProfileFactory.CreateGray(IccToneCurve.Srgb).ToByteArray();

        Jpeg2000ColorLayout rgbLayout = Jpeg2000ColorLayout.Create(Metadata([new Jpeg2000ColorSpecification(Jpeg2000ColorMethod.RestrictedIcc, 0, 0, 0, rgb)]), 3);
        Jpeg2000ColorLayout grayLayout = Jpeg2000ColorLayout.Create(Metadata([new Jpeg2000ColorSpecification(Jpeg2000ColorMethod.AnyIcc, 0, 0, 0, gray)]), 2);

        Assert.Equal(Jpeg2000ColorKind.Rgb, rgbLayout.Kind);
        Assert.Equal(rgb, rgbLayout.Profile.ToByteArray());
        Assert.Equal(Jpeg2000ColorKind.Gray, grayLayout.Kind);
        Assert.True(grayLayout.HasAlpha);
    }

    [Fact]
    public void CreateImage_FillsEveryPixelTypeExactly()
    {
        ushort[] grey = Enumerable.Range(0, 256).Select(i => (ushort)i).ToArray();
        Jpeg2000ColorConverter converter = new(Row(Jpeg2000ColorMetadata.Empty, Plane(8, grey.Select(v => (int)v).ToArray())), Jpeg2000ColorLayout.Create(Jpeg2000ColorMetadata.Empty, 1), null);

        using Image<L8> l8 = Jpeg2000Decoder.CreateImage<L8>(Configuration.Default, converter, new ImageMetadata(), TestContext.Current.CancellationToken);
        using Image<Rgb24> rgb = Jpeg2000Decoder.CreateImage<Rgb24>(Configuration.Default, converter, new ImageMetadata(), TestContext.Current.CancellationToken);
        using Image<Rgba64> rgba = Jpeg2000Decoder.CreateImage<Rgba64>(Configuration.Default, converter, new ImageMetadata(), TestContext.Current.CancellationToken);

        for (int x = 0; x < 256; x++)
        {
            Assert.Equal(x, l8[x, 0].PackedValue);
            Assert.Equal(new Rgb24((byte)x, (byte)x, (byte)x), rgb[x, 0]);
            Assert.Equal(new Rgba64((ushort)(x * 257), (ushort)(x * 257), (ushort)(x * 257), ushort.MaxValue), rgba[x, 0]);
        }
    }

    [Fact]
    public void CreateImage_KeepsAll16Bits()
    {
        int[] values = Enumerable.Range(0, 65536).ToArray();
        Jpeg2000RawImage raw = Row(Jpeg2000ColorMetadata.Empty, Plane(16, values));
        Jpeg2000ColorConverter converter = new(raw, Jpeg2000ColorLayout.Create(Jpeg2000ColorMetadata.Empty, 1), null);

        using Image<L16> image = Jpeg2000Decoder.CreateImage<L16>(Configuration.Default, converter, new ImageMetadata(), TestContext.Current.CancellationToken);

        for (int x = 0; x < values.Length; x++)
        {
            Assert.Equal(x, image[x, 0].PackedValue);
        }
    }

    [Fact]
    public void CreateImage_GreyAlphaAndRgba_PlaceEachChannel()
    {
        Jpeg2000ColorConverter greyAlpha = new(Row(Jpeg2000ColorMetadata.Empty, Plane(8, 10), Plane(8, 20)), Jpeg2000ColorLayout.Create(Jpeg2000ColorMetadata.Empty, 2), null);
        Jpeg2000ColorConverter rgba = new(Row(Jpeg2000ColorMetadata.Empty, Plane(8, 1), Plane(8, 2), Plane(8, 3), Plane(8, 4)), Jpeg2000ColorLayout.Create(Jpeg2000ColorMetadata.Empty, 4), null);

        using Image<La16> la = Jpeg2000Decoder.CreateImage<La16>(Configuration.Default, greyAlpha, new ImageMetadata(), TestContext.Current.CancellationToken);
        using Image<Rgba32> color = Jpeg2000Decoder.CreateImage<Rgba32>(Configuration.Default, rgba, new ImageMetadata(), TestContext.Current.CancellationToken);

        Assert.Equal(new La16(10, 20), la[0, 0]);
        Assert.Equal(new Rgba32(1, 2, 3, 4), color[0, 0]);
    }

    [Fact]
    public void CreateImage_Cancelled_Throws()
    {
        Jpeg2000ColorConverter converter = new(Row(Jpeg2000ColorMetadata.Empty, Plane(8, 1)), Jpeg2000ColorLayout.Create(Jpeg2000ColorMetadata.Empty, 1), null);
        using System.Threading.CancellationTokenSource source = new();
        source.Cancel();

        Assert.Throws<OperationCanceledException>(() => Jpeg2000Decoder.CreateImage<L8>(Configuration.Default, converter, new ImageMetadata(), source.Token));
    }

    private static int ScaleTo16(int value, int max) => (int)Math.Round(value * 65535.0 / max, MidpointRounding.AwayFromZero);

    /// <summary>
    /// A list that counts the reads of its items.
    /// </summary>
    private sealed class CountedList<T>(T[] items) : IReadOnlyList<T>
    {
        public long Reads { get; private set; }

        public int Count => items.Length;

        public T this[int index]
        {
            get
            {
                this.Reads++;
                return items[index];
            }
        }

        public IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; i < items.Length; i++)
            {
                yield return this[i];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }
}
