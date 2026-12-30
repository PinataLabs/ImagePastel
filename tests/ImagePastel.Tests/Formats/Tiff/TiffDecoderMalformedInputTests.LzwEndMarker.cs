// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Compression;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

public partial class TiffDecoderMalformedInputTests
{
    // Earlier versions of the encoder wrote the end marker one bit too narrow when the last data code widens the codes (#620).
    [Theory]
    [InlineData(254, 9)]
    [InlineData(766, 10)]
    [InlineData(1790, 11)]
    public void Decode_LzwLastStripWithTooNarrowEndMarker_DecodesAllRows(int width, int endMarkerWidth)
    {
        byte[] rows = LzwTestStrip.CreateData(width * 2);
        byte[] lastRow = LzwTestStrip.CreateData(width);
        byte[] tiff = CreateLzwTiffWithShortLastStrip(width, LzwTestStrip.Write(rows, 12), LzwTestStrip.Write(lastRow, endMarkerWidth));

        using Image<L8> image = Decode<L8>(tiff);

        for (int x = 0; x < width; x++)
        {
            Assert.Equal(rows[x], image[x, 0].PackedValue);
            Assert.Equal(rows[width + x], image[x, 1].PackedValue);
            Assert.Equal(lastRow[x], image[x, 2].PackedValue);
        }
    }

    [Fact]
    public void Decode_LzwLastStripWithDamagedRow_ThrowsInvalidImageContentException()
    {
        const int width = 254;
        byte[] lastStrip = LzwTestStrip.Write(LzwTestStrip.CreateData(width), 9);
        lastStrip.AsSpan(140, 10).Fill(0xFF);
        byte[] tiff = CreateLzwTiffWithShortLastStrip(width, LzwTestStrip.Write(LzwTestStrip.CreateData(width * 2), 10), lastStrip);

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(tiff));
    }

    private static byte[] CreateLzwTiffWithShortLastStrip(int width, byte[] firstStrip, byte[] lastStrip)
    {
        TiffPage page = TiffPage.Create(width, 3, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 2, new[] { firstStrip, lastStrip });
        page.Compression = TiffCompression.Lzw;

        // The decoder also stops at the end of the file, so the last strip must not be there.
        return BuildTiff(page).Concat(new byte[16]).ToArray();
    }
}
