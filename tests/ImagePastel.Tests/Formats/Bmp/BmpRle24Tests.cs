// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Bmp;

[Trait("Format", "Bmp")]
public class BmpRle24Tests
{
    private static readonly Rgba32 A = new(3, 2, 1);

    private static readonly Rgba32 B = new(6, 5, 4);

    private static readonly Rgba32 C = new(9, 8, 7);

    private static readonly Rgba32 Black = new(0, 0, 0);

    // The ends are: none, end of line, end of bitmap, and both.
    [Theory]
    [InlineData("")]
    [InlineData("0000")]
    [InlineData("0001")]
    [InlineData("00000001")]
    public void Decode_EndOfLineAfterLastRow_1x1(string end)
    {
        using Image<Rgba32> image = Image.Load<Rgba32>(CreateBmp(1, 1, "01102030" + end));

        Assert.Equal(new Rgba32(48, 32, 16, 255), image[0, 0]);
    }

    // The rows are bottom up: A B, then C C.
    [Theory]
    [InlineData("01010203" + "01040506" + "0000" + "02070809" + "0000" + "0001")]
    [InlineData("01010203" + "01040506" + "0000" + "02070809" + "0000")]
    [InlineData("01010203" + "01040506" + "0000" + "02070809" + "0001")]
    [InlineData("01010203" + "01040506" + "02070809" + "0001")]
    public void Decode_EndOfLineAfterEachRow_2x2(string commands)
        => AssertPixels(commands, C, C, A, B);

    [Theory]
    [InlineData("01010203" + "00020001" + "01040506" + "0000" + "0001")] // One row on.
    [InlineData("01010203" + "0000" + "00020100" + "01040506" + "0000" + "0001")] // One pixel on.
    [InlineData("01010203" + "0000" + "00020100" + "01040506" + "0001")]
    public void Decode_SkippedPixels_2x2(string commands)
        => AssertPixels(commands, Black, B, A, Black);

    [Theory]
    [InlineData("02010203" + "0000")] // The data ends before the last row.
    [InlineData("02010203" + "0000" + "03040506")] // The run is longer than the row that remains.
    [InlineData("02010203" + "0000" + "00020003")] // The delta goes past the last row.
    public void Decode_DamagedData_ThrowsImageFormatException(string commands)
        => Assert.ThrowsAny<ImageFormatException>(() => Image.Load<Rgba32>(CreateBmp(2, 2, commands)));

    private static void AssertPixels(string commands, Rgba32 topLeft, Rgba32 topRight, Rgba32 bottomLeft, Rgba32 bottomRight)
    {
        using Image<Rgba32> image = Image.Load<Rgba32>(CreateBmp(2, 2, commands));

        Assert.Equal(topLeft, image[0, 0]);
        Assert.Equal(topRight, image[1, 0]);
        Assert.Equal(bottomLeft, image[0, 1]);
        Assert.Equal(bottomRight, image[1, 1]);
    }

    private static byte[] CreateBmp(byte width, byte height, string commands)
    {
        const int HeaderSize = 14 + 64;
        byte[] data = new byte[HeaderSize + (commands.Length / 2)];
        data[0] = (byte)'B';
        data[1] = (byte)'M';
        data[2] = (byte)data.Length;
        data[10] = HeaderSize;
        data[14] = 64; // The size of an OS/2 version 2 header.
        data[18] = width;
        data[22] = height;
        data[26] = 1;
        data[28] = 24;
        data[30] = 4; // RLE24.
        Convert.FromHexString(commands).CopyTo(data, HeaderSize);
        return data;
    }
}
