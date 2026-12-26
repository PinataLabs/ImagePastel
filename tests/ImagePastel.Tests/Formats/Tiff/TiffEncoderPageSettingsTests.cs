// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using PinataLabs.ImagePastel.Tests.TestUtilities.ReferenceCodecs;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Each page of a TIFF is saved with the encoder options, and with its own metadata for the options that are not set.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffEncoderPageSettingsTests
{
    private const int Width = 19;
    private const int Height = 5;

    public enum PageKind
    {
        Gray,
        GrayDeflate,
        WhiteIsZeroPackBits,
        Color,
        ColorLzwPredictor,
        ColorDeflatePredictor,
        Bilevel,
        Fax3,
        Fax4,
        Palette,
        Palette4BitLzw,
    }

    public static TheoryData<PageKind, PageKind> Pairs
    {
        get
        {
            var data = new TheoryData<PageKind, PageKind>();
            foreach (PageKind first in Enum.GetValues<PageKind>())
            {
                foreach (PageKind second in Enum.GetValues<PageKind>())
                {
                    data.Add(first, second);
                }
            }

            return data;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Save_LoadedGrayAndColorPages_KeepsTheColors(bool colorFirst)
    {
        using var source = Image.Load<Rgb24>(CreateGrayAndRedTiff(colorFirst));

        using var saved = Image.Load<Rgb24>(Save(source, new TiffEncoder()));

        int colorPage = colorFirst ? 0 : 1;
        Assert.Equal(2, saved.Frames.Count);
        Assert.Equal(new Rgb24(220, 40, 60), saved.Frames[colorPage][0, 0]);
        Assert.Equal(new Rgb24(120, 120, 120), saved.Frames[1 - colorPage][0, 0]);
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Save_TwoPages_KeepsThePixelsAndSettingsOfEach(PageKind first, PageKind second) => VerifyKeepsPages(first, second);

    [Theory]
    [InlineData(PageKind.Gray, PageKind.ColorLzwPredictor, PageKind.Fax4)]
    [InlineData(PageKind.Fax4, PageKind.Color, PageKind.Gray)]
    [InlineData(PageKind.Palette4BitLzw, PageKind.Fax3, PageKind.ColorDeflatePredictor)]
    [InlineData(PageKind.ColorLzwPredictor, PageKind.GrayDeflate, PageKind.ColorLzwPredictor)]
    [InlineData(PageKind.Gray, PageKind.Gray, PageKind.Color)]
    public void Save_ThreePages_KeepsThePixelsAndSettingsOfEach(PageKind first, PageKind second, PageKind third)
        => VerifyKeepsPages(first, second, third);

    [Fact]
    public void Save_WithOptions_SavesEachPageAsItIsSavedAlone()
    {
        PageKind[] kinds = Enum.GetValues<PageKind>();
        using Image<Rgb24> pages = CreatePages(kinds);

        foreach (TiffBitsPerPixel? depth in new TiffBitsPerPixel?[] { null, TiffBitsPerPixel.Bit1, TiffBitsPerPixel.Bit4, TiffBitsPerPixel.Bit8, TiffBitsPerPixel.Bit24 })
        {
            foreach (TiffPhotometricInterpretation? photometric in new TiffPhotometricInterpretation?[] { null, TiffPhotometricInterpretation.BlackIsZero, TiffPhotometricInterpretation.PaletteColor, TiffPhotometricInterpretation.Rgb })
            {
                foreach (TiffCompression? compression in new TiffCompression?[] { null, TiffCompression.None, TiffCompression.Lzw, TiffCompression.CcittGroup4Fax, TiffCompression.Jpeg })
                {
                    foreach (TiffPredictor? predictor in new TiffPredictor?[] { null, TiffPredictor.None, TiffPredictor.Horizontal })
                    {
                        var encoder = new TiffEncoder { BitsPerPixel = depth, PhotometricInterpretation = photometric, Compression = compression, HorizontalPredictor = predictor };
                        using var saved = Image.Load<Rgb24>(Save(pages, encoder));
                        Assert.Equal(kinds.Length, saved.Frames.Count);
                        for (int i = 0; i < kinds.Length; i++)
                        {
                            using Image<Rgb24> page = pages.Frames.CloneFrame(i);
                            using var alone = Image.Load<Rgb24>(Save(page, encoder));
                            Assert.Equal(GetSettings(alone.Frames.RootFrame), GetSettings(saved.Frames[i]));
                            Assert.Equal(GetPixels(alone.Frames.RootFrame), GetPixels(saved.Frames[i]));
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void Save_WithAllOptions_AppliesThemToEveryPage()
    {
        using Image<Rgb24> pages = CreatePages(PageKind.Fax4, PageKind.Color, PageKind.Gray, PageKind.Palette4BitLzw);
        var encoder = new TiffEncoder
        {
            BitsPerPixel = TiffBitsPerPixel.Bit24,
            PhotometricInterpretation = TiffPhotometricInterpretation.Rgb,
            Compression = TiffCompression.Lzw,
            HorizontalPredictor = TiffPredictor.Horizontal
        };

        byte[] tiff = Save(pages, encoder);

        VerifyPixels(pages, tiff);
        using var saved = Image.Load<Rgb24>(tiff);
        Assert.All(GetSettings(saved), settings => Assert.Equal(
            (TiffBitsPerPixel.Bit24, TiffPhotometricInterpretation.Rgb, TiffCompression.Lzw, TiffPredictor.Horizontal),
            settings));
    }

    // An added page without TIFF metadata keeps its colors, and is compressed as the first page is if that compression can hold color.
    [Theory]
    [InlineData(PageKind.Gray, TiffCompression.None, TiffPredictor.None)]
    [InlineData(PageKind.GrayDeflate, TiffCompression.Deflate, TiffPredictor.None)]
    [InlineData(PageKind.ColorLzwPredictor, TiffCompression.Lzw, TiffPredictor.Horizontal)]
    [InlineData(PageKind.Palette4BitLzw, TiffCompression.Lzw, TiffPredictor.None)]
    [InlineData(PageKind.Fax3, TiffCompression.None, TiffPredictor.None)]
    [InlineData(PageKind.Fax4, TiffCompression.None, TiffPredictor.None)]
    public void Save_AddedPagesWithoutMetadata_KeepsTheColors(PageKind first, TiffCompression compression, TiffPredictor predictor)
    {
        using Image<Rgb24> image = CreatePages(first);
        using Image<Rgb24> added = CreateImage(PageKind.Color);
        image.Frames.AddFrame(added.Frames.RootFrame);
        image.Frames.AddFrame(added.Frames.RootFrame);

        byte[] tiff = Save(image, new TiffEncoder());

        VerifyPixels(image, tiff);
        using var saved = Image.Load<Rgb24>(tiff);
        for (int i = 1; i < 3; i++)
        {
            Assert.Equal((TiffBitsPerPixel.Bit24, TiffPhotometricInterpretation.Rgb, compression, predictor), GetSettings(saved.Frames[i]));
        }
    }

    [Fact]
    public void Save_AddedPageWithoutMetadata_UsesTheOptions()
    {
        using Image<Rgb24> image = CreatePages(PageKind.Fax4);
        using Image<Rgb24> added = CreateImage(PageKind.Bilevel);
        image.Frames.AddFrame(added.Frames.RootFrame);

        using var saved = Image.Load<Rgb24>(Save(image, new TiffEncoder { BitsPerPixel = TiffBitsPerPixel.Bit1 }));

        Assert.All(GetSettings(saved), settings => Assert.Equal(
            (TiffBitsPerPixel.Bit1, TiffPhotometricInterpretation.WhiteIsZero, TiffCompression.CcittGroup4Fax, TiffPredictor.None),
            settings));
    }

    [Fact]
    public async Task Save_AgainWithTheSameEncoder_GivesTheSameFile()
    {
        using Image<Rgb24> image = CreatePages(PageKind.Fax4, PageKind.ColorLzwPredictor, PageKind.Gray, PageKind.Palette);
        using Image<Rgb24> added = CreateImage(PageKind.Color);
        image.Frames.AddFrame(added.Frames.RootFrame);
        using Image<Rgb24> other = CreatePages(PageKind.Color);
        var encoder = new TiffEncoder();

        byte[] first = Save(image, encoder);
        Save(other, encoder);

        Assert.Equal(first, Save(image, encoder));
        using var stream = new MemoryStream();
        await image.SaveAsync(stream, encoder, TestContext.Current.CancellationToken);
        Assert.Equal(first, stream.ToArray());
    }

    // Several threads can save an image at the same time, so a save must not add metadata to it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Save_FramesWithoutTiffMetadata_DoesNotChangeTheMetadata(bool loaded)
    {
        using Image<Rgb24> image = loaded ? CreatePages(PageKind.Color) : new Image<Rgb24>(Width, Height);
        image.Frames.CreateFrame();

        Save(image, new TiffEncoder());

        Assert.Equal(loaded, image.Frames.RootFrame.Metadata.GetFormatMetadataOrNull(TiffFormat.Instance) is not null);
        Assert.Null(image.Frames[1].Metadata.GetFormatMetadataOrNull(TiffFormat.Instance));
    }

    private static void VerifyKeepsPages(params PageKind[] kinds)
    {
        using Image<Rgb24> source = CreatePages(kinds);

        byte[] tiff = Save(source, new TiffEncoder());

        VerifyPixels(source, tiff);
        using var saved = Image.Load<Rgb24>(tiff);
        Assert.Equal(GetSettings(source), GetSettings(saved));
    }

    private static void VerifyPixels(Image<Rgb24> source, byte[] tiff)
    {
        using var actual = Image.Load<Rgb24>(tiff);
        ImageComparer.Exact.VerifySimilarity(source, actual);

        using var reference = Image.Load<Rgb24>(tiff, MagickReferenceDecoder.Instance);
        ImageComparer.Exact.VerifySimilarity(source, reference);
    }

    private static (TiffBitsPerPixel? Depth, TiffPhotometricInterpretation? Photometric, TiffCompression? Compression, TiffPredictor Predictor)[] GetSettings(Image<Rgb24> image)
        => ((IEnumerable<ImageFrame<Rgb24>>)image.Frames).Select(f => GetSettings(f)).ToArray();

    private static (TiffBitsPerPixel? Depth, TiffPhotometricInterpretation? Photometric, TiffCompression? Compression, TiffPredictor Predictor) GetSettings(ImageFrame<Rgb24> frame)
    {
        TiffFrameMetadata metadata = frame.Metadata.GetTiffMetadata();
        return (metadata.BitsPerPixel, metadata.PhotometricInterpretation, metadata.Compression, metadata.Predictor ?? TiffPredictor.None);
    }

    private static Rgb24[] GetPixels(ImageFrame<Rgb24> frame)
    {
        var pixels = new Rgb24[frame.Width * frame.Height];
        frame.CopyPixelDataTo(pixels);
        return pixels;
    }

    private static byte[] Save(Image<Rgb24> image, TiffEncoder encoder)
    {
        using var stream = new MemoryStream();
        image.Save(stream, encoder);
        return stream.ToArray();
    }

    /// <summary>
    /// Creates an image of pages that are each loaded from a TIFF of the given kind.
    /// </summary>
    private static Image<Rgb24> CreatePages(params PageKind[] kinds)
    {
        Image<Rgb24> result = null;
        foreach (PageKind kind in kinds)
        {
            using Image<Rgb24> pixels = CreateImage(kind);
            var page = Image.Load<Rgb24>(Save(pixels, CreateEncoder(kind)));
            if (result is null)
            {
                result = page;
                continue;
            }

            result.Frames.AddFrame(page.Frames.RootFrame);
            page.Dispose();
        }

        return result;
    }

    private static TiffEncoder CreateEncoder(PageKind kind)
    {
        (TiffBitsPerPixel depth, TiffPhotometricInterpretation photometric, TiffCompression compression, TiffPredictor predictor) = kind switch
        {
            PageKind.Gray => (TiffBitsPerPixel.Bit8, TiffPhotometricInterpretation.BlackIsZero, TiffCompression.None, TiffPredictor.None),
            PageKind.GrayDeflate => (TiffBitsPerPixel.Bit8, TiffPhotometricInterpretation.BlackIsZero, TiffCompression.Deflate, TiffPredictor.None),
            PageKind.WhiteIsZeroPackBits => (TiffBitsPerPixel.Bit8, TiffPhotometricInterpretation.WhiteIsZero, TiffCompression.PackBits, TiffPredictor.None),
            PageKind.Color => (TiffBitsPerPixel.Bit24, TiffPhotometricInterpretation.Rgb, TiffCompression.None, TiffPredictor.None),
            PageKind.ColorLzwPredictor => (TiffBitsPerPixel.Bit24, TiffPhotometricInterpretation.Rgb, TiffCompression.Lzw, TiffPredictor.Horizontal),
            PageKind.ColorDeflatePredictor => (TiffBitsPerPixel.Bit24, TiffPhotometricInterpretation.Rgb, TiffCompression.Deflate, TiffPredictor.Horizontal),
            PageKind.Bilevel => (TiffBitsPerPixel.Bit1, TiffPhotometricInterpretation.BlackIsZero, TiffCompression.None, TiffPredictor.None),
            PageKind.Fax3 => (TiffBitsPerPixel.Bit1, TiffPhotometricInterpretation.WhiteIsZero, TiffCompression.CcittGroup3Fax, TiffPredictor.None),
            PageKind.Fax4 => (TiffBitsPerPixel.Bit1, TiffPhotometricInterpretation.WhiteIsZero, TiffCompression.CcittGroup4Fax, TiffPredictor.None),
            PageKind.Palette => (TiffBitsPerPixel.Bit8, TiffPhotometricInterpretation.PaletteColor, TiffCompression.None, TiffPredictor.None),
            PageKind.Palette4BitLzw => (TiffBitsPerPixel.Bit4, TiffPhotometricInterpretation.PaletteColor, TiffCompression.Lzw, TiffPredictor.None),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        return new TiffEncoder { BitsPerPixel = depth, PhotometricInterpretation = photometric, Compression = compression, HorizontalPredictor = predictor };
    }

    /// <summary>
    /// Creates random pixels that a page of the given kind holds without loss.
    /// </summary>
    private static Image<Rgb24> CreateImage(PageKind kind)
    {
        var random = new Random((int)kind);
        var image = new Image<Rgb24>(Width, Height);
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                byte value = (byte)random.Next(256);
                image[x, y] = kind switch
                {
                    PageKind.Gray or PageKind.GrayDeflate or PageKind.WhiteIsZeroPackBits => new Rgb24(value, value, value),
                    PageKind.Bilevel or PageKind.Fax3 or PageKind.Fax4 => value < 128 ? new Rgb24(0, 0, 0) : new Rgb24(255, 255, 255),
                    PageKind.Palette or PageKind.Palette4BitLzw => value < 128 ? new Rgb24(255, 0, 0) : new Rgb24(0, 0, 255),
                    _ => new Rgb24(value, (byte)random.Next(256), (byte)random.Next(256))
                };
            }
        }

        return image;
    }

    /// <summary>
    /// Creates a little-endian TIFF with an uncompressed gray page and an uncompressed red page of 16 x 16 pixels.
    /// </summary>
    private static byte[] CreateGrayAndRedTiff(bool colorFirst)
    {
        const int size = 16;
        const int headerLength = 8;
        const int entryCount = 9;
        const int directoryLength = 2 + (entryCount * 12) + 4;
        byte[] gray = Enumerable.Repeat((byte)120, size * size).ToArray();
        byte[] red = Enumerable.Repeat(new byte[] { 220, 40, 60 }, size * size).SelectMany(b => b).ToArray();
        byte[][] pages = colorFirst ? new[] { red, gray } : new[] { gray, red };

        var file = new List<byte> { (byte)'I', (byte)'I', 42, 0 };
        AddLong(headerLength);
        foreach (byte[] pixels in pages)
        {
            bool color = pixels == red;
            int bitsOffset = file.Count + directoryLength;
            int pixelsOffset = bitsOffset + 6;
            AddShort(entryCount);
            AddEntry(256, 4, 1, size);
            AddEntry(257, 4, 1, size);
            AddEntry(258, 3, color ? 3 : 1, color ? bitsOffset : 8);
            AddEntry(259, 3, 1, 1);
            AddEntry(262, 3, 1, color ? 2 : 1);
            AddEntry(273, 4, 1, pixelsOffset);
            AddEntry(277, 3, 1, color ? 3 : 1);
            AddEntry(278, 4, 1, size);
            AddEntry(279, 4, 1, pixels.Length);
            AddLong(pixels == pages[0] ? pixelsOffset + pixels.Length : 0);
            AddShort(8);
            AddShort(8);
            AddShort(8);
            file.AddRange(pixels);
        }

        return file.ToArray();

        void AddShort(int value) => file.AddRange(new[] { (byte)value, (byte)(value >> 8) });

        void AddLong(int value)
        {
            byte[] bytes = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
            file.AddRange(bytes);
        }

        void AddEntry(int tag, int type, int count, int value)
        {
            AddShort(tag);
            AddShort(type);
            AddLong(count);
            AddLong(value);
        }
    }
}
