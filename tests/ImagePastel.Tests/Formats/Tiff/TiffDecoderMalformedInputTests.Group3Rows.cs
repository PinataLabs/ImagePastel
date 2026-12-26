// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <content>
/// Group 3 strips with fill bits, without EOLs, and with rows that are too long. The images are 16 pixels wide. In the expected rows 0 is white
/// and 1 is black.
/// </content>
public partial class TiffDecoderMalformedInputTests
{
    private const string WhiteRow = "0000000000000000";
    private const string BlackRow = "1111111111111111";
    private const string HalfBlackRow = "0000000011111111";

    private const string Eol = "000000000001";
    private const string SixEols = Eol + Eol + Eol + Eol + Eol + Eol;
    private const string Zeros20 = "00000000000000000000";
    private const string Zeros60 = Zeros20 + Zeros20 + Zeros20;

    // The codes of T.4 for the runs in these tests.
    private const string White0 = "00110101";
    private const string White4 = "1011";
    private const string White8 = "10011";
    private const string Black8 = "000101";
    private const string Black16 = "0000010111";
    private const string HalfBlackCodes = White8 + Black8;
    private const string EolRow = Eol + HalfBlackCodes;

    // A white row of 64 pixels.
    private const string White64Makeup = "11011";
    private const string EolRow64 = Eol + White64Makeup + White0;

    [Theory]
    [InlineData(EolRow + EolRow + EolRow + EolRow)]
    [InlineData("0000" + EolRow + "00000" + EolRow + "00000" + EolRow + "00000" + EolRow)] // Each EOL ends on a byte boundary.
    [InlineData(EolRow + "0000" + EolRow + "0000" + EolRow + "0000" + EolRow + "0000")]
    [InlineData(EolRow + Zeros20 + EolRow + Zeros20 + EolRow + Zeros20 + EolRow + Zeros20)]
    [InlineData(Zeros20 + EolRow + EolRow + EolRow + EolRow)]
    [InlineData(HalfBlackCodes + EolRow + EolRow + EolRow)]
    [InlineData(HalfBlackCodes + Zeros20 + EolRow + "0" + EolRow + Zeros60 + EolRow + SixEols)]
    [InlineData(HalfBlackCodes + HalfBlackCodes + HalfBlackCodes + HalfBlackCodes)]
    public void Decode_Group3FillBitsOrMissingEols_GivesTheRows(string bits)
        => AssertGroup3Rows(bits, HalfBlackRow, HalfBlackRow, HalfBlackRow, HalfBlackRow);

    [Theory]
    [InlineData(EolRow + EolRow + Zeros60)]
    [InlineData(EolRow + EolRow + "0000000000")] // Fewer 0 bits than an EOL has.
    [InlineData(EolRow + EolRow + Eol + Zeros60)]
    [InlineData(EolRow + EolRow + SixEols + Zeros60)]
    [InlineData(HalfBlackCodes + EolRow + SixEols)]
    [InlineData(HalfBlackCodes + HalfBlackCodes)]
    [InlineData(HalfBlackCodes + HalfBlackCodes + Zeros60)]
    public void Decode_Group3DataEndsAfterARow_LeavesTheMissingRowsWhite(string bits)
        => AssertGroup3Rows(bits, HalfBlackRow, HalfBlackRow, WhiteRow, WhiteRow);

    [Fact]
    public void Decode_Group3LastByteIsPaddedWithOnes_LeavesTheMissingRowsWhite()
    {
        const string blackRow = Eol + White0 + Black16;

        // The padding reads as a run of 7 white pixels.
        AssertGroup3Rows(blackRow + blackRow + "1111", BlackRow, BlackRow, WhiteRow, WhiteRow);
    }

    // The makeup codes add up to 2^32, so in 32 bits the first run has 8 pixels.
    [Theory]
    [InlineData(TiffCompression.Ccitt1D)]
    [InlineData(TiffCompression.CcittGroup3Fax)]
    public void Decode_RunLengthAbove32Bits_ThrowsInvalidImageContentException(TiffCompression compression)
    {
        // Two codes for 2560 white pixels have 24 bits.
        byte[] makeupCodes = Enumerable.Repeat(new byte[] { 0x01, 0xF0, 0x1F }, 838860).SelectMany(b => b).ToArray();
        byte[] strip = makeupCodes.Concat(ToGroup3Bytes("000000011111" + "010011001" + HalfBlackCodes, 1)).ToArray();
        TiffPage page = TiffPage.Create(16, 1, new ushort[] { 1 }, TiffPhotometricInterpretation.WhiteIsZero, false, 1, new[] { strip });
        page.Compression = compression;

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)));
    }

    [Theory]
    [InlineData(EolRow + Zeros20 + Eol + White4 + Zeros20 + Eol + White0 + Black16 + EolRow)]
    [InlineData(HalfBlackCodes + Eol + White4 + Zeros20 + Eol + White0 + Black16 + EolRow)]
    public void Decode_Group3RowEndsEarlyBeforeFillBits_StartsTheNextRowInItsPlace(string bits)
        => AssertGroup3Rows(bits, HalfBlackRow, WhiteRow, BlackRow, HalfBlackRow);

    // Without EOLs, one byte can hold several rows.
    [Fact]
    public void Decode_Group3NarrowRowsWithoutEols_GivesTheRows()
    {
        // White 2, then white 1 and black 1, and then both again.
        string bits = "0111" + "000111" + "010" + "0111" + "000111" + "010";

        Assert.Equal(new[] { "00", "01", "00", "01" }, DecodeGroup3(bits, 2, 4, 1, 0));
    }

    [Theory]
    [InlineData("00000000")]
    [InlineData("0000000000000000")]
    [InlineData(Zeros60 + Zeros60)]
    [InlineData(EolRow + Eol + White4 + Zeros60)] // The data ends inside a row.
    [InlineData(HalfBlackCodes + White8 + White8 + Black8)] // Without EOLs, a row that is too long has no end.
    public void Decode_Group3WithoutARowOrInsideOne_ThrowsInvalidImageContentException(string bits)
    {
        foreach (uint fillOrder in new uint[] { 1, 2 })
        {
            foreach (uint options in new uint[] { 0, 4 })
            {
                Assert.Throws<InvalidImageContentException>(() => DecodeGroup3(bits, 16, 4, fillOrder, options));
            }
        }
    }

    // The row that is too long is the first, the second or the last one.
    [Theory]
    [InlineData(HalfBlackCodes + White8)]
    [InlineData(HalfBlackCodes + White8 + Black8 + White8)]
    [InlineData(White8 + "000100")] // Black 9, so 1 pixel too long.
    [InlineData(White8 + "0000001111" + Black8)] // Black 72.
    [InlineData(HalfBlackCodes + "0000001" + "000000001" + "11111111")] // The bits after the row hold no codes.
    public void Decode_Group3RowTooLong_CutsTheRowAndKeepsTheOthers(string codes)
    {
        const string otherRow = Eol + White0 + Black16;

        AssertGroup3Rows(Eol + codes + White8 + otherRow + otherRow, HalfBlackRow, BlackRow, BlackRow);
        AssertGroup3Rows(otherRow + Eol + codes + White8 + Zeros20 + otherRow, BlackRow, HalfBlackRow, BlackRow);
        AssertGroup3Rows(otherRow + otherRow + Eol + codes, BlackRow, BlackRow, HalfBlackRow);
        AssertGroup3Rows(otherRow + otherRow + Eol + codes + SixEols, BlackRow, BlackRow, HalfBlackRow);
    }

    // The last code of a damaged row can take 0 bits of the EOL. Pillow gives these rows too.
    [Fact]
    public void Decode_Group3RowTooLongEndsInTheEol_StartsTheNextRowInItsPlace()
        => AssertGroup3Rows(EolRow + EolRow + "1000" + "000000001" + White0 + Black16 + EolRow, HalfBlackRow, HalfBlackRow, BlackRow, HalfBlackRow);

    [Theory]
    [InlineData(EolRow + EolRow + White8)]
    [InlineData(EolRow + EolRow + White8 + White8 + White8 + White8)]
    [InlineData(EolRow + EolRow + White8 + Zeros60)]
    [InlineData(EolRow + Eol + White8 + "00000000" + "11111111" + EolRow + EolRow)] // A code that does not exist.
    public void Decode_Group3DamagedRowWithoutAnEnd_ThrowsInvalidImageContentException(string bits)
    {
        foreach (uint fillOrder in new uint[] { 1, 2 })
        {
            Assert.Throws<InvalidImageContentException>(() => DecodeGroup3(bits, 16, 4, fillOrder, 0));
        }
    }

    [Fact]
    public void Decode_Group3StripsShareALongDamagedRow_ThrowsInvalidImageContentException()
        => AssertGroup3StripsReachTheReadLimit(EolRow64 + White8, "10", EolRow64);

    // The fill bits come before the first row, between the rows, after a makeup code, and after the last row.
    [Theory]
    [InlineData("", EolRow64 + EolRow64)]
    [InlineData(EolRow64, EolRow64)]
    [InlineData(Eol + White64Makeup, EolRow64)]
    [InlineData(EolRow64, "")]
    public void Decode_Group3StripsShareLongFill_ThrowsInvalidImageContentException(string before, string after)
        => AssertGroup3StripsReachTheReadLimit(before, "0", after);

    private static void AssertGroup3StripsReachTheReadLimit(string before, string repeated, string after)
    {
        const int stripCount = 50;
        string bits = before + string.Concat(Enumerable.Repeat(repeated, StripLimitPadding * 8 / repeated.Length)) + after;

        // A strip with the byte count of the one before is not decoded again.
        TiffPage page = TiffPage.Create(64, stripCount * 2, new ushort[] { 1 }, TiffPhotometricInterpretation.WhiteIsZero, false, 2, new[] { ToGroup3Bytes(bits, 1).Concat(new byte[stripCount]).ToArray() });
        page.Compression = TiffCompression.CcittGroup3Fax;
        page.RepeatStrip(stripCount);
        for (int i = 0; i < stripCount; i++)
        {
            page.StripByteCounts[i] -= (uint)i;
        }

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)));

        Assert.StartsWith("The TIFF strips hold more than ", ex.Message);
    }

    private static void AssertGroup3Rows(string bits, params string[] expected)
    {
        foreach (uint fillOrder in new uint[] { 1, 2 })
        {
            foreach (uint options in new uint[] { 0, 4 })
            {
                Assert.Equal(expected, DecodeGroup3(bits, 16, expected.Length, fillOrder, options));
            }
        }
    }

    private static string[] DecodeGroup3(string bits, int width, int height, uint fillOrder, uint options)
    {
        TiffPage page = TiffPage.Create(width, height, new ushort[] { 1 }, TiffPhotometricInterpretation.WhiteIsZero, false, (uint)height, new[] { ToGroup3Bytes(bits, fillOrder) });
        page.Compression = TiffCompression.CcittGroup3Fax;
        page.ExtraEntries.Add((ExifTagValue.FillOrder, ExifDataType.Short, new[] { fillOrder }));
        page.ExtraEntries.Add((ExifTagValue.T4Options, ExifDataType.Long, new[] { options }));

        using Image<L8> image = Decode<L8>(BuildTiff(page));
        return FramePixels(image.Frames.RootFrame).Chunk(width).Select(row => string.Concat(row.Select(p => p == 0 ? '1' : '0'))).ToArray();
    }

    private static byte[] ToGroup3Bytes(string bits, uint fillOrder)
        => bits.PadRight((bits.Length + 7) / 8 * 8, '0')
            .Chunk(8)
            .Select(b => Convert.ToByte(new string(fillOrder == 2 ? b.Reverse().ToArray() : b), 2))
            .ToArray();
}
