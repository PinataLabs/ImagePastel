// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// Tests for Huffman tables whose shortest code is longer than the lookup table of the decoder covers (#422).
/// </summary>
[Trait("Format", "Jpg")]
public class JpegLongHuffmanCodesTests
{
    // Flat blocks at the start, whose codes are all zero bits.
    private const int FlatBlocks = 12;
    private const int Blocks = FlatBlocks + 4;

    // The difference of the DC coefficient of each block that is not flat.
    private const int DcDifference = 63;

    // The pixels of djpeg for the first row of the last four blocks.
    private static readonly byte[] ExpectedRow =
    {
        202, 200, 197, 193, 189, 185, 182, 180,
        134, 133, 131, 129, 127, 125, 123, 122,
        202, 200, 197, 193, 189, 185, 182, 180,
        134, 133, 131, 129, 127, 125, 123, 122,
    };

    // The code lengths of the symbols of each table, shortest first. The first code of a table is all zero bits.
    public static TheoryData<bool, int[]> CodeLengths { get; } = CreateCodeLengths();

    [Theory]
    [MemberData(nameof(CodeLengths))]
    public void Decode_ShortestCodeIsLong_GivesPixelsOfDjpeg(bool progressive, int[] lengths)
    {
        using var image = Image.Load<L8>(BuildJpeg(progressive, lengths));

        Assert.Equal(new Size(Blocks * 8, 8), image.Size());
        for (int x = 0; x < image.Width; x++)
        {
            int expected = x < FlatBlocks * 8 ? 128 : ExpectedRow[x - (FlatBlocks * 8)];
            Assert.InRange(image[x, 0].PackedValue, expected - 1, expected + 1);
        }
    }

    [Theory]
    [InlineData(false, 0x00)]
    [InlineData(false, 0xFE)]
    [InlineData(true, 0x00)]
    [InlineData(true, 0xFE)]
    public void Decode_BitsMatchNoCode_Ends(bool progressive, byte data)
    {
        // The DHT segments define tables without codes, so that no bits match.
        byte[] jpeg = BuildJpeg(progressive, Array.Empty<int>(), Enumerable.Repeat(data, 100).ToArray());

        using var image = Image.Load<L8>(jpeg);

        Assert.Equal(new Size(Blocks * 8, 8), image.Size());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_NoTableDefined_Ends(bool progressive)
    {
        byte[] jpeg = BuildJpeg(progressive, null, new byte[100]);

        Exception exception = Record.Exception(() => Image.Load<L8>(jpeg).Dispose());

        Assert.True(exception is null or InvalidImageContentException, exception?.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_CutOrDamaged_ThrowsOnlyInvalidImageContentException(bool progressive)
    {
        byte[] jpeg = BuildJpeg(progressive, new[] { 10, 12, 16 });

        // The changes start after the frame header, so that a changed byte does not give another format or a huge frame.
        int start = Array.IndexOf(jpeg, (byte)0xC4);
        for (int i = start; i < jpeg.Length; i++)
        {
            AssertDecodesOrIsInvalid(jpeg[..i], i);
            foreach (byte value in new byte[] { 0x00, 0x0F, 0xFF })
            {
                byte[] damaged = (byte[])jpeg.Clone();
                damaged[i] = value;
                AssertDecodesOrIsInvalid(damaged, i);
            }
        }
    }

    private static void AssertDecodesOrIsInvalid(byte[] jpeg, int position)
    {
        Exception exception = Record.Exception(() => Image.Load<L8>(jpeg).Dispose());
        Assert.True(exception is null or InvalidImageContentException, $"Byte {position}: {exception}");
    }

    private static TheoryData<bool, int[]> CreateCodeLengths()
    {
        var data = new TheoryData<bool, int[]>();
        foreach (bool progressive in new[] { false, true })
        {
            for (int length = 8; length <= 16; length++)
            {
                data.Add(progressive, new[] { length, length, length });
            }

            data.Add(progressive, new[] { 9, 13, 16 });
            data.Add(progressive, new[] { 10, 12, 16 });
            data.Add(progressive, new[] { 11, 11, 14 });
            data.Add(progressive, new[] { 15, 16, 16 });
        }

        return data;
    }

    /// <summary>
    /// Writes a gray image of one row of blocks. The DC coefficient of the last four blocks is 63, 0, 63 and 0, and
    /// their first AC coefficient is 2, 1, 2 and 1.
    /// </summary>
    /// <param name="progressive">Whether to write a progressive frame, with a refinement scan of the AC coefficients.</param>
    /// <param name="lengths">The code lengths of three symbols, none for tables without codes, or null for no tables.</param>
    /// <param name="scanData">The data of each scan, or null to encode the image.</param>
    private static byte[] BuildJpeg(bool progressive, int[] lengths, byte[] scanData = null)
    {
        var jpeg = new List<byte> { 0xFF, JpegConstants.Markers.SOI };
        AddSegment(jpeg, JpegConstants.Markers.DQT, new byte[] { 0, 8 }.Concat(Enumerable.Repeat((byte)32, 63)).ToArray());
        AddSegment(
            jpeg,
            progressive ? JpegConstants.Markers.SOF2 : JpegConstants.Markers.SOF0,
            new byte[] { 8, 0, 8, 0, Blocks * 8, 1, 1, 0x11, 0 });

        // The symbols of the DC table are the bits of the difference. Those of the AC tables are 0 for the end of the
        // block, and the bits of the coefficient.
        string[] codes = GetCodes(lengths);
        AddTable(jpeg, 0x00, lengths, 0, 6, 7);
        AddTable(jpeg, 0x10, lengths, 0, 1, 2);

        var dc = new StringBuilder();
        var ac = new StringBuilder();
        var refinedAC = new StringBuilder();
        var sequential = new StringBuilder();
        for (int i = 0; scanData is null && i < Blocks; i++)
        {
            bool flat = i < FlatBlocks;
            bool odd = (i & 1) != 0;
            string dcBits = codes[flat ? 0 : 1] + (flat ? string.Empty : Bits(odd ? 0 : DcDifference, 6));
            string acBits = flat ? string.Empty : odd ? codes[1] + "1" : codes[2] + "10";

            sequential.Append(dcBits).Append(acBits).Append(codes[0]);
            dc.Append(dcBits);

            // The first scan has the coefficient without its low bit. The second scan starts a coefficient of 1, and
            // adds the low bit of a coefficient of 2 after the end of the block.
            ac.Append(flat || odd ? string.Empty : codes[1] + "1").Append(codes[0]);
            refinedAC.Append(flat ? codes[0] : odd ? codes[1] + "1" + codes[0] : codes[0] + "0");
        }

        if (progressive)
        {
            AddScan(jpeg, 0, 0, 0x00, scanData ?? Pack(dc.ToString()));
            AddScan(jpeg, 1, 63, 0x01, scanData ?? Pack(ac.ToString()));
            AddScan(jpeg, 1, 63, 0x10, scanData ?? Pack(refinedAC.ToString()));
        }
        else
        {
            AddScan(jpeg, 0, 63, 0x00, scanData ?? Pack(sequential.ToString()));
        }

        jpeg.AddRange(new byte[] { 0xFF, JpegConstants.Markers.EOI });
        return jpeg.ToArray();
    }

    private static string[] GetCodes(int[] lengths)
    {
        var codes = new List<string>();
        int code = 0;
        for (int i = 0; i < lengths?.Length; i++)
        {
            code <<= i == 0 ? 0 : lengths[i] - lengths[i - 1];
            codes.Add(Bits(code++, lengths[i]));
        }

        return codes.ToArray();
    }

    private static string Bits(int value, int count) => Convert.ToString(value, 2).PadLeft(count, '0');

    private static byte[] Pack(string bits)
    {
        bits = bits.PadRight((bits.Length + 7) / 8 * 8, '1');
        var data = new List<byte>();
        for (int i = 0; i < bits.Length; i += 8)
        {
            data.Add(Convert.ToByte(bits.Substring(i, 8), 2));
            if (data[^1] == 0xFF)
            {
                data.Add(0);
            }
        }

        return data.ToArray();
    }

    private static void AddTable(List<byte> jpeg, byte classAndId, int[] lengths, params byte[] symbols)
    {
        if (lengths is null)
        {
            return;
        }

        byte[] counts = Enumerable.Range(1, 16).Select(length => (byte)lengths.Count(x => x == length)).ToArray();
        AddSegment(jpeg, JpegConstants.Markers.DHT, new[] { classAndId }.Concat(counts).Concat(symbols.Take(lengths.Length)).ToArray());
    }

    private static void AddScan(List<byte> jpeg, byte start, byte end, byte approximation, byte[] data)
    {
        AddSegment(jpeg, JpegConstants.Markers.SOS, new byte[] { 1, 1, 0x00, start, end, approximation });
        jpeg.AddRange(data);
    }

    private static void AddSegment(List<byte> jpeg, byte marker, byte[] content)
    {
        int length = content.Length + 2;
        jpeg.AddRange(new byte[] { 0xFF, marker, (byte)(length >> 8), (byte)length });
        jpeg.AddRange(content);
    }
}
