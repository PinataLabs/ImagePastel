// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Numerics;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Processing;

/// <summary>
/// Processors that divide the colors by alpha must keep the transparent pixels of float images at 0.
/// </summary>
[Trait("Category", "Processors")]
public class TransparentFloatPixelTests
{
    private static readonly Dictionary<string, Action<IImageProcessingContext>> Operations = new()
    {
        ["Rotate"] = x => x.Rotate(45),
        ["Skew"] = x => x.Skew(20, 0),
        ["RotateAndGaussianBlur"] = x => x.Rotate(45).GaussianBlur(1),
        ["Resize"] = x => x.Resize(5, 5),
        ["GaussianBlur"] = x => x.GaussianBlur(2),
        ["BoxBlur"] = x => x.BoxBlur(),
        ["BokehBlur"] = x => x.BokehBlur(4, 2, 3),
        ["ProjectiveTransform"] = x => x.Transform(new ProjectiveTransformBuilder().AppendTaper(TaperSide.Left, TaperCorner.Both, 0.5F)),
    };

    [Fact]
    public void TransparentImage_StaysTransparentBlack()
        => FeatureTestRunner.RunWithHwIntrinsicsFeature(
            () => VerifyTransparentPixels(default),
            HwIntrinsics.AllowAll | HwIntrinsics.DisableAVX2 | HwIntrinsics.DisableHWIntrinsic);

    [Fact]
    public void OpaqueImage_IsTransparentBlackWhereItHasNoPixels()
        => FeatureTestRunner.RunWithHwIntrinsicsFeature(
            () => VerifyTransparentPixels(new RgbaVector(1, 0.5F, 0.2F, 1)),
            HwIntrinsics.AllowAll | HwIntrinsics.DisableAVX2 | HwIntrinsics.DisableHWIntrinsic);

    // Integer formats clamp a color that is infinite, so the transparent pixels became white.
    [Fact]
    public void BokehBlur_TransparentRgba64Image_StaysTransparentBlack()
        => FeatureTestRunner.RunWithHwIntrinsicsFeature(
            () =>
            {
                using var image = new Image<Rgba64>(10, 10);

                image.Mutate(x => x.BokehBlur(4, 2, 3));

                Assert.Equal(default, image[5, 5]);
            },
            HwIntrinsics.AllowAll | HwIntrinsics.DisableHWIntrinsic);

    private static void VerifyTransparentPixels(RgbaVector color)
    {
        foreach ((string name, Action<IImageProcessingContext> operation) in Operations)
        {
            using var image = new Image<RgbaVector>(10, 10, color);

            image.Mutate(operation);

            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    var pixel = image[x, y].ToVector4();
                    bool isNaN = float.IsNaN(pixel.X) || float.IsNaN(pixel.Y) || float.IsNaN(pixel.Z) || float.IsNaN(pixel.W);
                    Assert.False(isNaN, $"{name}: {pixel} at {x},{y}");
                    Assert.True(pixel.W != 0 || pixel == Vector4.Zero, $"{name}: {pixel} at {x},{y}");
                    Assert.True(color.A != 0 || pixel == Vector4.Zero, $"{name}: {pixel} at {x},{y}");
                }
            }
        }
    }
}
