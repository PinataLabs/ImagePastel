// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Compressors;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.IO;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff.Compression;

[Trait("Format", "Tiff")]
public class LzwTiffCompressionTests
{
    [Theory]
    [InlineData(new byte[] { 1, 2, 42, 42, 42, 42, 42, 42, 42, 42, 42, 42, 3, 4 }, new byte[] { 128, 0, 64, 66, 168, 36, 22, 12, 3, 2, 64, 64, 0, 0 })] // Repeated bytes

    public void Compress_Works(byte[] inputData, byte[] expectedCompressedData)
    {
        var compressedData = new byte[expectedCompressedData.Length];
        Stream streamData = CreateCompressedStream(inputData);
        _ = streamData.Read(compressedData, 0, expectedCompressedData.Length);

        Assert.Equal(expectedCompressedData, compressedData);
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 42 })] // One byte
    [InlineData(new byte[] { 10, 9, 8, 7, 6, 5, 4, 3, 2, 1 })]
    [InlineData(new byte[] { 42, 16, 128, 53, 96, 218, 7, 64, 3, 4, 97 })] // Random bytes
    [InlineData(new byte[] { 1, 2, 42, 42, 42, 42, 42, 42, 42, 42, 42, 42, 3, 4 })] // Repeated bytes
    [InlineData(new byte[] { 1, 2, 42, 53, 42, 53, 42, 53, 42, 53, 42, 53, 3, 4 })] // Repeated sequence

    public void Compress_Decompress_Roundtrip_Works(byte[] data)
    {
        using BufferedReadStream stream = CreateCompressedStream(data);
        var buffer = new byte[data.Length];

        using var decompressor = new LzwTiffCompression(Configuration.Default.MemoryAllocator, 10, 8, 8, 1, TiffPredictor.None, false);
        decompressor.Decompress(stream, 0, (uint)stream.Length, 1, buffer);

        Assert.Equal(data, buffer);
    }

    // The number of data codes is one before, at and one after each change of the code width, and the reset of the full table.
    [Theory]
    [InlineData(253, 9)]
    [InlineData(254, 10)]
    [InlineData(255, 10)]
    [InlineData(765, 10)]
    [InlineData(766, 11)]
    [InlineData(767, 11)]
    [InlineData(1789, 11)]
    [InlineData(1790, 12)]
    [InlineData(1791, 12)]
    [InlineData(3837, 12)]
    [InlineData(3838, 9)]
    [InlineData(3839, 9)]
    public void Compress_DataEndsNearCodeWidthChange_WritesEndMarkerThatTheDecoderFinds(int codes, int endMarkerWidth)
    {
        byte[] data = LzwTestStrip.CreateData(codes);
        byte[] expected = LzwTestStrip.Write(data, endMarkerWidth);
        using BufferedReadStream stream = CreateCompressedStream(data);
        byte[] compressed = new byte[stream.Length];
        _ = stream.Read(compressed, 0, compressed.Length);

        Assert.Equal(expected, compressed.Take(expected.Length));

        // The buffer has room for more than the data, so the decoder does not stop before the end marker.
        byte[] buffer = new byte[data.Length + 100];
        using var decompressor = new LzwTiffCompression(Configuration.Default.MemoryAllocator, 10, 8, 8, 1, TiffPredictor.None, false);
        decompressor.Decompress(stream, 0, (uint)stream.Length, 1, buffer);

        Assert.Equal(data.Length, decompressor.DecompressedByteCount);
        Assert.Equal(data, buffer.Take(data.Length));
    }

    private static BufferedReadStream CreateCompressedStream(byte[] inputData)
    {
        Stream compressedStream = new MemoryStream();

        using (var encoder = new TiffLzwEncoder(Configuration.Default.MemoryAllocator))
        {
            encoder.Encode(inputData, compressedStream);
        }

        compressedStream.Seek(0, SeekOrigin.Begin);

        return new BufferedReadStream(Configuration.Default, compressedStream);
    }
}
