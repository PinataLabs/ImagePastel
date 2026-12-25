// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Compression;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.IO;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff.Compression;

[Trait("Format", "Tiff")]
public class FaxExcessByteCountTests
{
    // Codes for runs of no pixels fill all bytes but the last, which holds the codes of the row: white 3 and black 5.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 100)]
    [InlineData(true, 0)]
    [InlineData(true, 100)]
    public void Decompress_RowInTheLastByte_CountsTheCodesWithoutPixelsBeforeIt(bool group3, int trailingBytes)
    {
        string emptyRuns = string.Concat(Enumerable.Repeat("00110101" + "0000110111", group3 ? 4002 : 4000));
        string bits = (group3 ? "000000000001" : string.Empty) + emptyRuns + "1000" + "0011";
        byte[] strip = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
        Assert.Equal(0, bits.Length % 8);
        using BufferedReadStream stream = new(Configuration.Default, new MemoryStream(strip.Concat(new byte[trailingBytes]).ToArray()));
        using TiffBaseDecompressor decompressor = group3
            ? new T4TiffCompression(Configuration.Default.MemoryAllocator, TiffFillOrder.MostSignificantBitFirst, 8, 1, FaxCompressionOptions.None)
            : new ModifiedHuffmanTiffCompression(Configuration.Default.MemoryAllocator, TiffFillOrder.MostSignificantBitFirst, 8, 1);
        byte[] row = new byte[1];

        decompressor.Decompress(stream, 0, (ulong)stream.Length, 1, row);

        Assert.Equal(0b00011111, row[0]);

        // Each row has 4 bytes free.
        Assert.Equal(strip.Length - 1 - 4, decompressor.ExcessByteCount);
    }
}
