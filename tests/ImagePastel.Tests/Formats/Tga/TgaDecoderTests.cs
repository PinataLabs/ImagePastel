// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;

using PinataLabs.ImagePastel.Formats.Tga;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Memory;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;

using Xunit;
using static PinataLabs.ImagePastel.Tests.TestImages.Tga;

// ReSharper disable InconsistentNaming
namespace PinataLabs.ImagePastel.Tests.Formats.Tga;

[Trait("Format", "Tga")]
[ValidateDisposedMemoryAllocations]
public class TgaDecoderTests
{
    private static TgaDecoder TgaDecoder => new();

    [Theory]
    [WithFile(Gray8BitTopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_Gray_WithTopLeftOrigin_8Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Gray8BitBottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_Gray_WithBottomLeftOrigin_8Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Gray8BitTopRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_Gray_WithTopRightOrigin_8Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Gray8BitBottomRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_Gray_WithBottomRightOrigin_8Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Gray8BitRleTopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_Gray_WithTopLeftOrigin_8Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Gray8BitRleTopRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_Gray_WithTopRightOrigin_8Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Gray8BitRleBottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_Gray_WithBottomLeftOrigin_8Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Gray8BitRleBottomRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_Gray_WithBottomRightOrigin_8Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Gray16BitTopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_Gray_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);

            // Using here the reference output instead of the the reference decoder,
            // because the reference decoder output seems not to be correct for 16bit gray images.
            image.CompareToReferenceOutput(ImageComparer.Exact, provider);
        }
    }

    [Theory]
    [WithFile(Gray16BitBottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_Gray_WithBottomLeftOrigin_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);

            // Using here the reference output instead of the the reference decoder,
            // because the reference decoder output seems not to be correct for 16bit gray images.
            image.CompareToReferenceOutput(ImageComparer.Exact, provider);
        }
    }

    [Theory]
    [WithFile(Gray16BitBottomRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_Gray_WithBottomRightOrigin_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);

            // Using here the reference output instead of the the reference decoder,
            // because the reference decoder output seems not to be correct for 16bit gray images.
            image.CompareToReferenceOutput(ImageComparer.Exact, provider);
        }
    }

    [Theory]
    [WithFile(Gray16BitTopRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_Gray_WithTopRightOrigin_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);

            // Using here the reference output instead of the the reference decoder,
            // because the reference decoder output seems not to be correct for 16bit gray images.
            image.CompareToReferenceOutput(ImageComparer.Exact, provider);
        }
    }

    [Theory]
    [WithFile(Gray16BitRleTopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_Gray_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);

            // Using here the reference output instead of the the reference decoder,
            // because the reference decoder output seems not to be correct for 16bit gray images.
            image.CompareToReferenceOutput(ImageComparer.Exact, provider);
        }
    }

    [Theory]
    [WithFile(Gray16BitRleBottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_Gray_WithBottomLeftOrigin_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);

            // Using here the reference output instead of the the reference decoder,
            // because the reference decoder output seems not to be correct for 16bit gray images.
            image.CompareToReferenceOutput(ImageComparer.Exact, provider);
        }
    }

    [Theory]
    [WithFile(Gray16BitRleBottomRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_Gray_WithBottomRightOrigin_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);

            // Using here the reference output instead of the the reference decoder,
            // because the reference decoder output seems not to be correct for 16bit gray images.
            image.CompareToReferenceOutput(ImageComparer.Exact, provider);
        }
    }

    [Theory]
    [WithFile(Gray16BitRleTopRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_Gray_WithTopRightOrigin_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);

            // Using here the reference output instead of the the reference decoder,
            // because the reference decoder output seems not to be correct for 16bit gray images.
            image.CompareToReferenceOutput(ImageComparer.Exact, provider);
        }
    }

    [Theory]
    [WithFile(Bit15, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_15Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit15Rle, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_15Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit16BottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithBottomLeftOrigin_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    // Magick.NET 14+ decodes this 16-bit colour-mapped file differently, so the reference output
    // was captured from ImageSharp after it matched Magick.NET 11.1.2.
    [Theory]
    [WithFile(Bit16PalRle, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_WithPalette_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            image.CompareToReferenceOutput(ImageComparer.Exact, provider);
        }
    }

    [Theory]
    [WithFile(Bit24TopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithTopLeftOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24BottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithBottomLeftOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24TopRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithTopRightOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24BottomRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithBottomRightOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24RleTopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_WithTopLeftOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24RleTopRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_WithTopRightOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24RleBottomRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_WithBottomRightOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24TopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_Palette_WithTopLeftOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32TopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithTopLeftOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32TopRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithTopRightOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32BottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithBottomLeftOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32BottomRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithBottomRightOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit16RleBottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_WithBottomLeftOrigin_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24RleBottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_WithBottomLeftOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32RleTopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_WithTopLeftOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32RleBottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_WithBottomLeftOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32RleTopRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_WithTopRightOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32RleBottomRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RunLengthEncoded_WithBottomRightOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32PalRleTopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RLE_Paletted_WithTopLeftOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32PalRleBottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RLE_Paletted_WithBottomLeftOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32PalRleTopRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RLE_WithTopRightOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32PalRleBottomRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RLE_Paletted_WithBottomRightOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit16PalBottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithPaletteBottomLeftOrigin_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24PalTopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithPaletteTopLeftOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24PalTopRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithPaletteTopRightOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24PalBottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithPaletteBottomLeftOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24PalBottomRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithPaletteBottomRightOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24PalRleTopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RLE_WithPaletteTopLeftOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24PalRleTopRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RLE_WithPaletteTopRightOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24PalRleBottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RLE_WithPaletteBottomLeftOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit24PalRleBottomRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_RLE_WithPaletteBottomRightOrigin_24Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32PalTopLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithPalette_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32PalBottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithPalette_WithBottomLeftOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32PalBottomRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithPalette_WithBottomRightOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(Bit32PalTopRight, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithPalette_WithTopRightOrigin_32Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(NoAlphaBits16Bit, PixelTypes.Rgba32)]
    [WithFile(NoAlphaBits16BitRle, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WhenAlphaBitsNotSet_16Bit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            image.DebugSave(provider);
            ImageComparingUtils.CompareWithReferenceDecoder(provider, image);
        }
    }

    [Theory]
    [WithFile(NoAlphaBits32Bit, PixelTypes.Rgba32)]
    [WithFile(NoAlphaBits32BitRle, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WhenAlphaBitsNotSet<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TgaDecoder))
        {
            // Using here the reference output instead of the the reference decoder,
            // because the reference decoder does not ignore the alpha data here.
            image.DebugSave(provider);
            image.CompareToReferenceOutput(ImageComparer.Exact, provider);
        }
    }

    [Theory]
    [WithFile(Bit16BottomLeft, PixelTypes.Rgba32)]
    [WithFile(Bit24BottomLeft, PixelTypes.Rgba32)]
    [WithFile(Bit32BottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_DegenerateMemoryRequest_ShouldTranslateTo_ImageFormatException<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        provider.LimitAllocatorBufferCapacity().InPixelsSqrt(10);
        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => provider.GetImage(TgaDecoder));
        Assert.IsType<InvalidMemoryOperationException>(ex.InnerException);
    }

    // The image descriptor holds the alpha bits and the origin. 0x20 is top left, 0x30 is top right.
    [Theory]
    [InlineData(TgaImageType.BlackAndWhite, 8, 0x30)]
    [InlineData(TgaImageType.BlackAndWhite, 16, 0x30)]
    [InlineData(TgaImageType.TrueColor, 16, 0x30)]
    [InlineData(TgaImageType.TrueColor, 24, 0x30)]
    [InlineData(TgaImageType.TrueColor, 32, 0x20)]
    [InlineData(TgaImageType.TrueColor, 32, 0x30)]
    [InlineData(TgaImageType.TrueColor, 32, 0x38)]
    [InlineData(TgaImageType.RleBlackAndWhite, 8, 0x20)]
    [InlineData(TgaImageType.RleTrueColor, 32, 0x30)]
    public void TgaDecoder_StopsReading_WhenPixelDataEnds(TgaImageType imageType, byte pixelDepth, byte imageDescriptor)
    {
        const int Width = 64;
        const int Height = 64;
        int bytesPerPixel = pixelDepth / 8;

        // One pixel, repeated for a whole packet if the data is run length encoded.
        byte[] pixel = Enumerable.Range(1, bytesPerPixel).Select(x => (byte)(x * 40)).ToArray();
        bool isRle = imageType is TgaImageType.RleBlackAndWhite or TgaImageType.RleTrueColor;
        byte[] data = CreateTga(Width, Height, imageType, pixelDepth, imageDescriptor, isRle ? [0xFF, .. pixel] : pixel);

        // A buffer of one byte sends the reads of a pixel straight to the stream.
        using ReadCountingStream stream = new(data);
        Configuration configuration = new(new TgaConfigurationModule()) { StreamProcessingBufferSize = 1 };
        using Image<Rgba32> image = Image.Load<Rgba32>(configuration, stream, TgaDecoder);

        // The first row may run past the end of the data, the rows after it may not each do so per pixel.
        Assert.InRange(stream.ReadCount, 1, (2 * Width) + (3 * Height));
        int lastX = imageDescriptor is 0x30 or 0x38 ? 0 : Width - 1;
        Assert.Equal(image[lastX, 0], image[0, Height - 1]);
        Assert.Equal(image[lastX, 0], image[Width - 1, Height - 1]);
        Assert.Equal(image[lastX, 0], image[Width / 2, 1]);
    }

    [Theory]
    [InlineData(TgaImageType.BlackAndWhite, 8, 0)]
    [InlineData(TgaImageType.BlackAndWhite, 16, 0)]
    [InlineData(TgaImageType.BlackAndWhite, 16, 8)]
    [InlineData(TgaImageType.TrueColor, 15, 0)]
    [InlineData(TgaImageType.TrueColor, 16, 0)]
    [InlineData(TgaImageType.TrueColor, 16, 1)]
    [InlineData(TgaImageType.TrueColor, 24, 0)]
    [InlineData(TgaImageType.TrueColor, 32, 0)]
    [InlineData(TgaImageType.TrueColor, 32, 1)]
    [InlineData(TgaImageType.TrueColor, 32, 8)]
    public void TgaDecoder_ConvertsOnlyOneRow_AfterPixelDataEnds(TgaImageType imageType, byte pixelDepth, byte alphaBits)
    {
        // The origins are bottom left, bottom right, top left and top right.
        for (int origin = 0; origin < 4; origin++)
        {
            AssertConvertsOnlyOneMissingRow(imageType, pixelDepth, alphaBits, origin);
        }
    }

    private static void AssertConvertsOnlyOneMissingRow(TgaImageType imageType, byte pixelDepth, byte alphaBits, int origin)
    {
        const int Width = 16;
        const int Height = 64;
        byte[] data = CreateTga(Width, Height, imageType, pixelDepth, (byte)((origin << 4) | alphaBits), [200, 150, 100, 50]);
        Configuration configuration = new(new TgaConfigurationModule());

        CountingPixel.ConversionCount = 0;
        using Image<CountingPixel> image = Image.Load<CountingPixel>(configuration, data, TgaDecoder);

        // The first row holds the data and the second one has none.
        Assert.InRange(CountingPixel.ConversionCount, 1, 2 * Width);
        for (int y = 2; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int row = origin < 2 ? Height - 1 - y : y;
                int firstMissingRow = origin < 2 ? Height - 2 : 1;
                Assert.Equal(image[x, firstMissingRow].Value, image[x, row].Value);
            }
        }
    }

    [Theory]
    [InlineData(TgaImageType.BlackAndWhite, 8, 0x20, 255)]
    [InlineData(TgaImageType.TrueColor, 16, 0x20, 255)]
    [InlineData(TgaImageType.TrueColor, 24, 0x20, 255)]
    [InlineData(TgaImageType.TrueColor, 32, 0x28, 0)]
    public void TgaDecoder_ReadsMissingPixelsOfFirstRowAsZero(TgaImageType imageType, byte pixelDepth, byte imageDescriptor, byte expectedAlpha)
    {
        byte[] pixel = Enumerable.Repeat(byte.MaxValue, pixelDepth / 8).ToArray();
        byte[] data = CreateTga(4, 1, imageType, pixelDepth, imageDescriptor, pixel);

        // The buffers of this allocator hold old data.
        Configuration configuration = new(new TgaConfigurationModule()) { MemoryAllocator = new TestMemoryAllocator(dirtyValue: 42) };
        using Image<Rgba32> image = Image.Load<Rgba32>(configuration, data, TgaDecoder);

        Assert.Equal(new Rgba32(255, 255, 255, 255), image[0, 0]);
        for (int x = 1; x < image.Width; x++)
        {
            Assert.Equal(new Rgba32(0, 0, 0, expectedAlpha), image[x, 0]);
        }
    }

    [Theory]
    [InlineData(TgaImageType.RleBlackAndWhite, 8)]
    [InlineData(TgaImageType.RleBlackAndWhite, 16)]
    [InlineData(TgaImageType.RleTrueColor, 16)]
    [InlineData(TgaImageType.RleTrueColor, 24)]
    [InlineData(TgaImageType.RleTrueColor, 32)]
    [InlineData(TgaImageType.RleColorMapped, 8)]
    public void TgaDecoder_ThrowsInvalidImageContentException_WhenRunLengthDataDoesNotFitImage(TgaImageType imageType, byte pixelDepth)
    {
        byte[] pixel = new byte[pixelDepth / 8];

        // 10 of 100 pixels, and 10 packets of 11 pixels.
        byte[] tooShort = CreateTga(10, 10, imageType, pixelDepth, 0x20, [0x89, .. pixel]);
        byte[] tooLong = CreateTga(10, 10, imageType, pixelDepth, 0x20, Enumerable.Repeat<byte[]>([0x8A, .. pixel], 10).SelectMany(x => x).ToArray());

        Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgba32>(tooShort, TgaDecoder));
        Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgba32>(tooLong, TgaDecoder));
    }

    private static byte[] CreateTga(ushort width, ushort height, TgaImageType imageType, byte pixelDepth, byte imageDescriptor, byte[] pixelData)
    {
        bool hasPalette = imageType is TgaImageType.ColorMapped or TgaImageType.RleColorMapped;
        byte[] header = new byte[TgaFileHeader.Size];
        new TgaFileHeader(
            idLength: 0,
            colorMapType: (byte)(hasPalette ? 1 : 0),
            imageType,
            cMapStart: 0,
            cMapLength: (ushort)(hasPalette ? 1 : 0),
            cMapDepth: (byte)(hasPalette ? 24 : 0),
            xOffset: 0,
            yOffset: 0,
            width,
            height,
            pixelDepth,
            imageDescriptor).WriteTo(header);
        return [.. header, .. new byte[hasPalette ? 3 : 0], .. pixelData];
    }

    private sealed class ReadCountingStream(byte[] data) : MemoryStream(data, writable: false)
    {
        public int ReadCount { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            this.ReadCount++;
            return base.Read(buffer, offset, count);
        }

        public override int Read(Span<byte> buffer)
        {
            this.ReadCount++;
            return base.Read(buffer);
        }
    }

    [Theory]
    [WithFile(Bit24BottomLeft, PixelTypes.Rgba32)]
    [WithFile(Bit32BottomLeft, PixelTypes.Rgba32)]
    public void TgaDecoder_CanDecode_WithLimitedAllocatorBufferCapacity(TestImageProvider<Rgba32> provider)
    {
        static void RunTest(string providerDump, string nonContiguousBuffersStr)
        {
            TestImageProvider<Rgba32> provider = BasicSerializer.Deserialize<TestImageProvider<Rgba32>>(providerDump);

            provider.LimitAllocatorBufferCapacity().InPixelsSqrt(100);

            using Image<Rgba32> image = provider.GetImage(TgaDecoder);
            image.DebugSave(provider, testOutputDetails: nonContiguousBuffersStr);

            if (TestEnvironment.IsWindows)
            {
                image.CompareToOriginal(provider);
            }
        }

        string providerDump = BasicSerializer.Serialize(provider);
        RemoteExecutorRunner.Invoke(
                RunTest,
                providerDump,
                "Disco")
            .Dispose();
    }
}
