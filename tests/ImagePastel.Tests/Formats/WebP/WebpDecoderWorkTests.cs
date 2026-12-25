// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.Formats.Webp.BitReader;
using PinataLabs.ImagePastel.Formats.Webp.BitWriter;
using PinataLabs.ImagePastel.Formats.Webp.Lossless;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Memory;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Webp;

/// <summary>
/// Decodes small WebP files that claim a large output. The work and memory should follow the size of the data.
/// </summary>
[Trait("Format", "Webp")]
public class WebpDecoderWorkTests
{
    private const uint OpaqueBlack = 0xFF000000;

    [Fact]
    public void Decode_PredictorTransform_DoesNotAllocateASecondImage()
    {
        const int size = 64;
        LosslessWriter writer = LosslessWriter.WithHeader(size, size);
        writer.PredictorTransform(1);
        writer.ConstantImage(0x01020304);

        var allocator = new TestMemoryAllocator();
        allocator.EnableNonThreadSafeLogging();
        Load(writer.ToFile(), allocator).Dispose();

        int imageSizedBuffers = allocator.AllocationLog.Count(a => a.LengthInBytes >= size * size * sizeof(uint));
        Assert.Equal(2, imageSizedBuffers);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    public void Decode_PredictorMode_PredictsFromTheDecodedPixels(int mode)
    {
        // The residual only has a green value, so the other channels stay at zero, except for the alpha of the black prediction.
        const int width = 37;
        const int height = 21;
        const byte residual = 3;
        LosslessWriter writer = LosslessWriter.WithHeader(width, height);
        writer.PredictorTransform((uint)mode);
        writer.ConstantImage((uint)residual << 8);

        byte[,] expected = new byte[height, width];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                expected[y, x] = (byte)(Predict(expected, mode, x, y) + residual);
            }
        }

        using Image<Bgra32> image = Load(writer.ToFile());
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Assert.Equal(expected[y, x], image[x, y].G);
                Assert.Equal(255, image[x, y].A);
            }
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(16)]
    public void Decode_PackedColorIndices_DoesNotAllocateASecondImage(int colors)
    {
        const int size = 1023;
        LosslessWriter writer = LosslessWriter.WithHeader(size, size);
        writer.ColorIndexingTransform(colors, 0x00010203);
        writer.ConstantImage(0x00001B00);

        long allocated = AllocatedBytes(() => Load(writer.ToFile()).Dispose());
        Assert.True(allocated < size * size, $"Decoding allocated {allocated} bytes.");

        using Image<Bgra32> image = Load(writer.ToFile());
        int bits = colors == 2 ? 1 : colors == 4 ? 2 : 4;
        foreach (int y in new[] { 0, 1, size - 1 })
        {
            for (int x = 0; x < size; x++)
            {
                // Color i is (i + 1) times the first color.
                int index = (0x1B >> ((x % (8 / bits)) * bits)) & ((1 << bits) - 1);
                Assert.Equal((byte)(index + 1), image[x, y].R);
            }
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(63, false)]
    [InlineData(63, true)]
    public void Decode_LossyDataEndsAfterTheHeader_MissingRowsAreNotReconstructed(int filterLevel, bool simpleFilter)
    {
        // The rows still have to be copied to the image, but nothing is left to do for each macroblock.
        byte[] header = LossyHeader(filterLevel, simpleFilter);
        int narrow = SpansForMissingRows(160);
        int wide = SpansForMissingRows(1600);

        Assert.True(wide - narrow < 100, $"{narrow} spans for the narrow image, {wide} for the wide image.");

        int SpansForMissingRows(int width)
            => CountSpans(LossyFile(width, 8192, header, 0)) - CountSpans(LossyFile(width, 1024, header, 0));
    }

    [Theory]
    [InlineData(0, false, 16)]
    [InlineData(0, false, 100)]
    [InlineData(0, false, 1000)]
    [InlineData(63, false, 100)]
    [InlineData(63, false, 1001)]
    [InlineData(63, true, 100)]
    [InlineData(63, true, 1001)]
    public void Decode_LossyDataEndsAfterTheHeader_DecodesAsIfFollowedByZeros(int filterLevel, bool simpleFilter, int height)
    {
        const int width = 75;
        byte[] header = LossyHeader(filterLevel, simpleFilter);
        using Image<Rgba32> actual = Image.Load<Rgba32>(LossyFile(width, height, header, 0));
        using Image<Rgba32> expected = Image.Load<Rgba32>(LossyFile(width, height, header, 5 * (height + 16)));

        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(63, false)]
    [InlineData(63, true)]
    public void Decode_LossyFirstPartitionEndsBeforeTheTokens_StillDecodesTheTokens(int filterLevel, bool simpleFilter)
    {
        const int width = 75;
        const int height = 400;
        byte[] header = LossyHeader(filterLevel, simpleFilter);
        byte[] tokens = new byte[3000];
        new Random(1).NextBytes(tokens);
        using Image<Rgba32> actual = Image.Load<Rgba32>(LossyFile(width, height, header, 0, tokens));
        using Image<Rgba32> expected = Image.Load<Rgba32>(LossyFile(width, height, header, 5 * (height + 16), tokens));

        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Theory]
    [InlineData("FF", false, 8190666717459468735)]
    [InlineData("80FF", false, 11127862941314363317)]
    [InlineData("5AA5C3", false, 13298168430134203213)]
    [InlineData("FF", true, 4344035607256409573)]
    [InlineData("80FF", true, 1113457443512786565)]
    [InlineData("5AA5C3", true, 15522998880149278021)]
    public void Decode_LossyFirstPartitionEndsWithBitsLeft_StillReadsThem(string lastBytes, bool isCut, ulong expected)
    {
        // The bits that are left after the end can still give modes that are not zero.
        byte[] file = LossyFile(75, 400, LossyHeader(63, false).Concat(Convert.FromHexString(lastBytes)).ToArray(), 0, new byte[] { 1, 2, 3 });
        if (isCut)
        {
            // The first partition claims to go on after the end of the file, but it ends there.
            file = LossyFile(75, 400, LossyHeader(63, false).Concat(Convert.FromHexString(lastBytes)).ToArray(), 1000);
            file = file.AsSpan(0, file.Length - 1000).ToArray();
        }

        using Image<Rgba32> image = Image.Load<Rgba32>(file);
        ulong hash = 14695981039346656037;
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                hash = (hash ^ image[x, y].PackedValue) * 1099511628211;
            }
        }

        Assert.Equal(expected, hash);
    }

    [Fact]
    public void Decode_LossyFileIsCutInAPartition_MissingRowsAreNotReconstructed()
    {
        // The bits that are left keep giving symbols that use nearly no bits, for as long as the partition claims to go on.
        byte[] header = LossyHeader(0, false, coefficientProbability: 1);
        int narrow = SpansForMissingRows(160);
        int wide = SpansForMissingRows(1600);

        Assert.True(wide - narrow < 100, $"{narrow} spans for the narrow image, {wide} for the wide image.");

        int SpansForMissingRows(int width) => CountSpans(CutFile(width, 2048)) - CountSpans(CutFile(width, 1024));

        byte[] CutFile(int width, int height)
        {
            byte[] file = LossyFile(width, height, header, 0, new byte[] { 0xFF });
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(16), int.MaxValue - 15); // chunk size
            return file;
        }
    }

    [Theory]
    [InlineData("FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF")]
    [InlineData("7F")]
    [InlineData("80FF")]
    [InlineData("0102030405060708090A0B0C0D0E0F")]
    public void Vp8BitReader_AfterAReadPastTheEnd_OnlyReadsZeros(string data)
    {
        for (int seed = 0; seed < 100; seed++)
        {
            using var reader = new Vp8BitReader(new BasicByteBuffer(Convert.FromHexString(data)), (uint)data.Length / 2);
            var random = new Random(seed);
            for (int i = 0; !reader.IsPastEnd; i++)
            {
                Assert.True(i < 100_000, "The reader does not reach the end.");
                Read(reader, random);
            }

            for (int i = 0; i < 1000; i++)
            {
                Assert.Equal(0, Read(reader, random));
            }
        }

        static int Read(Vp8BitReader reader, Random random)
            => random.Next(4) == 0 ? (1 - reader.GetSigned(1)) / 2 : reader.GetBit(random.Next(1, 256));
    }

    [Theory]
    [InlineData("9001009D012A", 35)] // The first partition ends within the data, and there are 8 token partitions.
    [InlineData("F0FFFF9D012A", int.MaxValue - 15)] // The first partition claims more than the data.
    public void Decode_LossyDataHasOnlyOnes_MissingRowsAreNotReconstructed(string start, int chunkSize)
    {
        int narrow = SpansForMissingRows(160);
        int wide = SpansForMissingRows(1600);

        Assert.True(wide - narrow < 100, $"{narrow} spans for the narrow image, {wide} for the wide image.");

        int SpansForMissingRows(int width) => CountSpans(CreateFile(width, 2048)) - CountSpans(CreateFile(width, 1024));

        byte[] CreateFile(int width, int height)
        {
            byte[] payload = Enumerable.Repeat((byte)0xFF, 35).ToArray();
            Convert.FromHexString(start).CopyTo(payload, 0);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(6), (ushort)width);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(8), (ushort)height);
            byte[] file = RiffFile(Chunk("VP8 "u8, payload));
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(16), chunkSize);
            return file;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_ChunkAfterTheImageIsCorrupt_ReturnsEachBufferOnce(bool isLossless)
        => AssertThrowsAndReleasesTheBuffers<InvalidImageContentException>(FileWithTwoAlphaChunks(isLossless, Array.Empty<byte>()));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_SecondAlphaChunkAfterTheImage_ReturnsEachBufferOnce(bool isLossless)
    {
        byte[] data = FileWithTwoAlphaChunks(isLossless, new byte[17]);
        bool isDecoded = false;
        for (int allowed = 0; !isDecoded; allowed++)
        {
            var allocator = new RefusingAllocator(allowed);
            allocator.EnableNonThreadSafeLogging();
            try
            {
                Load(data, allocator).Dispose();
                isDecoded = true;
            }
            catch (InvalidImageContentException ex) when (ex.InnerException is InvalidMemoryOperationException)
            {
            }

            AssertEachBufferReturnedOnce(allocator);
        }
    }

    private static byte[] FileWithTwoAlphaChunks(bool isLossless, byte[] secondAlpha)
    {
        byte[] header = { 0x10, 0, 0, 0, 3, 0, 0, 3, 0, 0 }; // alpha, 4x4
        LosslessWriter writer = LosslessWriter.WithHeader(4, 4);
        writer.Bits(0, 3); // no transform, no color cache, no entropy image
        writer.Group(OpaqueBlack);
        byte[] image = isLossless ? Chunk("VP8L"u8, writer.ToArray()) : LossyChunk(4, 4, LossyHeader(0, false), 0);
        return RiffFile(Chunk("VP8X"u8, header), Chunk("ALPH"u8, new byte[17]), image, Chunk("ALPH"u8, secondAlpha));
    }

    [Fact]
    public void Vp8BitReader_FirstByteIsLargerThanTheRange_OnlyReadsOnes()
    {
        // An encoder can not write 0xFF as the first byte. The value then stays above the range, and gets further away with each bit.
        byte[] data = Enumerable.Repeat((byte)0xFF, 32).ToArray();
        using var reader = new Vp8BitReader(new BasicByteBuffer(data), (uint)data.Length);
        for (int i = 0; i < 100; i++)
        {
            Assert.Equal(-1, reader.GetSigned(1));
            Assert.Equal(1, reader.GetBit(128));
        }
    }

    [Theory]
    [InlineData(WebpFileFormatType.Lossy, false, 256)]
    [InlineData(WebpFileFormatType.Lossy, true, 256)]
    [InlineData(WebpFileFormatType.Lossy, true, 4)]
    [InlineData(WebpFileFormatType.Lossless, true, 256)]
    [InlineData(WebpFileFormatType.Lossless, false, 4)]
    public void Decode_AllocatorRefusesABuffer_ReturnsAllOthers(WebpFileFormatType fileFormat, bool hasAlpha, int levels)
    {
        var random = new Random(1);
        using var image = new Image<Bgra32>(40, 40);
        for (int i = 0; i < 1600; i++)
        {
            byte level = (byte)(random.Next(levels) * (255 / (levels - 1)));
            image[i % 40, i / 40] = new Bgra32(level, level, level, hasAlpha ? level : byte.MaxValue);
        }

        using var stream = new MemoryStream();
        image.Save(stream, new WebpEncoder { FileFormat = fileFormat });
        byte[] data = stream.ToArray();

        var leaks = new List<string>();
        bool isDecoded = false;
        for (int allowed = 0; !isDecoded; allowed++)
        {
            var allocator = new RefusingAllocator(allowed);
            allocator.EnableNonThreadSafeLogging();
            try
            {
                Load(data, allocator).Dispose();
                isDecoded = true;
            }
            catch (InvalidImageContentException ex) when (ex.InnerException is InvalidMemoryOperationException)
            {
            }

            if (allocator.AllocationLog.Count != allocator.ReturnLog.Count)
            {
                leaks.Add($"{allocator.AllocationLog.Count - allocator.ReturnLog.Count} after {allowed}");
            }
        }

        Assert.True(leaks.Count == 0, "Buffers not returned: " + string.Join(", ", leaks));
    }

    private sealed class RefusingAllocator : TestMemoryAllocator
    {
        private int allowed;

        public RefusingAllocator(int allowed) => this.allowed = allowed;

        public override IMemoryOwner<T> Allocate<T>(int length, AllocationOptions options = AllocationOptions.None)
            => this.allowed-- > 0 ? base.Allocate<T>(length, options) : throw new InvalidMemoryOperationException("Refused.");
    }

    [Fact]
    public void Decode_UncompressedAlphaIsTooShort_ThrowsBeforeAllocatingTheAlpha()
    {
        const int size = 160;
        byte[] data = AlphaFile(size, size, new byte[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 });
        var allocator = new TestMemoryAllocator();
        allocator.EnableNonThreadSafeLogging();

        Assert.Throws<ImageFormatException>(() => Load(data, allocator));
        Assert.DoesNotContain(allocator.AllocationLog, a => a.ElementType == typeof(byte) && a.Length == size * size);
    }

    [Fact]
    public void Decode_CompressedAlphaEndsEarly_MissingRowsAreTransparent()
    {
        // One bit for each pixel, so the data ends within the first rows.
        const int size = 64;
        LosslessWriter writer = new();
        writer.ColorIndexingTransform(256, 0x00000100);
        writer.Bits(0, 3); // no transform, color cache or entropy image
        writer.SimpleCode(10, 20);
        writer.SimpleCode(0);
        writer.SimpleCode(0);
        writer.SimpleCode(0);
        writer.SimpleCode(0);
        writer.Bits(0, 24);
        writer.Bits(0, 24);
        writer.Bits(0, 24);

        using Image<Bgra32> image = Load(AlphaFile(size, size, writer.ToArray().Prepend((byte)1).ToArray()), new TestMemoryAllocator(77));

        Assert.Equal(11, image[0, 0].A);
        for (int x = 0; x < size; x++)
        {
            Assert.Equal(0, image[x, size - 1].A);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_CompressedConstantAlpha_AllocatesOneBytePerPixelWithAPalette(bool palette)
    {
        const int size = 160;
        LosslessWriter writer = new();
        if (palette)
        {
            writer.ColorIndexingTransform(256, 0x00000100);
        }

        writer.ConstantImage(99 << 8);
        writer.Bits(0, 24);
        writer.Bits(0, 24);
        writer.Bits(0, 24);

        var allocator = new TestMemoryAllocator();
        allocator.EnableNonThreadSafeLogging();
        using Image<Bgra32> image = Load(AlphaFile(size, size, writer.ToArray().Prepend((byte)1).ToArray()), allocator);

        int alpha = palette ? 100 : 99;
        Assert.Equal(alpha, image[0, 0].A);
        Assert.Equal(alpha, image[size - 1, 17].A);
        Assert.Equal(alpha, image[3, size - 1].A);
        int pixelBuffers = allocator.AllocationLog.Count(a => a.ElementType == typeof(uint) && a.Length == size * size);
        Assert.Equal(palette ? 0 : 1, pixelBuffers);
    }

    [Fact]
    public void Decode_HuffmanGroupsWithoutData_DoesNotAllocateTheirTables()
    {
        LosslessWriter writer = LosslessWriter.WithHeader(1, 1);
        writer.Bits(0, 1);
        writer.ColorCache(11);
        writer.EntropyImage(2);
        writer.ConstantImage(0x00FFFF00, isLevel0: false);
        byte[] data = writer.ToFile();

        long allocated = AllocatedBytes(() => Assert.Throws<ImageFormatException>(() => Load(data)));
        Assert.True(allocated < 4 * 1024 * 1024, $"Decoding allocated {allocated} bytes.");
    }

    [Fact]
    public void Decode_UnusedHuffmanGroups_DoesNotKeepTheirTables()
    {
        const int groups = 0x10000;
        LosslessWriter writer = LosslessWriter.WithHeader(1, 1);
        writer.Bits(0, 1);
        writer.Bits(0, 1);
        writer.EntropyImage(2);
        writer.ConstantImage((groups - 1) << 8, isLevel0: false);
        for (int i = 0; i < groups; i++)
        {
            writer.Group(i == groups - 1 ? 0xFF102030 : 0);
        }

        byte[] data = writer.ToFile();
        long allocated = AllocatedBytes(() =>
        {
            using Image<Bgra32> image = Load(data);
            Assert.Equal(0xFF102030, image[0, 0].PackedValue);
        });
        Assert.True(allocated < 8 * 1024 * 1024, $"Decoding allocated {allocated} bytes.");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(4, true)]
    [InlineData(256, true)]
    public void Decode_AlphaWithOtherTransforms_UndoesAllOfThem(int colors, bool predictor)
    {
        const int size = 30;
        LosslessWriter writer = new();
        if (colors > 0)
        {
            writer.ColorIndexingTransform(colors, 0x00000100);
        }

        if (predictor)
        {
            writer.PredictorTransform(1);
        }
        else
        {
            writer.SubtractGreenTransform();
        }

        writer.ConstantImage(3 << 8);

        using Image<Bgra32> image = Load(AlphaFile(size, size, writer.ToArray().Prepend((byte)1).ToArray()));
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // The predictor adds 3 for each step to the right or down. Color i has the alpha i + 1.
                int packedX = colors == 4 ? x / 4 : x;
                int value = predictor ? 3 * (packedX + y + 1) : 3;
                int expected = colors switch
                {
                    0 => value,
                    4 => ((value >> ((x % 4) * 2)) & 3) + 1,
                    _ => value + 1
                };
                Assert.Equal((byte)expected, image[x, y].A);
            }
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(8)]
    public void Decode_ShortCompressedAlpha_Loads(int length)
    {
        using Image<Bgra32> image = Load(AlphaFile(8, 8, ShortAlpha(length)));

        Assert.Equal(1, image[0, 0].A);
        Assert.Equal(1, image[7, 7].A);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Decode_CompressedAlphaWithoutItsCodes_ThrowsAFormatException(int length)
        => Assert.Throws<ImageFormatException>(() => Load(AlphaFile(8, 8, ShortAlpha(length))));

    [Fact]
    public void Decode_BackwardReferencePastTheLastPixel_ThrowsAContentException()
    {
        // The copies of 3 pixels go two pixels over the end of the last tile.
        byte[] data = FileWithCopyOverTheEnd(LosslessWriter.WithHeader(48, 19), 48, 19, 0xFF112233);

        Assert.Throws<InvalidImageContentException>(() => Load(data));
    }

    [Fact]
    public void Decode_BackwardReferencePastTheLastPackedPixel_IsClipped()
    {
        const int width = 50;
        const int height = 19;
        LosslessWriter writer = LosslessWriter.WithHeader(width, height);
        writer.ColorIndexingTransform(4, 0x00010203);
        byte[] data = FileWithCopyOverTheEnd(writer, 13, height, 0x00001B00);

        using Image<Bgra32> image = Load(data);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Assert.Equal((byte)(((0x1B >> ((x % 4) * 2)) & 3) + 1), image[x, y].R);
            }
        }
    }

    private static byte[] FileWithCopyOverTheEnd(LosslessWriter writer, int width, int height, uint color)
    {
        writer.Bits(0, 1);
        writer.Bits(0, 1);
        writer.EntropyImage(2);
        writer.AlternatingImage(width, height, 2);
        writer.Group(color);
        writer.BackwardReferenceGroup(3, 0);
        return writer.ToFile();
    }

    [Fact]
    public void Decode_LossyFileWithoutItsAlphaChunk_ThrowsAContentException()
    {
        byte[] header = new byte[10];
        header[0] = 0x10; // alpha
        byte[] data = RiffFile(Chunk("VP8X"u8, header), LossyChunk(1, 1, LossyHeader(0, false), 0));

        Assert.Throws<InvalidImageContentException>(() => Load(data));
    }

    [Fact]
    public void Decode_LosslessVersionIsNotZero_ThrowsAContentException()
    {
        LosslessWriter writer = LosslessWriter.WithHeader(1, 1, version: 1);
        writer.ConstantImage(OpaqueBlack);
        byte[] data = writer.ToFile();

        Assert.Throws<InvalidImageContentException>(() => Load(data));
        Assert.Throws<InvalidImageContentException>(() => Image.Identify(data));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_SecondTransformIsBad_ReleasesTheBuffers(bool isAlpha)
        => AssertThrowsAndReleasesTheBuffers(isAlpha, writer =>
        {
            writer.PredictorTransform(1);
            writer.PredictorTransform(1);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_CodesAfterTheEntropyImageAreBad_ReleasesTheBuffers(bool isAlpha)
        => AssertThrowsAndReleasesTheBuffers(isAlpha, writer =>
        {
            writer.Bits(0, 2); // no transform or color cache
            writer.EntropyImage(2);
            writer.ConstantImage(0, isLevel0: false);
            writer.Bits(0, 24);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_PixelsOfATransformAreBad_ReleasesTheBuffers(bool isAlpha)
        => AssertThrowsAndReleasesTheBuffers(isAlpha, writer =>
        {
            writer.Bits(1, 1);
            writer.Bits((uint)Vp8LTransformType.PredictorTransform, 2);
            writer.Bits(0, 3); // tiles of 4 pixels, so one pixel
            writer.Bits(0, 1); // no color cache
            writer.BackwardReferenceGroup(3, 0);
            writer.Bits(0, 24);
        });

    [Fact]
    public void Decode_ImageDataInAnAnimation_ReleasesTheBuffers()
    {
        byte[] header = new byte[10];
        header[0] = 0x02; // animation
        byte[] data = RiffFile(Chunk("VP8X"u8, header), LossyChunk(1, 1, LossyHeader(0, false), 0));

        AssertThrowsAndReleasesTheBuffers<NotSupportedException>(data);
    }

    private static void AssertThrowsAndReleasesTheBuffers(bool isAlpha, Action<LosslessWriter> write)
    {
        LosslessWriter writer = isAlpha ? new() : LosslessWriter.WithHeader(4, 4);
        write(writer);
        byte[] data = isAlpha ? AlphaFile(4, 4, writer.ToArray().Prepend((byte)1).ToArray()) : writer.ToFile();
        AssertThrowsAndReleasesTheBuffers<ImageFormatException>(data);
    }

    private static void AssertThrowsAndReleasesTheBuffers<TException>(byte[] data)
        where TException : Exception
    {
        var allocator = new TestMemoryAllocator();
        allocator.EnableNonThreadSafeLogging();

        Assert.ThrowsAny<TException>(() => Load(data, allocator));
        AssertEachBufferReturnedOnce(allocator);
    }

    private static void AssertEachBufferReturnedOnce(TestMemoryAllocator allocator)
        => Assert.Equal(
            allocator.AllocationLog.Select(a => a.HashCodeOfBuffer).OrderBy(h => h),
            allocator.ReturnLog.Select(r => r.HashCodeOfBuffer).OrderBy(h => h));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(16)]
    public void Decode_PackedAlphaWithAColorCache_DecodesTheWholeWidth(int colors)
    {
        // The color cache makes the decoder use 32 bits for each pixel.
        const int size = 25;
        LosslessWriter writer = new();
        writer.ColorIndexingTransform(colors, 0x00000100);
        writer.Bits(0, 1);
        writer.ColorCache(2);
        writer.Bits(0, 1);
        writer.Group(0x00001B00);
        writer.Bits(0, 24);
        writer.Bits(0, 24);

        using Image<Bgra32> image = Load(AlphaFile(size, size, writer.ToArray().Prepend((byte)1).ToArray()), new TestMemoryAllocator(77));
        int bits = colors == 2 ? 1 : colors == 4 ? 2 : 4;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // Color i has the alpha i + 1.
                int index = (0x1B >> ((x % (8 / bits)) * bits)) & ((1 << bits) - 1);
                Assert.Equal((byte)(index + 1), image[x, y].A);
            }
        }
    }

    [Theory]
    [InlineData(4, 0)]
    [InlineData(4, 2)]
    [InlineData(256, 0)]
    [InlineData(256, 2)]
    [InlineData(0, 0)]
    public void Decode_CompressedAlphaIsCut_DoesNotShowOldMemory(int colors, int colorCacheBits)
    {
        const int width = 25;
        const int height = 40;
        LosslessWriter writer = new();
        if (colors > 0)
        {
            writer.ColorIndexingTransform(colors, 0x00000100);
        }

        writer.Bits(0, 1);
        writer.ColorCache(colorCacheBits);
        writer.Bits(0, 1);
        writer.SimpleCode(0x1B, 0x72);
        for (int i = 0; i < 4; i++)
        {
            writer.SimpleCode(0);
        }

        var random = new Random(1);
        for (int i = 0; i < width * height; i++)
        {
            writer.Bits((uint)random.Next(2), 1);
        }

        byte[] alpha = writer.ToArray();
        int decoded = 0;
        for (int filter = 0; filter < 4; filter++)
        {
            for (int length = 8; length <= alpha.Length; length++)
            {
                byte[] file = AlphaFile(width, height, alpha.Take(length).Prepend((byte)(1 | (filter << 2))).ToArray());
                using Image<Bgra32> expected = LoadWithDirtyMemory(file, 0);
                using Image<Bgra32> actual = LoadWithDirtyMemory(file, 77);
                Assert.Equal(expected is null, actual is null);
                if (expected is not null)
                {
                    decoded++;
                    ImageComparer.Exact.VerifySimilarity(expected, actual);
                }
            }
        }

        Assert.True(decoded > alpha.Length, $"{decoded} files were decoded.");
    }

    [Theory]
    [InlineData("58A39765", 0)]
    [InlineData("58BF5F9FE56A7430E5", 0)]
    public void Decode_HuffmanGroupsAfterTheEndOfTheData_WorkDoesNotFollowTheirNumber(string codes, uint expected)
    {
        // The reader repeats the last 64 bits after the end of the data.
        byte[] few = FileWithRepeatedBits(0x1000, codes);
        byte[] many = FileWithRepeatedBits(0x10000, codes);
        int fewCount = CountSpans(few);
        int manyCount = CountSpans(many);

        Assert.True(manyCount < fewCount * 2, $"{fewCount} spans for few groups, {manyCount} for many groups.");
        using Image<Bgra32> image = Load(many);
        Assert.Equal(expected, image[0, 0].PackedValue);
    }

    [Fact]
    public void Decode_TilesWithTheSameConstantGroup_WorkDoesNotFollowTheWidth()
    {
        const int height = 64;
        int narrow = CountSpans(TiledFile(256, height, 2, w => w.ConstantImage(0, isLevel0: false), 0xFF010203));
        int wide = CountSpans(TiledFile(4096, height, 2, w => w.ConstantImage(0, isLevel0: false), 0xFF010203));

        Assert.True(wide - narrow < 100, $"{narrow} spans for the narrow image, {wide} for the wide image.");
    }

    [Fact]
    public void Decode_LosslessDataEndsBeforeTheChunk_MissingRowsAreFilled()
    {
        // The rows still have to be copied to the image, but nothing is left to do for each pixel.
        int narrow = SpansForMissingRows(64);
        int wide = SpansForMissingRows(4096);

        Assert.True(wide - narrow < 100, $"{narrow} spans for the narrow image, {wide} for the wide image.");

        static int SpansForMissingRows(int width)
            => CountSpans(LosslessFileWithMissingData(width, 128, 0x100000)) - CountSpans(LosslessFileWithMissingData(width, 64, 0x100000));
    }

    [Theory]
    [InlineData(64, 0x100000)]
    [InlineData(100, 700)] // The chunk ends before the last pixel.
    public void Decode_LosslessDataEndsBeforeTheChunk_DecodesAsIfFollowedByZeros(int size, int chunkSize)
    {
        byte[] data = LosslessFileWithMissingData(size, size, chunkSize);
        byte[] padded = new byte[20 + chunkSize];
        data.CopyTo(padded, 0);

        using Image<Bgra32> expected = Load(padded);
        using Image<Bgra32> actual = Load(data);
        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(0, 1, 5)]
    [InlineData(0, 2, 3)]
    [InlineData(0, 3, 2)]
    [InlineData(5, 1, 2)]
    [InlineData(5, 3, 3)]
    public void Decode_SymbolsWithoutBits_RepeatUntilTheGroupChanges(int colorCacheBits, int copyLength, int tileBits)
    {
        // The tiles alternate between a literal and a backward reference to the pixel on the left, both without bits.
        const int width = 50;
        const int height = 19;
        LosslessWriter writer = LosslessWriter.WithHeader(width, height);
        writer.Bits(0, 1);
        writer.ColorCache(colorCacheBits);
        writer.EntropyImage(tileBits);
        writer.AlternatingImage(width, height, tileBits);
        writer.Group(0xFF112233);
        writer.BackwardReferenceGroup(copyLength, colorCacheBits);

        using Image<Bgra32> image = Load(writer.ToFile());
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Assert.Equal(0xFF112233, image[x, y].PackedValue);
            }
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Decode_ConstantTiles_HaveTheColorOfTheirGroup(int tileBits)
    {
        const int width = 50;
        const int height = 19;
        byte[] data = TiledFile(width, height, tileBits, w => w.AlternatingImage(width, height, tileBits), 0xFF010203, 0x80405060);

        using Image<Bgra32> image = Load(data);
        int tilesPerRow = LosslessUtils.SubSampleSize(width, tileBits);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int tile = ((y >> tileBits) * tilesPerRow) + (x >> tileBits);
                Assert.Equal((tile & 1) == 0 ? 0xFF010203 : 0x80405060, image[x, y].PackedValue);
            }
        }
    }

    [Fact]
    public void Decode_ColorCacheIndexWithoutBits_Repeats()
    {
        const int size = 20;
        LosslessWriter writer = LosslessWriter.WithHeader(size, size);
        writer.Bits(0, 1);
        writer.ColorCache(4);
        writer.Bits(0, 1);
        writer.SingleSymbolCode(280 + 3, 280 + 16);
        for (int i = 0; i < 4; i++)
        {
            writer.SimpleCode(0);
        }

        using Image<Bgra32> image = Load(writer.ToFile());
        Assert.Equal(0u, image[0, 0].PackedValue);
        Assert.Equal(0u, image[size - 1, size - 1].PackedValue);
    }

    private static byte[] TiledFile(int width, int height, int tileBits, Action<LosslessWriter> entropyImage, params uint[] groups)
    {
        LosslessWriter writer = LosslessWriter.WithHeader(width, height);
        writer.Bits(0, 1);
        writer.Bits(0, 1);
        writer.EntropyImage(tileBits);
        entropyImage(writer);
        foreach (uint color in groups)
        {
            writer.Group(color);
        }

        return writer.ToFile();
    }

    /// <summary>
    /// Builds a file with literals of one bit, whose chunk is longer than the file.
    /// </summary>
    private static byte[] LosslessFileWithMissingData(int width, int height, int chunkSize)
    {
        LosslessWriter writer = LosslessWriter.WithHeader(width, height);
        writer.Bits(0, 1);
        writer.Bits(0, 1);
        writer.Bits(0, 1);
        writer.SimpleCode(10, 20);
        writer.SimpleCode(30);
        writer.SimpleCode(40);
        writer.SimpleCode(255);
        writer.SimpleCode(0);
        writer.Bits(0b1011, 4);
        byte[] data = writer.ToFile();
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), chunkSize + 12);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16), chunkSize);
        return data;
    }

    private static byte[] FileWithRepeatedBits(uint groups, string codes)
    {
        LosslessWriter writer = LosslessWriter.WithHeader(1, 1);
        writer.Bits(0, 1);
        writer.ColorCache(11);
        writer.EntropyImage(2);
        writer.ConstantImage((groups - 1) << 8, isLevel0: false);
        writer.Bits(0b111111, 6);
        foreach (byte value in Convert.FromHexString(codes))
        {
            writer.Bits(value, 8);
        }

        return writer.ToFile();
    }

    private static byte Predict(byte[,] pixels, int mode, int x, int y)
    {
        if (y == 0)
        {
            return x == 0 ? (byte)0 : pixels[0, x - 1];
        }

        if (x == 0)
        {
            return pixels[y - 1, 0];
        }

        // The pixel after the last one of a row is the first one of the next row.
        int left = pixels[y, x - 1];
        int top = pixels[y - 1, x];
        int topLeft = pixels[y - 1, x - 1];
        int topRight = x + 1 < pixels.GetLength(1) ? pixels[y - 1, x + 1] : pixels[y, 0];
        return mode switch
        {
            0 => 0,
            1 => (byte)left,
            2 => (byte)top,
            3 => (byte)topRight,
            4 => (byte)topLeft,
            5 => (byte)((((left + topRight) / 2) + top) / 2),
            6 => (byte)((left + topLeft) / 2),
            7 => (byte)((left + top) / 2),
            8 => (byte)((topLeft + top) / 2),
            9 => (byte)((top + topRight) / 2),
            10 => (byte)((((left + topLeft) / 2) + ((top + topRight) / 2)) / 2),
            11 => (byte)(Math.Abs(left - topLeft) <= Math.Abs(top - topLeft) ? top : left),
            12 => (byte)Math.Clamp(left + top - topLeft, 0, 255),
            13 => (byte)Math.Clamp(((left + top) / 2) + ((((left + top) / 2) - topLeft) / 2), 0, 255),
            _ => 0
        };
    }

    private static Image<Bgra32> Load(byte[] data, MemoryAllocator allocator = null)
    {
        Configuration configuration = Configuration.CreateDefaultInstance();
        configuration.MemoryAllocator = allocator ?? configuration.MemoryAllocator;
        return Image.Load<Bgra32>(configuration, data);
    }

    private static long AllocatedBytes(Action action)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static Image<Bgra32> LoadWithDirtyMemory(byte[] data, byte value)
    {
        try
        {
            return Load(data, new TestMemoryAllocator(value));
        }
        catch (ImageFormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Gets compressed alpha data that needs 23 bits, for an alpha value of 1.
    /// </summary>
    private static byte[] ShortAlpha(int length)
    {
        // No transform, color cache or entropy image, and five codes with a symbol of one bit.
        uint bits = 0;
        for (int i = 0; i < 5; i++)
        {
            bits |= (i < 4 ? 0b1001u : 0b0001u) << (3 + (4 * i));
        }

        byte[] data = new byte[1 + length];
        data[0] = 1;
        for (int i = 0; i < Math.Min(length, 3); i++)
        {
            data[1 + i] = (byte)(bits >> (8 * i));
        }

        return data;
    }

    private sealed class BasicByteBuffer : IMemoryOwner<byte>
    {
        public BasicByteBuffer(byte[] data) => this.Memory = data;

        public Memory<byte> Memory { get; }

        public void Dispose()
        {
        }
    }

    /// <summary>
    /// Counts how often the decoder takes a span of a buffer, as a measure of its work.
    /// </summary>
    private static int CountSpans(byte[] data)
    {
        var allocator = new SpanCountingMemoryAllocator();
        Load(data, allocator).Dispose();
        return allocator.SpanCount;
    }

    /// <summary>
    /// Writes a VP8 header, up to where the modes of the macroblocks start.
    /// </summary>
    private static byte[] LossyHeader(int filterLevel, bool simpleFilter, int? coefficientProbability = null)
    {
        var writer = new BooleanWriter();
        writer.Bits(0, 2); // color space and clamping
        writer.Bits(0, 1); // no segments
        writer.Bits(simpleFilter ? 1 : 0, 1);
        writer.Bits(filterLevel, 6);
        writer.Bits(0, 3); // sharpness
        writer.Bits(0, 1); // no filter deltas
        writer.Bits(0, 2); // one partition
        writer.Bits(20, 7); // quantizer
        writer.Bits(0, 5); // no quantizer deltas
        writer.Bits(0, 1);
        foreach (byte probability in WebpLookupTables.CoeffsUpdateProba)
        {
            writer.Bit(coefficientProbability.HasValue ? 1 : 0, probability);
            if (coefficientProbability.HasValue)
            {
                writer.Bits(coefficientProbability.Value, 8);
            }
        }

        writer.Bits(0, 1); // no skip probability
        return writer.ToArray();
    }

    private static byte[] LossyFile(int width, int height, byte[] firstPartition, int zeros, byte[] tokens = null)
        => RiffFile(LossyChunk(width, height, firstPartition, zeros, tokens));

    /// <summary>
    /// Builds a VP8 chunk with one token partition.
    /// </summary>
    private static byte[] LossyChunk(int width, int height, byte[] firstPartition, int zeros, byte[] tokens = null)
    {
        tokens ??= Array.Empty<byte>();
        int partitionLength = firstPartition.Length + zeros;
        byte[] payload = new byte[10 + partitionLength + tokens.Length];
        BinaryPrimitives.WriteInt32LittleEndian(payload, (partitionLength << 5) | (1 << 4));
        WebpConstants.Vp8HeaderMagicBytes.CopyTo(payload, 3);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(6), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(8), (ushort)height);
        firstPartition.CopyTo(payload, 10);
        tokens.CopyTo(payload, 10 + partitionLength);
        return Chunk("VP8 "u8, payload);
    }

    private static byte[] AlphaFile(int width, int height, byte[] alpha)
    {
        byte[] header = new byte[10];
        header[0] = 0x10; // alpha
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), width - 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(7), (ushort)(height - 1));
        return RiffFile(Chunk("VP8X"u8, header), Chunk("ALPH"u8, alpha), LossyChunk(width, height, LossyHeader(0, false), 0));
    }

    private static byte[] Chunk(ReadOnlySpan<byte> id, byte[] payload)
    {
        byte[] chunk = new byte[8 + payload.Length + (payload.Length & 1)];
        id.CopyTo(chunk);
        BinaryPrimitives.WriteInt32LittleEndian(chunk.AsSpan(4), payload.Length);
        payload.CopyTo(chunk, 8);
        return chunk;
    }

    private static byte[] RiffFile(params byte[][] chunks)
    {
        using var stream = new MemoryStream();
        stream.Write("RIFF"u8);
        stream.Write(BitConverter.GetBytes(4 + chunks.Sum(c => c.Length)));
        stream.Write("WEBP"u8);
        foreach (byte[] chunk in chunks)
        {
            stream.Write(chunk);
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Writes a VP8L bit stream.
    /// </summary>
    private sealed class LosslessWriter
    {
        private readonly Vp8LBitWriter writer = new(1024);

        public static LosslessWriter WithHeader(int width, int height, uint version = 0)
        {
            var writer = new LosslessWriter();
            writer.Bits(WebpConstants.Vp8LHeaderMagicByte, 8);
            writer.Bits((uint)width - 1, 14);
            writer.Bits((uint)height - 1, 14);
            writer.Bits(0, 1); // alpha hint
            writer.Bits(version, 3);
            return writer;
        }

        public void Bits(uint value, int count) => this.writer.PutBits(value, count);

        /// <summary>
        /// Writes a code with one symbol, which uses no bits, or two symbols.
        /// </summary>
        public void SimpleCode(uint symbol, uint? secondSymbol = null)
        {
            this.Bits(1, 1);
            this.Bits(secondSymbol.HasValue ? 1u : 0u, 1);
            this.Bits(1, 1);
            this.Bits(symbol, 8);
            if (secondSymbol.HasValue)
            {
                this.Bits(secondSymbol.Value, 8);
            }
        }

        /// <summary>
        /// Writes the codes of a group for a constant color.
        /// </summary>
        public void Group(uint color)
        {
            this.SimpleCode((color >> 8) & 0xFF);
            this.SimpleCode((color >> 16) & 0xFF);
            this.SimpleCode(color & 0xFF);
            this.SimpleCode(color >> 24);
            this.SimpleCode(0);
        }

        /// <summary>
        /// Writes an image without a color cache, with the same color for all pixels.
        /// </summary>
        public void ConstantImage(uint color, bool isLevel0 = true)
        {
            this.Bits(0, isLevel0 ? 3 : 1); // no transform, color cache or entropy image
            this.Group(color);
        }

        public void PredictorTransform(uint mode)
        {
            this.Bits(1, 1);
            this.Bits((uint)Vp8LTransformType.PredictorTransform, 2);
            this.Bits(0, 3); // tiles of 4 pixels
            this.ConstantImage(OpaqueBlack | (mode << 8), isLevel0: false);
        }

        public void SubtractGreenTransform()
        {
            this.Bits(1, 1);
            this.Bits((uint)Vp8LTransformType.SubtractGreen, 2);
        }

        /// <summary>
        /// Writes a palette in which each color is the previous one plus the given color.
        /// </summary>
        public void ColorIndexingTransform(int colors, uint color)
        {
            this.Bits(1, 1);
            this.Bits((uint)Vp8LTransformType.ColorIndexingTransform, 2);
            this.Bits((uint)colors - 1, 8);
            this.ConstantImage(color, isLevel0: false);
        }

        public void ColorCache(int bits)
        {
            this.Bits(bits > 0 ? 1u : 0u, 1);
            if (bits > 0)
            {
                this.Bits((uint)bits, 4);
            }
        }

        public void EntropyImage(int tileBits)
        {
            this.Bits(1, 1);
            this.Bits((uint)tileBits - 2, 3);
        }

        /// <summary>
        /// Writes an entropy image whose pixels alternate between the groups 0 and 1.
        /// </summary>
        public void AlternatingImage(int width, int height, int tileBits)
        {
            this.Bits(0, 1);
            this.SimpleCode(0, 1);
            for (int i = 0; i < 4; i++)
            {
                this.SimpleCode(0);
            }

            int count = LosslessUtils.SubSampleSize(width, tileBits) * LosslessUtils.SubSampleSize(height, tileBits);
            for (int i = 0; i < count; i++)
            {
                this.Bits((uint)i & 1, 1);
            }
        }

        /// <summary>
        /// Writes the codes of a group for backward references to the pixel on the left.
        /// </summary>
        public void BackwardReferenceGroup(int length, int colorCacheBits)
        {
            int alphabetSize = WebpConstants.NumLiteralCodes + WebpConstants.NumLengthCodes + (colorCacheBits > 0 ? 1 << colorCacheBits : 0);
            this.SingleSymbolCode(WebpConstants.NumLiteralCodes + length - 1, alphabetSize);
            this.SimpleCode(0);
            this.SimpleCode(0);
            this.SimpleCode(0);
            this.SimpleCode(1);
        }

        /// <summary>
        /// Writes a code with one symbol that does not fit in a simple code.
        /// </summary>
        public void SingleSymbolCode(int symbol, int alphabetSize)
        {
            // Code lengths 0 and 1, and the code for 11 to 138 zeros.
            this.Bits(0, 1);
            this.Bits(0, 4); // four code length code lengths: 17, 18, 0, 1
            this.Bits(0, 3);
            this.Bits(1, 3);
            this.Bits(2, 3);
            this.Bits(2, 3);
            this.Bits(0, 1); // the lengths go up to the end of the alphabet
            this.Zeros(symbol);
            this.Bits(0b11, 2);
            this.Zeros(alphabetSize - symbol - 1);
        }

        private void Zeros(int count)
        {
            while (count >= 11)
            {
                int run = Math.Min(count, 138);
                this.Bits(0, 1);
                this.Bits((uint)run - 11, 7);
                count -= run;
            }

            for (; count > 0; count--)
            {
                this.Bits(0b01, 2);
            }
        }

        public byte[] ToArray()
        {
            this.writer.Finish();
            return this.writer.Buffer.AsSpan(0, this.writer.NumBytes()).ToArray();
        }

        public byte[] ToFile() => RiffFile(Chunk("VP8L"u8, this.ToArray()));
    }

    /// <summary>
    /// The boolean entropy encoder of RFC 6386, section 7.3.
    /// </summary>
    private sealed class BooleanWriter
    {
        private readonly List<byte> output = new();
        private uint range = 255;
        private uint bottom;
        private int bitCount = 24;

        public void Bits(int value, int count)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                this.Bit((value >> i) & 1, 128);
            }
        }

        public void Bit(int value, int probability)
        {
            uint split = 1 + (((this.range - 1) * (uint)probability) >> 8);
            if (value != 0)
            {
                this.bottom += split;
                this.range -= split;
            }
            else
            {
                this.range = split;
            }

            while (this.range < 128)
            {
                this.range <<= 1;
                this.Shift();
            }
        }

        public byte[] ToArray()
        {
            for (int i = 0; i < 32; i++)
            {
                this.Shift();
            }

            return this.output.ToArray();
        }

        private void Shift()
        {
            if ((this.bottom & (1U << 31)) != 0)
            {
                int i = this.output.Count - 1;
                while (this.output[i] == 255)
                {
                    this.output[i--] = 0;
                }

                this.output[i]++;
            }

            this.bottom <<= 1;
            if (--this.bitCount == 0)
            {
                this.output.Add((byte)(this.bottom >> 24));
                this.bottom &= (1 << 24) - 1;
                this.bitCount = 8;
            }
        }
    }

    private sealed class SpanCountingMemoryAllocator : MemoryAllocator
    {
        public int SpanCount { get; private set; }

        public override IMemoryOwner<T> Allocate<T>(int length, AllocationOptions options = AllocationOptions.None)
            => new Buffer<T>(this, length);

        protected internal override int GetBufferCapacityInBytes() => int.MaxValue;

        private sealed class Buffer<T> : MemoryManager<T>
            where T : struct
        {
            private readonly SpanCountingMemoryAllocator allocator;
            private readonly T[] array;

            public Buffer(SpanCountingMemoryAllocator allocator, int length)
            {
                this.allocator = allocator;
                this.array = new T[length];
            }

            public override Span<T> GetSpan()
            {
                this.allocator.SpanCount++;
                return this.array;
            }

            public override MemoryHandle Pin(int elementIndex = 0) => this.array.AsMemory(elementIndex).Pin();

            public override void Unpin()
            {
            }

            protected override void Dispose(bool disposing)
            {
            }
        }
    }
}
