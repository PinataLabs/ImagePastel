// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using PinataLabs.ImagePastel.Compression.Zlib;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.IO;

using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff.Compression;

[Trait("Format", "Tiff")]
public class DeflateTiffCompressionTests
{
    /// <summary>
    /// Two blocks with tables for the end of the block only, and no data.
    /// </summary>
    private static readonly byte[] TwoTables = { 0x04, 0xC0, 0x81, 0x08, 0x00, 0x00, 0x00, 0x00, 0x20, 0x7F, 0xEB, 0x47, 0x00, 0x1C, 0x88, 0x00, 0x00, 0x00, 0x00, 0x00, 0xF2, 0xB7, 0x7E };

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 42 })] // One byte
    [InlineData(new byte[] { 42, 16, 128, 53, 96, 218, 7, 64, 3, 4, 97 })] // Random bytes
    [InlineData(new byte[] { 1, 2, 42, 42, 42, 42, 42, 42, 42, 42, 42, 42, 3, 4 })] // Repeated bytes
    [InlineData(new byte[] { 1, 2, 42, 53, 42, 53, 42, 53, 42, 53, 42, 53, 3, 4 })] // Repeated sequence
    public void Compress_Decompress_Roundtrip_Works(byte[] data)
    {
        using (BufferedReadStream stream = CreateCompressedStream(data))
        {
            var buffer = new byte[data.Length];

            using var decompressor = new DeflateTiffCompression(Configuration.Default.MemoryAllocator, 10, 8, 8, 1, TiffPredictor.None, false);

            decompressor.Decompress(stream, 0, (uint)stream.Length, 1, buffer);

            Assert.Equal(data, buffer);
        }
    }

    // Every byte of the data before the tables gives a row byte, and the tables start at the bit after it. The count is
    // right only if all the codes of the data are followed.
    [Theory]
    [InlineData(CompressionLevel.NoCompression, 256)]
    [InlineData(CompressionLevel.Fastest, 256)]
    [InlineData(CompressionLevel.Fastest, 20)]
    [InlineData(CompressionLevel.Optimal, 256)]
    [InlineData(CompressionLevel.Optimal, 20)]
    [InlineData(CompressionLevel.Optimal, 2)]
    [InlineData(CompressionLevel.Optimal, 1)]
    public void Decompress_TablesAfterData_CountsTheTables(CompressionLevel level, int valueCount)
    {
        const int length = 200_000;
        const int tableCount = 10_000;
        Random random = new(1);
        byte[] data = new byte[length];
        for (int i = 0; i < length; i++)
        {
            // Values that are not equally likely have codes of many lengths, and copies have distances of all sizes.
            int copy = random.Next(length);
            data[i] = random.Next(300) == 0 && copy < i ? data[copy] : (byte)(random.Next(valueCount) * random.Next(valueCount) / valueCount);
            if (random.Next(500) == 0 && i > 40_000 && i < length - 300)
            {
                data.AsSpan(i - random.Next(300, 32_000), random.Next(3, 300)).CopyTo(data.AsSpan(i));
                i += 300;
            }
        }

        using MemoryStream compressed = new();
        compressed.Write(new byte[] { 0x78, 0x01 });
        using (DeflateStream deflate = new(compressed, level, true))
        {
            deflate.Write(data);

            // The blocks after a flush start at a whole byte.
            deflate.Flush();
        }

        // Closing the stream wrote a last block. It is after the flush, which ends with the size of an empty stored block.
        byte[] strip = compressed.ToArray();
        int end = strip.AsSpan().LastIndexOf(new byte[] { 0, 0, 0xFF, 0xFF }) + 4;
        if (level == CompressionLevel.NoCompression)
        {
            // The flush writes no block, so this is the last one. Clear the bit that says so.
            strip[end - 5] = 0;
        }

        strip = strip.Take(end)
            .Concat(Enumerable.Repeat(TwoTables, tableCount / 2).SelectMany(b => b))
            .Concat(new byte[] { 1, 1, 0, 0xFE, 0xFF, 42 })
            .ToArray();
        using MemoryStream memoryStream = new(strip);
        using BufferedReadStream stream = new(Configuration.Default, memoryStream);
        using DeflateTiffCompression decompressor = new(Configuration.Default.MemoryAllocator, length + 1, 8, 8, 1, TiffPredictor.None, false) { MeasureExactly = true };
        byte[] buffer = new byte[length + 1];

        decompressor.Decompress(stream, 0, (uint)strip.Length, 1, buffer);

        Assert.Equal(data.Append((byte)42), buffer);

        // An eighth of the rows is free. The data has a few tables of its own, and codes without tables.
        long tableBytes = tableCount * TwoTables.Length / 2;
        Assert.InRange(decompressor.ExcessByteCount, tableBytes - (length / 8) - 10_000, tableBytes);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(100_000)]
    public void Decompress_Noise_CountsNothing(int length)
    {
        byte[] data = new byte[length];
        new Random(1).NextBytes(data);
        using BufferedReadStream stream = CreateCompressedStream(data);
        using DeflateTiffCompression decompressor = new(Configuration.Default.MemoryAllocator, length, 8, 8, 1, TiffPredictor.None, false) { MeasureExactly = true };
        byte[] buffer = new byte[length];

        decompressor.Decompress(stream, 0, (uint)stream.Length, 1, buffer);

        Assert.Equal(data, buffer);
        Assert.Equal(0, decompressor.ExcessByteCount);
    }

    // A fixed block with the sample 0 and an empty stored block, then blocks that hold tables only. The inflater follows
    // the blocks in what it has read, though the rows are full.
    [Fact]
    public void Decompress_TablesAfterTheRows_CountsTheTables()
    {
        byte[] strip = new byte[] { 0x78, 0x01, 0x62, 0x00, 0x00, 0x00, 0x00, 0xFF, 0xFF }.Concat(Enumerable.Repeat(TwoTables, 1000).SelectMany(b => b)).ToArray();
        using MemoryStream memoryStream = new(strip);
        using BufferedReadStream stream = new(Configuration.Default, memoryStream);
        using DeflateTiffCompression decompressor = new(Configuration.Default.MemoryAllocator, 1, 8, 8, 1, TiffPredictor.None, false) { MeasureExactly = true };
        byte[] buffer = { 1 };

        decompressor.Decompress(stream, 0, (uint)strip.Length, 1, buffer);

        Assert.Equal(0, buffer[0]);

        // The inflater reads 8 KB at a time.
        Assert.InRange(decompressor.ExcessByteCount, 8000, 8192);
    }

    private static BufferedReadStream CreateCompressedStream(byte[] data)
    {
        Stream compressedStream = new MemoryStream();

        using (Stream uncompressedStream = new MemoryStream(data),
                      deflateStream = new ZlibDeflateStream(Configuration.Default.MemoryAllocator, compressedStream, DeflateCompressionLevel.Level6))
        {
            uncompressedStream.CopyTo(deflateStream);
        }

        compressedStream.Seek(0, SeekOrigin.Begin);
        return new BufferedReadStream(Configuration.Default, compressedStream);
    }
}
