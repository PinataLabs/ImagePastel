// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using PinataLabs.ImagePastel.Advanced;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Processing.Processors.Convolution;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;
using Xunit.Sdk;

namespace PinataLabs.ImagePastel.Tests.Processing.Processors.Convolution;

[Trait("Category", "Processors")]
public class BokehBlurTest
{
    private static readonly string Components10x2 = @"
        [[ 0.00451261+0.0165137j   0.02161237-0.00299122j  0.00387479-0.02682816j
          -0.02752798-0.01788438j -0.03553877+0.0154543j  -0.01428268+0.04224722j
           0.01747482+0.04687464j  0.04243676+0.03451751j  0.05564306+0.01742537j
           0.06040984+0.00459225j  0.06136251+0.0j         0.06040984+0.00459225j
           0.05564306+0.01742537j  0.04243676+0.03451751j  0.01747482+0.04687464j
          -0.01428268+0.04224722j -0.03553877+0.0154543j  -0.02752798-0.01788438j
           0.00387479-0.02682816j  0.02161237-0.00299122j  0.00451261+0.0165137j ]]
        [[-0.00227282+0.002851j   -0.00152245+0.00604545j  0.00135338+0.00998296j
           0.00698622+0.01370844j  0.0153483+0.01605112j   0.02565295+0.01611732j
           0.03656958+0.01372368j  0.04662725+0.00954624j  0.05458942+0.00491277j
           0.05963937+0.00133843j  0.06136251+0.0j         0.05963937+0.00133843j
           0.05458942+0.00491277j  0.04662725+0.00954624j  0.03656958+0.01372368j
           0.02565295+0.01611732j  0.0153483+0.01605112j   0.00698622+0.01370844j
           0.00135338+0.00998296j -0.00152245+0.00604545j -0.00227282+0.002851j  ]]";

    [Theory]
    [InlineData(-10, 2, 3f)]
    [InlineData(-1, 2, 3f)]
    [InlineData(0, 2, 3f)]
    [InlineData(20, -1, 3f)]
    [InlineData(20, -0, 3f)]
    [InlineData(20, 4, -10f)]
    [InlineData(20, 4, 0f)]
    public void VerifyBokehBlurProcessorArguments_Fail(int radius, int components, float gamma)
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => new BokehBlurProcessor(radius, components, gamma));

    [Fact]
    public void VerifyComplexComponents()
    {
        // Get the saved components
        var components = new List<Complex64[]>();
        foreach (Match match in Regex.Matches(Components10x2, @"\[\[(.*?)\]\]", RegexOptions.Singleline))
        {
            string[] values = match.Groups[1].Value.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            Complex64[] component = values.Select(
                value =>
                    {
                        Match pair = Regex.Match(value, @"([+-]?\d+\.\d+)([+-]?\d+\.\d+)j");
                        return new Complex64(
                            float.Parse(pair.Groups[1].Value, CultureInfo.InvariantCulture),
                            float.Parse(pair.Groups[2].Value, CultureInfo.InvariantCulture));
                    }).ToArray();
            components.Add(component);
        }

        // Make sure the kernel components are the same
        using (var image = new Image<Rgb24>(1, 1))
        {
            Configuration configuration = image.GetConfiguration();
            var definition = new BokehBlurProcessor(10, BokehBlurProcessor.DefaultComponents, BokehBlurProcessor.DefaultGamma);
            using (var processor = (BokehBlurProcessor<Rgb24>)definition.CreatePixelSpecificProcessor(configuration, image, image.Bounds()))
            {
                Assert.Equal(components.Count, processor.Kernels.Count);
                foreach ((Complex64[] a, Complex64[] b) in components.Zip(processor.Kernels, (a, b) => (a, b)))
                {
                    Span<Complex64> spanA = a.AsSpan(), spanB = b.AsSpan();
                    Assert.Equal(spanA.Length, spanB.Length);
                    for (int i = 0; i < spanA.Length; i++)
                    {
                        Assert.True(Math.Abs(Math.Abs(spanA[i].Real) - Math.Abs(spanB[i].Real)) < 0.0001f);
                        Assert.True(Math.Abs(Math.Abs(spanA[i].Imaginary) - Math.Abs(spanB[i].Imaginary)) < 0.0001f);
                    }
                }
            }
        }
    }

    public sealed class BokehBlurInfo : IXunitSerializable
    {
        public int Radius { get; set; }

        public int Components { get; set; }

        public float Gamma { get; set; }

        public void Deserialize(IXunitSerializationInfo info)
        {
            this.Radius = info.GetValue<int>(nameof(this.Radius));
            this.Components = info.GetValue<int>(nameof(this.Components));
            this.Gamma = info.GetValue<float>(nameof(this.Gamma));
        }

        public void Serialize(IXunitSerializationInfo info)
        {
            info.AddValue(nameof(this.Radius), this.Radius, typeof(int));
            info.AddValue(nameof(this.Components), this.Components, typeof(int));
            info.AddValue(nameof(this.Gamma), this.Gamma, typeof(float));
        }

        public override string ToString() => $"R{this.Radius}_C{this.Components}_G{this.Gamma}";
    }

    public static readonly TheoryData<BokehBlurInfo> BokehBlurValues = new TheoryData<BokehBlurInfo>
    {
        new BokehBlurInfo { Radius = 8, Components = 1, Gamma = 1 },
        new BokehBlurInfo { Radius = 16, Components = 1, Gamma = 3 },
        new BokehBlurInfo { Radius = 16, Components = 2, Gamma = 3 }
    };

    public static readonly string[] TestFiles =
        {
            TestImages.Png.CalliphoraPartial,
            TestImages.Png.Bike,
            TestImages.Png.BikeGrayscale,
            TestImages.Png.Cross,
        };

    [Theory]
    [WithFileCollection(nameof(TestFiles), nameof(BokehBlurValues), PixelTypes.Rgba32)]
    [WithSolidFilledImages(nameof(BokehBlurValues), 50, 50, "Red", PixelTypes.Rgba32)]
    [WithTestPatternImages(nameof(BokehBlurValues), 200, 100, PixelTypes.Rgba32)]
    [WithTestPatternImages(nameof(BokehBlurValues), 23, 31, PixelTypes.Rgba32)]
    [WithTestPatternImages(nameof(BokehBlurValues), 30, 20, PixelTypes.Rgba32)]
    public void BokehBlurFilterProcessor<TPixel>(TestImageProvider<TPixel> provider, BokehBlurInfo value)
        where TPixel : unmanaged, IPixel<TPixel>
        => provider.RunValidatingProcessorTest(
            x => x.BokehBlur(value.Radius, value.Components, value.Gamma),
            testOutputDetails: value.ToString(),
            appendPixelTypeToFileName: false);

    [Theory]
    /*
     TODO: Re-enable L8 when we update the reference images.
     [WithTestPatternImages(200, 200, PixelTypes.Bgr24 | PixelTypes.Bgra32 | PixelTypes.L8)]
    */
    [WithTestPatternImages(200, 200, PixelTypes.Bgr24 | PixelTypes.Bgra32)]
    public void BokehBlurFilterProcessor_WorksWithAllPixelTypes<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
        => provider.RunValidatingProcessorTest(
            x => x.BokehBlur(8, 2, 3),
            appendSourceFileOrDescription: false);

    [Theory]
    [WithFileCollection(nameof(TestFiles), nameof(BokehBlurValues), PixelTypes.Rgba32, HwIntrinsics.AllowAll)]
    [WithFileCollection(nameof(TestFiles), nameof(BokehBlurValues), PixelTypes.Rgba32, HwIntrinsics.DisableSSE41)]
    public void BokehBlurFilterProcessor_Bounded(TestImageProvider<Rgba32> provider, BokehBlurInfo value, HwIntrinsics intrinsicsFilter)
    {
        static void RunTest(string arg1, string arg2)
        {
            TestImageProvider<Rgba32> provider =
                FeatureTestRunner.DeserializeForXunit<TestImageProvider<Rgba32>>(arg1);

            BokehBlurInfo value =
                FeatureTestRunner.DeserializeForXunit<BokehBlurInfo>(arg2);

            provider.RunValidatingProcessorTest(
            x =>
            {
                Size size = x.GetCurrentSize();
                var bounds = new Rectangle(10, 10, size.Width / 2, size.Height / 2);
                x.BokehBlur(value.Radius, value.Components, value.Gamma, bounds);
            },
            testOutputDetails: value.ToString(),
            ImageComparer.TolerantPercentage(0.05f),
            appendPixelTypeToFileName: false);
        }

        FeatureTestRunner.RunWithHwIntrinsicsFeature(
            RunTest,
            intrinsicsFilter,
            provider,
            value);
    }

    [Theory]
    [WithTestPatternImages(100, 300, PixelTypes.Bgr24)]
    public void WorksWithDiscoBuffers<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
        => provider.RunBufferCapacityLimitProcessorTest(260, c => c.BokehBlur());

    [Fact]
    public void OpaqueShapeOnTransparentBackground_KeepsItsColor()
    {
        static void RunTest()
        {
            var color = new Vector4(1, 0.5F, 0.2F, 1);

            VerifyShapeKeepsItsColor(new RgbaVector(color.X, color.Y, color.Z), 0.002F);

            // The processor stores the color as an 8-bit value after the gamma step. For a gamma of 3, half a step there
            // is 0.67 of a step for a color of 128, and 0.95 for 107. With the rounding of the result, that is one step.
            VerifyShapeKeepsItsColor(new Rgba32(255, 128, 107), 1.01F / 255);
        }

        FeatureTestRunner.RunWithHwIntrinsicsFeature(RunTest, HwIntrinsics.AllowAll | HwIntrinsics.DisableHWIntrinsic);
    }

    [Fact]
    public void MixedColorsAndAlpha_GiveFinitePixelsThatAreNotNegative()
    {
        static void RunTest()
        {
            foreach (float gamma in new[] { 1F, 2.2F, 3F })
            {
                foreach (int components in new[] { 1, 2, 5 })
                {
                    var random = new Random(544);
                    using var image = new Image<RgbaVector>(60, 60);
                    for (int y = 20; y < 40; y++)
                    {
                        for (int x = 20; x < 40; x++)
                        {
                            float alpha = x < 30 ? 1 : random.NextSingle();
                            image[x, y] = new RgbaVector(random.NextSingle(), random.NextSingle(), random.NextSingle(), alpha);
                        }
                    }

                    image.Mutate(x => x.BokehBlur(8, components, gamma));

                    for (int y = 0; y < image.Height; y++)
                    {
                        for (int x = 0; x < image.Width; x++)
                        {
                            Vector4 pixel = image[x, y].ToVector4();
                            string message = $"gamma {gamma}, {components} components: {pixel} at {x},{y}";

                            // A comparison with NaN is false.
                            Assert.True(pixel.X >= 0 && pixel.Y >= 0 && pixel.Z >= 0 && pixel.W >= 0, message);
                            Assert.True(pixel.X + pixel.Y + pixel.Z + pixel.W < float.PositiveInfinity, message);
                            Assert.True(pixel.W != 0 || pixel == Vector4.Zero, message);
                        }
                    }
                }
            }
        }

        FeatureTestRunner.RunWithHwIntrinsicsFeature(RunTest, HwIntrinsics.AllowAll | HwIntrinsics.DisableHWIntrinsic);
    }

    // ToVector4 does not return values from 0 to 1 for these formats.
    // The processor stores 8-bit values after the gamma step. For a gamma of 3, half a step there is 1.05 steps for the
    // darkest color, 0.4. With the rounding of the result, that is less than two steps.
    [Fact]
    public void Byte4_GivesTheSameColorsAsRgbaVector() => VerifyMatchesRgbaVector<Byte4>(2F / 255, true);

    [Fact]
    public void NormalizedByte4_GivesTheSameColorsAsRgbaVector() => VerifyMatchesRgbaVector<NormalizedByte4>(2F / 254, true);

    [Fact]
    public void Short4_GivesTheSameColorsAsRgbaVector() => VerifyMatchesRgbaVector<Short4>(0.001F, true);

    [Fact]
    public void NormalizedShort4_GivesTheSameColorsAsRgbaVector() => VerifyMatchesRgbaVector<NormalizedShort4>(0.001F, true);

    // Half values are 0.0005 apart near -1, which is where the dark colors are after the gamma step.
    [Fact]
    public void HalfVector4_GivesTheSameColorsAsRgbaVector() => VerifyMatchesRgbaVector<HalfVector4>(0.002F, true);

    [Fact]
    public void Short2_GivesTheSameColorsAsRgbaVector() => VerifyMatchesRgbaVector<Short2>(0.001F, false);

    [Fact]
    public void NormalizedShort2_GivesTheSameColorsAsRgbaVector() => VerifyMatchesRgbaVector<NormalizedShort2>(0.001F, false);

    [Fact]
    public void NormalizedByte2_GivesTheSameColorsAsRgbaVector() => VerifyMatchesRgbaVector<NormalizedByte2>(2F / 254, false);

    [Fact]
    public void HalfVector2_GivesTheSameColorsAsRgbaVector() => VerifyMatchesRgbaVector<HalfVector2>(0.002F, false);

    [Fact]
    public void HalfSingle_GivesTheSameColorsAsRgbaVector() => VerifyMatchesRgbaVector<HalfSingle>(0.002F, false);

    // A color to a gamma that is not an integer is NaN for a color below 0.
    [Fact]
    public void ColorsBelowTheRangeOfTheFormat_BecomeBlack()
    {
        VerifyBecomesBlack(new Short4(-32768, -32768, -32768, 32767));
        VerifyBecomesBlack(new HalfVector4(-2, -2, -2, 1));
        VerifyBecomesBlack(new RgbaVector(-1, -1, -1, 1));
    }

    private static void VerifyBecomesBlack<TPixel>(TPixel color)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        foreach (float gamma in new[] { 1F, 2.2F, 3F })
        {
            using var image = new Image<TPixel>(20, 20, color);

            image.Mutate(x => x.BokehBlur(4, 2, gamma));

            Vector4 difference = Vector4.Abs(image[10, 10].ToScaledVector4() - new Vector4(0, 0, 0, 1));
            Assert.True(
                difference.X + difference.Y + difference.Z + difference.W < 0.001F,
                $"{typeof(TPixel).Name}, gamma {gamma}: {image[10, 10].ToScaledVector4()}");
        }
    }

    private static void VerifyMatchesRgbaVector<TPixel>(float tolerance, bool hasAlpha)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        foreach (bool transparentBackground in hasAlpha ? new[] { false, true } : new[] { false })
        {
            foreach (float gamma in new[] { 1F, 2.2F, 3F })
            {
                using Image<RgbaVector> expected = CreateShape<RgbaVector>(transparentBackground);
                using Image<TPixel> actual = CreateShape<TPixel>(transparentBackground);

                expected.Mutate(x => x.BokehBlur(8, 2, gamma));
                actual.Mutate(x => x.BokehBlur(8, 2, gamma));

                for (int y = 0; y < expected.Height; y++)
                {
                    for (int x = 0; x < expected.Width; x++)
                    {
                        // The conversion drops the channels that the format does not have.
                        TPixel converted = default;
                        converted.FromScaledVector4(expected[x, y].ToScaledVector4());
                        Vector4 expectedPixel = converted.ToScaledVector4();
                        Vector4 actualPixel = actual[x, y].ToScaledVector4();

                        // The color is not reliable where almost nothing of the shape is left.
                        if (expectedPixel.W < 0.05F)
                        {
                            expectedPixel = new Vector4(0, 0, 0, expectedPixel.W);
                            actualPixel = new Vector4(0, 0, 0, actualPixel.W);
                        }

                        Vector4 difference = Vector4.Abs(expectedPixel - actualPixel);
                        Assert.True(
                            difference.X <= tolerance && difference.Y <= tolerance && difference.Z <= tolerance && difference.W <= tolerance,
                            $"gamma {gamma}, transparent background {transparentBackground}: {actualPixel} instead of {expectedPixel} at {x},{y}");
                    }
                }
            }
        }
    }

    private static Image<TPixel> CreateShape<TPixel>(bool transparentBackground)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        TPixel background = default;
        background.FromScaledVector4(transparentBackground ? Vector4.Zero : new Vector4(0.45F, 0.9F, 0.7F, 1));

        var image = new Image<TPixel>(40, 40, background);
        for (int y = 10; y < 30; y++)
        {
            for (int x = 10; x < 30; x++)
            {
                TPixel pixel = default;
                pixel.FromScaledVector4(x < 20 ? new Vector4(0.8F, 0.6F, 0.4F, 1) : new Vector4(0.4F, 0.5F, 1, 1));
                image[x, y] = pixel;
            }
        }

        return image;
    }

    private static void VerifyShapeKeepsItsColor<TPixel>(TPixel color, float tolerance)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Vector4 expected = color.ToVector4();
        foreach (float gamma in new[] { 1F, 2.2F, 3F })
        {
            foreach (int components in new[] { 1, 2, 5 })
            {
                using var image = new Image<TPixel>(60, 60);
                for (int y = 20; y < 40; y++)
                {
                    for (int x = 20; x < 40; x++)
                    {
                        image[x, y] = color;
                    }
                }

                image.Mutate(x => x.BokehBlur(8, components, gamma));

                int partlyTransparent = 0;
                for (int y = 0; y < image.Height; y++)
                {
                    for (int x = 0; x < image.Width; x++)
                    {
                        Vector4 pixel = image[x, y].ToVector4();
                        if (pixel.W < 0.5F / 255)
                        {
                            continue;
                        }

                        partlyTransparent += pixel.W < 0.9F ? 1 : 0;
                        Vector4 difference = Vector4.Abs(pixel - expected);
                        Assert.True(
                            difference.X <= tolerance && difference.Y <= tolerance && difference.Z <= tolerance,
                            $"{typeof(TPixel).Name}, gamma {gamma}, {components} components: {pixel} at {x},{y}");
                    }
                }

                Assert.NotEqual(0, partlyTransparent);
            }
        }
    }
}
