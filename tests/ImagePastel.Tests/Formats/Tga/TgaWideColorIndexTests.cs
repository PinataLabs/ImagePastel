// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tga;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tga;

/// <summary>
/// Tests color-mapped files whose color map indices have two bytes.
/// </summary>
[Trait("Format", "Tga")]
public class TgaWideColorIndexTests
{
    private const int EntryCount = 300;

    private static readonly byte[] PixelDepths = [15, 16];

    private static readonly bool[] Compressions = [false, true];

    // By the size of an entry in bits: the bytes and the color of the two entries that the tests use.
    private static readonly Dictionary<byte, (byte[] FirstEntry, Rgba32 First, byte[] SecondEntry, Rgba32 Second)> Entries = new()
    {
        [8] = ([50], new(50, 50, 50), [200], new(200, 200, 200)),
        [15] = ([0x00, 0x7C], new(255, 0, 0), [0xE0, 0x03], new(0, 255, 0)),
        [16] = ([0x00, 0x7C], new(255, 0, 0), [0xE0, 0x03], new(0, 255, 0)),
        [24] = ([1, 0, 0], new(0, 0, 1), [2, 129, 100], new(100, 129, 2)),
        [32] = ([1, 0, 0, 255], new(0, 0, 1), [2, 129, 100, 77], new(100, 129, 2, 77))
    };

    public static readonly TheoryData<byte, bool, byte, byte> Layouts = CreateLayouts();

    public static readonly TheoryData<byte, bool> Types = new MatrixTheoryData<byte, bool>(PixelDepths, Compressions);

    public static readonly TheoryData<byte, bool, byte> TypesAndColorMapDepths = new MatrixTheoryData<byte, bool, byte>(PixelDepths, Compressions, [.. Entries.Keys]);

    [Theory]
    [MemberData(nameof(Layouts))]
    public void Decode_IndexPast255_GivesColorOfEntry(byte pixelDepth, bool isRle, byte origin, byte colorMapDepth)
    {
        byte[] data = CreateFile(pixelDepth, isRle, colorMapDepth, 0, origin, 2, 2, [1, 258, 258, 258]);

        using Image<Rgba32> image = Image.Load<Rgba32>(data);

        // Only the first pixel of the file has the first color. The origins are bottom left, bottom right, top left and top right.
        int firstX = origin & 1;
        int firstY = (origin & 2) != 0 ? 0 : 1;
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 2; x++)
            {
                Assert.Equal(x == firstX && y == firstY ? Entries[colorMapDepth].First : Entries[colorMapDepth].Second, image[x, y]);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void Decode_ColorMapWithFirstIndexPast255_SubtractsIt(byte pixelDepth, bool isRle)
    {
        byte[] data = CreateFile(pixelDepth, isRle, 24, 1000, 2, 2, 1, [1001, 1258]);

        using Image<Rgba32> image = Image.Load<Rgba32>(data);

        Assert.Equal(new Rgba32(0, 0, 1), image[0, 0]);
        Assert.Equal(new Rgba32(100, 129, 2), image[1, 0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_LargestColorMap_ReachesLastEntry(bool isRle)
    {
        byte[] colorMap = new byte[ushort.MaxValue * 3];
        colorMap[^1] = 255;
        byte[] data = [.. CreateHeader(isRle, 0, ushort.MaxValue, 24, 1, 1, 16, 2), .. colorMap, .. isRle ? new byte[] { 0x80 } : [], 0xFE, 0xFF];

        using Image<Rgba32> image = Image.Load<Rgba32>(data);

        Assert.Equal(new Rgba32(255, 0, 0), image[0, 0]);
    }

    [Fact]
    public void Decode_RunOfWideIndices_RepeatsColor()
    {
        byte[] data = [.. CreateHeader(true, 0, EntryCount, 24, 3, 2, 16, 2), .. CreateColorMap(24), 0x80 | 4, 2, 1, 0x80, 1, 0];

        using Image<Rgba32> image = Image.Load<Rgba32>(data);

        for (int i = 0; i < 6; i++)
        {
            Assert.Equal(i < 5 ? new Rgba32(100, 129, 2) : new Rgba32(0, 0, 1), image[i % 3, i / 3]);
        }
    }

    [Theory]
    [MemberData(nameof(TypesAndColorMapDepths))]
    public void Decode_IndexPastColorMap_ThrowsImageFormatException(byte pixelDepth, bool isRle, byte colorMapDepth)
    {
        foreach (int index in new[] { EntryCount, 256 * 100, 0x7FFF })
        {
            byte[] data = CreateFile(pixelDepth, isRle, colorMapDepth, 0, 2, 2, 1, [1, index]);

            Assert.ThrowsAny<ImageFormatException>(() => Image.Load<Rgba32>(data));
        }
    }

    [Theory]
    [MemberData(nameof(TypesAndColorMapDepths))]
    public void Decode_DataEndsEarly_ThrowsImageFormatException(byte pixelDepth, bool isRle, byte colorMapDepth)
    {
        byte[] data = CreateFile(pixelDepth, isRle, colorMapDepth, 0, 2, 2, 2, [1, 258, 1, 258]);

        AssertThrowsIfCut(data);
    }

    // Missing packets of other files are read as runs of 128 pixels.
    [Fact]
    public void Decode_RunLengthDataEndsEarly_ThrowsImageFormatException()
    {
        byte[] data = [.. CreateHeader(true, 0, EntryCount, 24, 128, 2, 16, 2), .. CreateColorMap(24), 0xFF, 2, 1, 0xFF, 2, 1];

        AssertThrowsIfCut(data);
    }

    [Theory]
    [InlineData(24, false)]
    [InlineData(24, true)]
    [InlineData(32, false)]
    [InlineData(32, true)]
    [InlineData(4, false)]
    [InlineData(17, false)]
    public void Decode_UnsupportedIndexSize_ThrowsNotSupportedExceptionBeforeAllocation(byte pixelDepth, bool isRle)
    {
        TestMemoryAllocator allocator = new();
        allocator.EnableNonThreadSafeLogging();
        Configuration configuration = new(new TgaConfigurationModule()) { MemoryAllocator = allocator };
        byte[] data = [.. CreateHeader(isRle, 0, EntryCount, 24, 2, 1, pixelDepth, 2), .. CreateColorMap(24), .. new byte[16]];

        Assert.Throws<NotSupportedException>(() => Image.Load<Rgba32>(configuration, data));
        Assert.DoesNotContain(allocator.AllocationLog, x => x.ElementType == typeof(Rgba32));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_LargeSide_NeedsTwoBytesForEachIndex(bool isRle)
    {
        const int Width = 40000;
        byte[] packets = isRle
            ? [.. Enumerable.Repeat(new byte[] { 0xFF, 2, 1 }, Width / 128).SelectMany(x => x), 0x80 | ((Width % 128) - 1), 2, 1]
            : [.. Enumerable.Repeat(new byte[] { 2, 1 }, Width).SelectMany(x => x)];
        byte[] data = [.. CreateHeader(isRle, 0, EntryCount, 24, Width, 1, 16, 2), .. CreateColorMap(24), .. packets];

        TestMemoryAllocator allocator = new();
        allocator.EnableNonThreadSafeLogging();
        Configuration configuration = new(new TgaConfigurationModule()) { MemoryAllocator = allocator };
        using (Image<Rgba32> image = Image.Load<Rgba32>(configuration, data))
        {
            Assert.Equal(new Rgba32(100, 129, 2), image[0, 0]);
            Assert.Equal(new Rgba32(100, 129, 2), image[Width - 1, 0]);
        }

        Assert.Contains(allocator.AllocationLog, x => x.ElementType == typeof(Rgba32));

        allocator.EnableNonThreadSafeLogging();
        Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgba32>(configuration, data[..^1]));
        Assert.DoesNotContain(allocator.AllocationLog, x => x.ElementType == typeof(Rgba32));
    }

    private static void AssertThrowsIfCut(byte[] data)
    {
        // The buffers of this allocator hold old data.
        Configuration configuration = new(new TgaConfigurationModule()) { MemoryAllocator = new TestMemoryAllocator(dirtyValue: 42) };
        using (Image.Load<Rgba32>(configuration, data))
        {
        }

        // The last 16 bytes have all indices, and the end of the color map.
        for (int length = data.Length - 16; length < data.Length; length++)
        {
            Assert.ThrowsAny<ImageFormatException>(() => Image.Load<Rgba32>(configuration, data[..length]));
        }
    }

    private static TheoryData<byte, bool, byte, byte> CreateLayouts()
    {
        TheoryData<byte, bool, byte, byte> layouts = new();
        foreach (byte pixelDepth in PixelDepths)
        {
            foreach (bool isRle in Compressions)
            {
                for (byte origin = 0; origin < 4; origin++)
                {
                    foreach (byte colorMapDepth in Entries.Keys)
                    {
                        layouts.Add(pixelDepth, isRle, origin, colorMapDepth);
                    }
                }
            }
        }

        return layouts;
    }

    // Entries 1 and 258 have the two colors.
    private static byte[] CreateColorMap(byte colorMapDepth)
    {
        (byte[] firstEntry, _, byte[] secondEntry, _) = Entries[colorMapDepth];
        byte[] colorMap = new byte[EntryCount * firstEntry.Length];
        firstEntry.CopyTo(colorMap, firstEntry.Length);
        secondEntry.CopyTo(colorMap, 258 * secondEntry.Length);
        return colorMap;
    }

    private static byte[] CreateFile(byte pixelDepth, bool isRle, byte colorMapDepth, int firstIndex, byte origin, int width, int height, int[] indices)
    {
        // One packet of single pixels.
        byte[] packetHeader = isRle ? [(byte)(indices.Length - 1)] : [];
        return
        [
            .. CreateHeader(isRle, firstIndex, EntryCount, colorMapDepth, width, height, pixelDepth, origin),
            .. CreateColorMap(colorMapDepth),
            .. packetHeader,
            .. indices.SelectMany(x => new[] { (byte)x, (byte)(x >> 8) })
        ];
    }

    private static byte[] CreateHeader(bool isRle, int firstIndex, int colorMapLength, byte colorMapDepth, int width, int height, byte pixelDepth, byte origin)
        =>
        [
            0, 1, (byte)(isRle ? TgaImageType.RleColorMapped : TgaImageType.ColorMapped),
            (byte)firstIndex, (byte)(firstIndex >> 8), (byte)colorMapLength, (byte)(colorMapLength >> 8), colorMapDepth,
            0, 0, 0, 0, (byte)width, (byte)(width >> 8), (byte)height, (byte)(height >> 8), pixelDepth, (byte)(origin << 4)
        ];
}
