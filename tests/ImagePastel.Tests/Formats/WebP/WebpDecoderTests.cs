// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Security.Cryptography;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using PinataLabs.ImagePastel.Tests.TestUtilities.ReferenceCodecs;
using Xunit;
using static PinataLabs.ImagePastel.Tests.TestImages.Webp;

// ReSharper disable InconsistentNaming
namespace PinataLabs.ImagePastel.Tests.Formats.Webp;

[Trait("Format", "Webp")]
[ValidateDisposedMemoryAllocations]
public class WebpDecoderTests
{
    private static WebpDecoder WebpDecoder => new();

    private static MagickReferenceDecoder ReferenceDecoder => new();

    private static string TestImageLossyHorizontalFilterPath => Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, Lossy.AlphaCompressedHorizontalFilter);

    private static string TestImageLossyVerticalFilterPath => Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, Lossy.AlphaCompressedVerticalFilter);

    private static string TestImageLossySimpleFilterPath => Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, Lossy.SimpleFilter02);

    private static string TestImageLossyComplexFilterPath => Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, Lossy.BikeComplexFilter);

    [Theory]
    [InlineData(Lossless.GreenTransform1, 1000, 307, 32)]
    [InlineData(Lossless.BikeThreeTransforms, 250, 195, 32)]
    [InlineData(Lossless.NoTransform2, 128, 128, 32)]
    [InlineData(Lossy.Alpha1, 1000, 307, 32)]
    [InlineData(Lossy.Alpha2, 1000, 307, 32)]
    [InlineData(Lossy.Bike, 250, 195, 24)]
    public void Identify_DetectsCorrectDimensionsAndBitDepth(
        string imagePath,
        int expectedWidth,
        int expectedHeight,
        int expectedBitsPerPixel)
    {
        var testFile = TestFile.Create(imagePath);
        using (var stream = new MemoryStream(testFile.Bytes, false))
        {
            IImageInfo imageInfo = Image.Identify(stream);
            Assert.NotNull(imageInfo);
            Assert.Equal(expectedWidth, imageInfo.Width);
            Assert.Equal(expectedHeight, imageInfo.Height);
            Assert.Equal(expectedBitsPerPixel, imageInfo.PixelType.BitsPerPixel);
        }
    }

    [Theory]
    [WithFile(Lossy.Bike, PixelTypes.Rgba32)]
    [WithFile(Lossy.NoFilter01, PixelTypes.Rgba32)]
    [WithFile(Lossy.NoFilter02, PixelTypes.Rgba32)]
    [WithFile(Lossy.NoFilter03, PixelTypes.Rgba32)]
    [WithFile(Lossy.NoFilter04, PixelTypes.Rgba32)]
    [WithFile(Lossy.NoFilter05, PixelTypes.Rgba32)]
    [WithFile(Lossy.SegmentationNoFilter01, PixelTypes.Rgba32)]
    [WithFile(Lossy.SegmentationNoFilter02, PixelTypes.Rgba32)]
    [WithFile(Lossy.SegmentationNoFilter03, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossy_WithoutFilter<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossy.SimpleFilter01, PixelTypes.Rgba32)]
    [WithFile(Lossy.SimpleFilter02, PixelTypes.Rgba32)]
    [WithFile(Lossy.SimpleFilter03, PixelTypes.Rgba32)]
    [WithFile(Lossy.SimpleFilter04, PixelTypes.Rgba32)]
    [WithFile(Lossy.SimpleFilter05, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossy_WithSimpleFilter<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossy.IccpComplexFilter, PixelTypes.Rgba32)]
    [WithFile(Lossy.VeryShort, PixelTypes.Rgba32)]
    [WithFile(Lossy.BikeComplexFilter, PixelTypes.Rgba32)]
    [WithFile(Lossy.ComplexFilter01, PixelTypes.Rgba32)]
    [WithFile(Lossy.ComplexFilter02, PixelTypes.Rgba32)]
    [WithFile(Lossy.ComplexFilter03, PixelTypes.Rgba32)]
    [WithFile(Lossy.ComplexFilter04, PixelTypes.Rgba32)]
    [WithFile(Lossy.ComplexFilter05, PixelTypes.Rgba32)]
    [WithFile(Lossy.ComplexFilter06, PixelTypes.Rgba32)]
    [WithFile(Lossy.ComplexFilter07, PixelTypes.Rgba32)]
    [WithFile(Lossy.ComplexFilter08, PixelTypes.Rgba32)]
    [WithFile(Lossy.ComplexFilter09, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossy_WithComplexFilter<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossy.Small01, PixelTypes.Rgba32)]
    [WithFile(Lossy.Small02, PixelTypes.Rgba32)]
    [WithFile(Lossy.Small03, PixelTypes.Rgba32)]
    [WithFile(Lossy.Small04, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossy_VerySmall<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossy.SegmentationNoFilter04, PixelTypes.Rgba32)]
    [WithFile(Lossy.SegmentationNoFilter05, PixelTypes.Rgba32)]
    [WithFile(Lossy.SegmentationNoFilter06, PixelTypes.Rgba32)]
    [WithFile(Lossy.SegmentationComplexFilter01, PixelTypes.Rgba32)]
    [WithFile(Lossy.SegmentationComplexFilter02, PixelTypes.Rgba32)]
    [WithFile(Lossy.SegmentationComplexFilter03, PixelTypes.Rgba32)]
    [WithFile(Lossy.SegmentationComplexFilter04, PixelTypes.Rgba32)]
    [WithFile(Lossy.SegmentationComplexFilter05, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossy_WithPartitions<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossy.Partitions01, PixelTypes.Rgba32)]
    [WithFile(Lossy.Partitions02, PixelTypes.Rgba32)]
    [WithFile(Lossy.Partitions03, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossy_WithSegmentation<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossy.Sharpness01, PixelTypes.Rgba32)]
    [WithFile(Lossy.Sharpness02, PixelTypes.Rgba32)]
    [WithFile(Lossy.Sharpness03, PixelTypes.Rgba32)]
    [WithFile(Lossy.Sharpness04, PixelTypes.Rgba32)]
    [WithFile(Lossy.Sharpness05, PixelTypes.Rgba32)]
    [WithFile(Lossy.Sharpness06, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossy_WithSharpnessLevel<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossy.AlphaNoCompression, PixelTypes.Rgba32)]
    [WithFile(Lossy.AlphaNoCompressionNoFilter, PixelTypes.Rgba32)]
    [WithFile(Lossy.AlphaCompressedNoFilter, PixelTypes.Rgba32)]
    [WithFile(Lossy.AlphaNoCompressionHorizontalFilter, PixelTypes.Rgba32)]
    [WithFile(Lossy.AlphaNoCompressionVerticalFilter, PixelTypes.Rgba32)]
    [WithFile(Lossy.AlphaNoCompressionGradientFilter, PixelTypes.Rgba32)]
    [WithFile(Lossy.AlphaCompressedHorizontalFilter, PixelTypes.Rgba32)]
    [WithFile(Lossy.AlphaCompressedVerticalFilter, PixelTypes.Rgba32)]
    [WithFile(Lossy.AlphaCompressedGradientFilter, PixelTypes.Rgba32)]
    [WithFile(Lossy.Alpha1, PixelTypes.Rgba32)]
    [WithFile(Lossy.Alpha2, PixelTypes.Rgba32)]
    [WithFile(Lossy.Alpha3, PixelTypes.Rgba32)]
    [WithFile(Lossy.AlphaThinkingSmiley, PixelTypes.Rgba32)]
    [WithFile(Lossy.AlphaSticker, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossy_WithAlpha<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossless.Alpha, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossless_WithAlpha<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossless.NoTransform1, PixelTypes.Rgba32)]
    [WithFile(Lossless.NoTransform2, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossless_WithoutTransforms<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossless.GreenTransform1, PixelTypes.Rgba32)]
    [WithFile(Lossless.GreenTransform2, PixelTypes.Rgba32)]
    [WithFile(Lossless.GreenTransform3, PixelTypes.Rgba32)]
    [WithFile(Lossless.GreenTransform4, PixelTypes.Rgba32)]

    // TODO: Reference decoder throws here MagickCorruptImageErrorException, webpinfo also indicates an error here, but decoding the image seems to work.
    // [WithFile(Lossless.GreenTransform5, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossless_WithSubstractGreenTransform<TPixel>(
        TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossless.ColorIndexTransform1, PixelTypes.Rgba32)]
    [WithFile(Lossless.ColorIndexTransform2, PixelTypes.Rgba32)]
    [WithFile(Lossless.ColorIndexTransform3, PixelTypes.Rgba32)]
    [WithFile(Lossless.ColorIndexTransform4, PixelTypes.Rgba32)]
    [WithFile(Lossless.ColorIndexTransform5, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossless_WithColorIndexTransform<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossless.PredictorTransform1, PixelTypes.Rgba32)]
    [WithFile(Lossless.PredictorTransform2, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossless_WithPredictorTransform<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossless.CrossColorTransform1, PixelTypes.Rgba32)]
    [WithFile(Lossless.CrossColorTransform2, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossless_WithCrossColorTransform<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossless.TwoTransforms1, PixelTypes.Rgba32)]
    [WithFile(Lossless.TwoTransforms2, PixelTypes.Rgba32)]
    [WithFile(Lossless.TwoTransforms3, PixelTypes.Rgba32)]
    [WithFile(Lossless.TwoTransforms4, PixelTypes.Rgba32)]
    [WithFile(Lossless.TwoTransforms5, PixelTypes.Rgba32)]
    [WithFile(Lossless.TwoTransforms6, PixelTypes.Rgba32)]
    [WithFile(Lossless.TwoTransforms7, PixelTypes.Rgba32)]
    [WithFile(Lossless.TwoTransforms8, PixelTypes.Rgba32)]
    [WithFile(Lossless.TwoTransforms9, PixelTypes.Rgba32)]
    [WithFile(Lossless.TwoTransforms10, PixelTypes.Rgba32)]
    [WithFile(Lossless.TwoTransforms11, PixelTypes.Rgba32)]
    [WithFile(Lossless.TwoTransforms12, PixelTypes.Rgba32)]
    [WithFile(Lossless.TwoTransforms13, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossless_WithTwoTransforms<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossless.ThreeTransforms1, PixelTypes.Rgba32)]
    [WithFile(Lossless.ThreeTransforms2, PixelTypes.Rgba32)]
    [WithFile(Lossless.ThreeTransforms3, PixelTypes.Rgba32)]
    [WithFile(Lossless.ThreeTransforms4, PixelTypes.Rgba32)]
    [WithFile(Lossless.ThreeTransforms5, PixelTypes.Rgba32)]
    [WithFile(Lossless.ThreeTransforms6, PixelTypes.Rgba32)]
    [WithFile(Lossless.ThreeTransforms7, PixelTypes.Rgba32)]
    [WithFile(Lossless.BikeThreeTransforms, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossless_WithThreeTransforms<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Theory]
    [WithFile(Lossless.LossLessCorruptImage1, PixelTypes.Rgba32)]
    [WithFile(Lossless.LossLessCorruptImage2, PixelTypes.Rgba32)]
    [WithFile(Lossless.LossLessCorruptImage4, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Lossless_WithIssues<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        // Just make sure no exception is thrown. The reference decoder fails to load the image.
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
        }
    }

    // https://github.com/SixLabors/ImageSharp/issues/1594
    [Theory]
    [WithFile(Lossy.Issue1594, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Issue1594<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    // https://github.com/SixLabors/ImageSharp/issues/2243
    [Theory]
    [WithFile(Lossy.Issue2243, PixelTypes.Rgba32)]
    public void WebpDecoder_CanDecode_Issue2243<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> image = provider.GetImage(WebpDecoder);
        image.DebugSave(provider);
        image.CompareToOriginal(provider, ReferenceDecoder);
    }

    // The image data chunk is truncated, so the decoding error is reported as invalid content.
    [Theory]
    [WithFile(Lossless.LossLessCorruptImage3, PixelTypes.Rgba32)]
    public void WebpDecoder_ThrowImageFormatException_OnInvalidImages<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel> =>
        Assert.Throws<InvalidImageContentException>(
            () =>
            {
                using (provider.GetImage(WebpDecoder))
                {
                }
            });

    // https://github.com/SixLabors/ImageSharp/issues/2154
    [Theory]
    [WithFile(Lossless.Issue2154, PixelTypes.Rgba32)]
    public void WebpDecoder_ThrowsNotSupportedException_Issue2154<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel> =>
        Assert.Throws<NotSupportedException>(
            () =>
            {
                using (provider.GetImage(WebpDecoder))
                {
                }
            });

    /// <summary>
    /// Each file is 32x32 and has an enabled segment header (RFC 6386, section 9.3).
    /// The hashes are of the RGB pixels that libwebp 1.6.0 returns.
    /// </summary>
    [Theory]
    [InlineData("UklGRuYAAABXRUJQVlA4INoAAABwAwCdASogACAAOhUUj0ogoSGiMBgMAeAUAAAFLep9wohsweoAVFzyvERhyzQ6abZCEft70KLK7yE0ES662P4IUgqFTPihkuaWcQgRfZ28HWVBoHkaVoAO3CAGkMCJtLZfSBT0ZwbNRqB6UBi0Zi0equMnyNXt+3yfFnX815xLovHiOgj/YFRPBguwdLezOuvkU8HaYXt0ZMM/+LAOIDOKQJozTy2NXQDRdqCBQIP0nKNPVxYu1s9QmtOL/kiwQS+KnaCUNzfoWmpGrQI3HSIxpbSjTGiApA8DAA==", "DA8ECB0A501287AF690E067BFCB562ACBE2DCDF58DB202DCD9211179F154021F")] // Positive differences.
    [InlineData("UklGRuYAAABXRUJQVlA4INoAAABwAwCdASogACAAOhcVj8pgICAgMBgMAeAUAAAEwIahtOBZOZoAwED8JwcfpdIZXSI0sO/LI5XH88n2RgMnV7/Qwn0pn5iRuLwbFy32ao6pAJ9AsV49RCaVxaqWqgIrxdjBKYW0eAMWVr+zPsWlcMJAzNk3cY0h6mxiPY12LwJPpZzvQrrWsLt6Q0FVRHTjnHCL1oPbHk2mHMDrVjMh50c/2tvtOAVGBwG9LRPNzNe2zq6iWf04rh6DHCAsKgKrMAno94VKfcXO1GIeCVqQK0KV3e4UcWeAA1kSAA==", "65038CB1C87ABCA8B35F8B0FD8CEEB6439DA29F613DE04AE2D9F40BF11766911")] // Quantizers -5, -10, -15 and -20.
    [InlineData("UklGRuYAAABXRUJQVlA4INoAAABwAwCdASogACAAOgEAgEAi5WfqcBgMAeAUAAAAeLEwIQb1pLoASb0qJSRErJ1b5Dfcbz0tqyykgQnogTi49j003DIpJrifbv98LJVvWphezPV5mO1rPL3noNML3+qVqbfKeZCgCyvA7ipxbOa6KkubJ+vTRj7zOVCYmbzqtCcVUcvnDGPzyblIt3SMpJWBWN4gAhQODWv7NwtsucHqB7luebslI0z5jzfRTwhkLQvpRaZYy5pbjA2o70Oww0bk0pmd8si+IqKvF9cJz64eHd3maDM2L+c2P7HtAA==", "A548715542D4E3D4D4247D9E30A80DA31316EB5EAF0DFA5A6AE3952E63B4B80F")] // Filter levels -5, -10, -15 and -20.
    [InlineData("UklGRtwAAABXRUJQVlA4INAAAABQAgCdASogACAANgMBgDwCgAAAUtbZmexNE6pAZCIPW5D0Oxmtx4duT4f+x6cbHmd289wOl/zz7Z20V9cDjMDzuhlrMhoBEoMtVB49qZeRZkDhugECirgY3LJ/da6DP+VLhIUxE5rgK4AXuAfnru+LeEhSYLooYVn6icktY68KVGP75uhU/nFbyLgpofNv9jBCx45xojV3CUPgFBBPahOJCLx0ImqUwMuGMWLHyOCmpdHhMb1r/pUzB/LTpwJOk7GFDtsZI+hVDSsO7zEHsSZp", "ABF223F39B996AC447F11EC7E5AA5EBCE9F392066A743B07848C1BB8FA838D17")] // Segment map without segment data.
    [InlineData("UklGRtoAAABXRUJQVlA4IM4AAADwAQCdASogACAAIeAUAAADnEnzXhtZBB0AsbPeBjjuiNW4DeAXRomwKALq1Ld9pEu3vqwp/nYHfvvSj/p+7pi5AD+K1X3wKfMRBwrpjB3XcJm0doi/nx6thf8n1zgUCE+SLPbgm3N3klGY7nWO4PXg+v8zZJ/iidocBN9ALgHnb6ukI4sruhxioJAcJFlTpmrVJrJU7cK8FlU3qLtYmL0Iw+l+5JjgDgHukkB+TnR76j5aHXAaCm0vK4QKzhCBO1Ls9F5O0HVzjCyqsOrGAA==", "AF3DABF3EB22EA55B2F53E3B3CC44CE746B483086C3BCFE2EF053CD394EC1BA0")] // Neither segment map nor segment data.
    public void Decode_LossySegmentHeader_MatchesLibwebp(string base64, string expectedSha256)
    {
        using Image<Rgb24> image = Image.Load<Rgb24>(Convert.FromBase64String(base64), WebpDecoder);
        byte[] pixels = new byte[image.Width * image.Height * 3];
        image.CopyPixelDataTo(pixels);

        Assert.Equal(expectedSha256, Convert.ToHexString(SHA256.HashData(pixels)));
    }

    private static void RunDecodeLossyWithHorizontalFilter()
    {
        var provider = TestImageProvider<Rgba32>.File(TestImageLossyHorizontalFilterPath);
        using (Image<Rgba32> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    private static void RunDecodeLossyWithVerticalFilter()
    {
        var provider = TestImageProvider<Rgba32>.File(TestImageLossyVerticalFilterPath);
        using (Image<Rgba32> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    private static void RunDecodeLossyWithSimpleFilterTest()
    {
        var provider = TestImageProvider<Rgba32>.File(TestImageLossySimpleFilterPath);
        using (Image<Rgba32> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    private static void RunDecodeLossyWithComplexFilterTest()
    {
        var provider = TestImageProvider<Rgba32>.File(TestImageLossyComplexFilterPath);
        using (Image<Rgba32> image = provider.GetImage(WebpDecoder))
        {
            image.DebugSave(provider);
            image.CompareToOriginal(provider, ReferenceDecoder);
        }
    }

    [Fact]
    public void DecodeLossyWithHorizontalFilter_WithoutHardwareIntrinsics_Works() => FeatureTestRunner.RunWithHwIntrinsicsFeature(RunDecodeLossyWithHorizontalFilter, HwIntrinsics.DisableHWIntrinsic);

    [Fact]
    public void DecodeLossyWithVerticalFilter_WithoutHardwareIntrinsics_Works() => FeatureTestRunner.RunWithHwIntrinsicsFeature(RunDecodeLossyWithVerticalFilter, HwIntrinsics.DisableHWIntrinsic);

    [Fact]
    public void DecodeLossyWithSimpleFilterTest_WithoutHardwareIntrinsics_Works() => FeatureTestRunner.RunWithHwIntrinsicsFeature(RunDecodeLossyWithSimpleFilterTest, HwIntrinsics.DisableHWIntrinsic);

    [Fact]
    public void DecodeLossyWithComplexFilterTest_WithoutHardwareIntrinsics_Works() => FeatureTestRunner.RunWithHwIntrinsicsFeature(RunDecodeLossyWithComplexFilterTest, HwIntrinsics.DisableHWIntrinsic);
}
