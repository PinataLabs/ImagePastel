// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tga;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tga;

[Trait("Format", "Tga")]
public class TgaColorMapTests
{
    private const int Width = 3;
    private const int Height = 2;

    // The indices are in the order of the file.
    private static readonly byte[] Indices = [0, 1, 2, 2, 0, 1];

    private static readonly byte[] GrayColorMap = [50, 200, 120];

    // Red, green and blue, with 5 bits each. The top bit is not a color.
    private static readonly byte[] ColorMap15Bit = [0x00, 0x7C, 0xE0, 0x03, 0x1F, 0x80];

    private static readonly Rgba32[] Grays = [new(50, 50, 50), new(200, 200, 200), new(120, 120, 120)];

    private static readonly Rgba32[] Colors = [new(255, 0, 0), new(0, 255, 0), new(0, 0, 255)];

    public static readonly TheoryData<byte, byte, bool> Layouts = CreateLayouts();

    [Theory]
    [MemberData(nameof(Layouts))]
    public void Decode_8BitColorMap_GivesGray(byte origin, byte alphaBits, bool isRle)
        => AssertPixels(Grays, CreateColorMapped(8, GrayColorMap, 0, origin, alphaBits, isRle), origin);

    // 15-bit entries have no alpha bit, so they are opaque with every number of alpha bits in the descriptor.
    [Theory]
    [MemberData(nameof(Layouts))]
    public void Decode_15BitColorMap_GivesOpaqueColors(byte origin, byte alphaBits, bool isRle)
        => AssertPixels(Colors, CreateColorMapped(15, ColorMap15Bit, 0, origin, alphaBits, isRle), origin);

    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(1, 1, true)]
    [InlineData(7, 1, false)]
    [InlineData(7, 1, true)]
    [InlineData(9, 2, false)]
    [InlineData(9, 2, true)]
    [InlineData(40, 5, false)]
    [InlineData(40, 5, true)]
    public void Decode_UnsupportedColorMapDepth_ThrowsNotSupportedException(byte depth, int entrySize, bool isRle)
    {
        byte[] data = CreateColorMapped(depth, new byte[3 * entrySize], 0, 2, 0, isRle);

        Assert.Throws<NotSupportedException>(() => Image.Load<Rgba32>(data));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_ColorMapWithFirstIndex_SubtractsIt(bool isRle)
        => AssertPixels(Grays, CreateColorMapped(8, GrayColorMap, 5, 2, 0, isRle), 2);

    [Theory]
    [InlineData(8, false)]
    [InlineData(8, true)]
    [InlineData(15, false)]
    [InlineData(15, true)]
    public void Decode_IndexPastColorMap_ThrowsImageFormatException(byte depth, bool isRle)
    {
        byte[] data = CreateColorMapped(depth, depth == 8 ? GrayColorMap : ColorMap15Bit, 0, 2, 0, isRle);
        data[^1] = 3;

        Assert.Throws<ImageFormatException>(() => Image.Load<Rgba32>(data));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(15)]
    public void Decode_DataEndsEarly_ThrowsImageFormatException(byte depth)
    {
        byte[] data = CreateColorMapped(depth, depth == 8 ? GrayColorMap : ColorMap15Bit, 0, 2, 0, false);

        // The buffers of this allocator hold old data.
        Configuration configuration = new(new TgaConfigurationModule()) { MemoryAllocator = new TestMemoryAllocator(dirtyValue: 42) };
        for (int length = 18; length < data.Length; length++)
        {
            Assert.ThrowsAny<ImageFormatException>(() => Image.Load<Rgba32>(configuration, data.AsSpan(0, length).ToArray()));
        }
    }

    [Theory]
    [InlineData(8, 1, false)]
    [InlineData(15, 2, false)]
    [InlineData(15, 2, true)]
    [InlineData(40, 5, false)]
    public void Decode_TrueColorWithColorMap_SkipsColorMap(byte depth, int entrySize, bool isRle)
    {
        byte[] colorMap = Enumerable.Repeat((byte)99, 3 * entrySize).ToArray();
        byte[] pixels = [30, 20, 10, 60, 50, 40];
        byte[] data = [.. CreateHeader(isRle ? TgaImageType.RleTrueColor : TgaImageType.TrueColor, 0, 3, depth, 2, 1, 24, 0x20), .. colorMap, .. isRle ? new byte[] { 1 } : [], .. pixels];

        using Image<Rgba32> image = Image.Load<Rgba32>(data);

        Assert.Equal(new Rgba32(10, 20, 30), image[0, 0]);
        Assert.Equal(new Rgba32(40, 50, 60), image[1, 0]);
    }

    // Some files have the wrong type. With 8 bits, the pixels of a file with a color map are indices.
    [Fact]
    public void Decode_TrueColorTypeWith8BitPixels_UsesColorMap()
    {
        byte[] colorMap = [30, 20, 10, 60, 50, 40];
        byte[] data = [.. CreateHeader(TgaImageType.TrueColor, 0, 2, 24, 2, 1, 8, 0x20), .. colorMap, 1, 0];

        using Image<Rgba32> image = Image.Load<Rgba32>(data);

        Assert.Equal(new Rgba32(40, 50, 60), image[0, 0]);
        Assert.Equal(new Rgba32(10, 20, 30), image[1, 0]);
    }

    private static TheoryData<byte, byte, bool> CreateLayouts()
    {
        TheoryData<byte, byte, bool> layouts = new();
        for (byte origin = 0; origin < 4; origin++)
        {
            foreach (byte alphaBits in new byte[] { 0, 1, 8 })
            {
                layouts.Add(origin, alphaBits, false);
                layouts.Add(origin, alphaBits, true);
            }
        }

        return layouts;
    }

    private static void AssertPixels(Rgba32[] colorMap, byte[] data, int origin)
    {
        using Image<Rgba32> image = Image.Load<Rgba32>(data);

        // The origins are bottom left, bottom right, top left and top right.
        bool isRight = (origin & 1) != 0;
        bool isTop = (origin & 2) != 0;
        for (int i = 0; i < Indices.Length; i++)
        {
            int x = i % Width;
            int y = i / Width;
            Assert.Equal(colorMap[Indices[i]], image[isRight ? Width - 1 - x : x, isTop ? y : Height - 1 - y]);
        }
    }

    private static byte[] CreateColorMapped(byte depth, byte[] colorMap, byte firstIndex, byte origin, byte alphaBits, bool isRle)
    {
        byte[] header = CreateHeader(
            isRle ? TgaImageType.RleColorMapped : TgaImageType.ColorMapped,
            firstIndex,
            3,
            depth,
            Width,
            Height,
            8,
            (byte)((origin << 4) | alphaBits));

        // One packet of 6 single pixels.
        byte[] packetHeader = isRle ? [5] : [];
        return [.. header, .. colorMap, .. packetHeader, .. Indices.Select(x => (byte)(x + firstIndex))];
    }

    private static byte[] CreateHeader(TgaImageType imageType, byte firstIndex, byte colorMapLength, byte colorMapDepth, byte width, byte height, byte pixelDepth, byte imageDescriptor)
        => [0, 1, (byte)imageType, firstIndex, 0, colorMapLength, 0, colorMapDepth, 0, 0, 0, 0, width, 0, height, 0, pixelDepth, imageDescriptor];
}
