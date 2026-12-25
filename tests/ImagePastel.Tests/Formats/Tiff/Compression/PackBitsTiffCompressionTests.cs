// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Compressors;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;

using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff.Compression;

[Trait("Format", "Tiff")]
public class PackBitsTiffCompressionTests
{
    [Theory]
    [InlineData(new byte[] { }, new byte[] { })]
    [InlineData(new byte[] { 0x00, 0x2A }, new byte[] { 0x2A })] // Read one byte
    [InlineData(new byte[] { 0x01, 0x15, 0x32 }, new byte[] { 0x15, 0x32 })] // Read two bytes
    [InlineData(new byte[] { 0xFF, 0x2A }, new byte[] { 0x2A, 0x2A })] // Repeat two bytes
    [InlineData(new byte[] { 0xFE, 0x2A }, new byte[] { 0x2A, 0x2A, 0x2A })] // Repeat three bytes
    [InlineData(new byte[] { 0x80 }, new byte[] { })] // Read a 'No operation' byte
    [InlineData(new byte[] { 0x01, 0x15, 0x32, 0x80, 0xFF, 0xA2 }, new byte[] { 0x15, 0x32, 0xA2, 0xA2 })] // Read two bytes, nop, repeat two bytes
    [InlineData(new byte[] { 0xFE, 0xAA, 0x02, 0x80, 0x00, 0x2A, 0xFD, 0xAA, 0x03, 0x80, 0x00, 0x2A, 0x22, 0xF7, 0xAA }, new byte[] { 0xAA, 0xAA, 0xAA, 0x80, 0x00, 0x2A, 0xAA, 0xAA, 0xAA, 0xAA, 0x80, 0x00, 0x2A, 0x22, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA })] // Apple PackBits sample
    public void Decompress_ReadsData(byte[] inputData, byte[] expectedResult)
    {
        using var memoryStream = new MemoryStream(inputData);
        using var stream = new BufferedReadStream(Configuration.Default, memoryStream);
        byte[] buffer = new byte[expectedResult.Length];

        using var decompressor = new PackBitsTiffCompression(MemoryAllocator.Create(), default, default);
        decompressor.Decompress(stream, 0, (uint)inputData.Length, 1, buffer);

        Assert.Equal(expectedResult, buffer);
    }

    // The strip is read a part at a time, and the length of the padding puts each code at every place in a part. The
    // decoder once read the whole strip, and could not fail here.
    [Fact]
    public void Decompress_NoOperationBytesBetweenCodes_ReadsAllData()
    {
        byte[] literal = Enumerable.Range(1, 128).Select(i => (byte)i).ToArray();
        using var decompressor = new PackBitsTiffCompression(MemoryAllocator.Create(), default, default);
        for (int padding = 3800; padding < 4300; padding++)
        {
            byte[] inputData = new byte[] { 0xFF, 0x2A }
                .Concat(Enumerable.Repeat((byte)0x80, padding))
                .Append((byte)127).Concat(literal)
                .Concat(Enumerable.Repeat((byte)0x80, padding))
                .Append((byte)127).Concat(literal)
                .ToArray();
            using var memoryStream = new MemoryStream(inputData);
            using var stream = new BufferedReadStream(Configuration.Default, memoryStream);
            byte[] buffer = new byte[2 + 256];

            decompressor.Decompress(stream, 0, (uint)inputData.Length, 1, buffer);

            Assert.Equal(new byte[] { 0x2A, 0x2A }.Concat(literal).Concat(literal), buffer);
        }
    }

    [Theory]
    [InlineData(new byte[] { 0xAA, 0xAA, 0xAA, 0x80, 0x00, 0x2A, 0xAA, 0xAA, 0xAA, 0xAA, 0x80, 0x00, 0x2A, 0x22, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA }, new byte[] { 0xFE, 0xAA, 0x02, 0x80, 0x00, 0x2A, 0xFD, 0xAA, 0x03, 0x80, 0x00, 0x2A, 0x22, 0xF7, 0xAA })] // Apple PackBits sample
    public void Compress_Works(byte[] inputData, byte[] expectedResult)
    {
        // arrange
        Span<byte> input = inputData.AsSpan();
        byte[] compressed = new byte[expectedResult.Length];

        // act
        PackBitsWriter.PackBits(input, compressed);

        // assert
        Assert.Equal(expectedResult, compressed);
    }
}
