// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Processing.Processors.Transforms;

using Xunit;

namespace PinataLabs.ImagePastel.Tests.Processing.Transforms;

[Trait("Category", "Processors")]
public class OnePixelTransformTests
{
    private static readonly L8 Color = new L8(200);

    public static TheoryData<int, int, string, bool> OnePixelImages
    {
        get
        {
            var data = new TheoryData<int, int, string, bool>();
            foreach (string sampler in new[] { nameof(KnownResamplers.Bicubic), nameof(KnownResamplers.Triangle), nameof(KnownResamplers.Lanczos3) })
            {
                foreach (bool projective in new[] { false, true })
                {
                    data.Add(1, 10, sampler, projective);
                    data.Add(10, 1, sampler, projective);
                    data.Add(1, 1, sampler, projective);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(OnePixelImages))]
    public void RotatedOnePixelImageKeepsItsColor(int width, int height, string samplerName, bool projective)
    {
        IResampler sampler = TestUtils.GetResampler(samplerName);
        using var image = new Image<L8>(width, height, Color);

        image.Mutate(x => Rotate45(x, sampler, projective));

        AssertDrawnInSourceColor(image);
    }

    [Fact]
    public void RotateKeepsOnePixelWideImage()
    {
        using var image = new Image<L8>(1, 10, Color);
        image.Mutate(x => x.Rotate(45));
        AssertDrawnInSourceColor(image);
    }

    [Fact]
    public void SkewKeepsOnePixelWideImage()
    {
        using var image = new Image<L8>(1, 10, Color);
        image.Mutate(x => x.Skew(20, 0));

        Assert.Equal(new Size(5, 10), image.Size());
        AssertDrawnInSourceColor(image);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnePixelWideImageIsNotDrawnWiderThanTwoPixelImage(bool projective)
    {
        int one = CountDrawn(1, 10, projective);
        int two = CountDrawn(2, 10, projective);

        Assert.InRange(one, 8, two - 1);
    }

    [Theory]
    [InlineData(2, 28, false)]
    [InlineData(2, 28, true)]
    [InlineData(10, 124, false)]
    [InlineData(10, 124, true)]
    public void EdgesOfWiderImagesDoNotChange(int width, int expected, bool projective)
        => Assert.Equal(expected, CountDrawn(width, 10, projective));

    private static int CountDrawn(int width, int height, bool projective)
    {
        using var image = new Image<L8>(width, height, Color);
        image.Mutate(x => Rotate45(x, KnownResamplers.Bicubic, projective));
        return CountDrawn(image);
    }

    private static int CountDrawn(Image<L8> image)
    {
        var pixels = new L8[image.Width * image.Height];
        image.CopyPixelDataTo(pixels);
        return Array.FindAll(pixels, p => p.PackedValue != 0).Length;
    }

    private static void AssertDrawnInSourceColor(Image<L8> image)
    {
        var pixels = new L8[image.Width * image.Height];
        image.CopyPixelDataTo(pixels);

        L8[] drawn = Array.FindAll(pixels, p => p.PackedValue != 0);
        Assert.NotEmpty(drawn);
        Assert.All(drawn, p => Assert.Equal(Color, p));
    }

    private static void Rotate45(IImageProcessingContext context, IResampler sampler, bool projective)
    {
        if (projective)
        {
            context.Transform(new ProjectiveTransformBuilder().AppendRotationDegrees(45), sampler);
        }
        else
        {
            context.Transform(new AffineTransformBuilder().AppendRotationDegrees(45), sampler);
        }
    }
}
