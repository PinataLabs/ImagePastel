// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Decodes hand-built Group 4 strips with fewer rows than the file declares, and Group 3 rows with too few or too many
/// pixels. The images are 16 pixels wide. In the expected rows 0 is a pixel of a white run and 1 a pixel of a black run.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderFaxShortStripTests
{
    private const int Width = 16;
    private const string White = "0000000000000000";
    private const string Black = "1111111111111111";
    private const string HalfBlack = "0000000011111111";

    private const string EndOfLine = "000000000001";
    private const string EndOfFacsimileBlock = EndOfLine + EndOfLine;

    // The codes of T.4 for the runs in these tests.
    private const string White0 = "00110101";
    private const string White2 = "0111";
    private const string White4 = "1011";
    private const string White8 = "10011";
    private const string Black2 = "11";
    private const string Black4 = "011";
    private const string Black6 = "0010";
    private const string Black8 = "000101";
    private const string Black12 = "0000111";
    private const string Black16 = "0000010111";

    // Group 4: horizontal codes for a row of HalfBlack and one of Black, and vertical codes that repeat either.
    private const string Group4HalfBlack = "001" + White8 + Black8;
    private const string Group4Black = "001" + White0 + Black16;
    private const string Group4SameRow = "11";
    private const string Group4TwoRows = Group4HalfBlack + Group4Black;

    // Group 3: a row of HalfBlack.
    private const string Group3Row = EndOfLine + White8 + Black8;

    // The two rows take 35 bits.
    [Theory]
    [InlineData(EndOfFacsimileBlock)]
    [InlineData(EndOfFacsimileBlock + "0000000000000000")]
    [InlineData(EndOfFacsimileBlock + "1111111111111111")] // TIFF 6.0 says to ignore what follows EOFB.
    [InlineData(EndOfLine)]
    [InlineData("")]
    [InlineData("00000000")]
    [InlineData("0000000000000000000000000000000000000000")]
    public void Decode_Group4DataEndsAfterARow_LeavesTheMissingRowsWhite(string suffix)
        => AssertRows(TiffCompression.CcittGroup4Fax, new[] { Group4TwoRows + suffix }, 5, HalfBlack, Black, White, White, White);

    [Theory]
    [InlineData("")]
    [InlineData(EndOfFacsimileBlock)]
    public void Decode_Group4RowEndsOnAByteBoundary_LeavesTheMissingRowsWhite(string suffix)
        => AssertRows(TiffCompression.CcittGroup4Fax, new[] { Group4HalfBlack + Group4SameRow + suffix }, 4, HalfBlack, HalfBlack, White, White);

    [Fact]
    public void Decode_Group4OnlyEndOfFacsimileBlock_GivesWhiteRows()
        => AssertRows(TiffCompression.CcittGroup4Fax, new[] { EndOfFacsimileBlock }, 2, White, White);

    [Theory]
    [InlineData(EndOfFacsimileBlock)]
    [InlineData("")]
    public void Decode_Group4StripsWithMissingRows_StartsEachStripAtItsRow(string suffix)
        => AssertRows(TiffCompression.CcittGroup4Fax, new[] { Group4TwoRows + suffix, Group4Black + suffix }, 3, HalfBlack, Black, White, Black, White, White);

    [Theory]
    [InlineData("")] // No data.
    [InlineData("00000000000000000000000000000000")] // No row, and no EOFB.
    [InlineData(Group4TwoRows + "001" + White4 + Black4)] // The data ends inside a row.
    [InlineData(Group4TwoRows + "001" + White4)] // The data ends inside a code.
    [InlineData(Group4TwoRows + "001" + White4 + Black4 + EndOfFacsimileBlock)] // EOFB inside a row.
    [InlineData(Group4TwoRows + "0000001111")] // An extension code.
    [InlineData(Group4TwoRows + "00000000001" + "0000000000000")] // One 0 bit less than an EOL.
    public void Decode_Group4DamagedRow_ThrowsInvalidImageContentException(string bits)
    {
        foreach (byte[] tiff in CreateTiffs(TiffCompression.CcittGroup4Fax, new[] { bits }, 5))
        {
            Assert.Throws<InvalidImageContentException>(() => Image.Load<L8>(tiff).Dispose());
        }
    }

    [Theory]
    [InlineData(White4, "0000000000000000")]
    [InlineData(White4 + Black2, "0000110000000000")]
    [InlineData(White4 + Black6, "0000111111000000")]
    [InlineData(White0, "0000000000000000")]
    [InlineData("", "0000000000000000")]
    public void Decode_Group3RowEndsEarly_StartsTheNextRowInItsPlace(string codes, string expected)
        => AssertRows(TiffCompression.CcittGroup3Fax, new[] { Group3Row + EndOfLine + codes + Group3Row + Group3Row }, 4, HalfBlack, expected, HalfBlack, HalfBlack);

    [Fact]
    public void Decode_Group3FirstRowEndsEarly_StartsTheNextRowInItsPlace()
        => AssertRows(TiffCompression.CcittGroup3Fax, new[] { EndOfLine + White4 + Group3Row + Group3Row }, 3, White, HalfBlack, HalfBlack);

    [Theory]
    [InlineData("")]
    [InlineData(EndOfLine)]
    [InlineData(EndOfFacsimileBlock + EndOfFacsimileBlock + EndOfFacsimileBlock)] // Six EOLs are the RTC.
    [InlineData(Group3Row + Group3Row)] // More rows than the strip has.
    public void Decode_Group3LastRowEndsEarly_LeavesTheRestWhite(string suffix)
        => AssertRows(TiffCompression.CcittGroup3Fax, new[] { Group3Row + EndOfLine + White2 + Black6 + suffix }, 2, HalfBlack, "0011111100000000");

    [Fact]
    public void Decode_Group3StripsWithShortRows_StartsEachRowInItsPlace()
        => AssertRows(TiffCompression.CcittGroup3Fax, new[] { EndOfLine + White4 + Group3Row, EndOfLine + White2 + Black2 + Group3Row }, 2, White, HalfBlack, "0011000000000000", HalfBlack);

    [Theory]
    [InlineData("")]
    [InlineData(White0)]
    public void Decode_Group3FirstRowIsEmpty_StartsTheNextRowInItsPlace(string codes)
        => AssertRows(TiffCompression.CcittGroup3Fax, new[] { EndOfLine + codes + Group3Row + Group3Row }, 3, White, HalfBlack, HalfBlack);

    [Fact]
    public void Decode_Group3EndOfLinesAfterTheRows_AddNoRows()
        => AssertRows(TiffCompression.CcittGroup3Fax, new[] { Group3Row + Group3Row + string.Concat(Enumerable.Repeat(EndOfLine, 6)) }, 4, HalfBlack, HalfBlack, White, White);

    // T4Options bit 2: fill bits before each EOL make it end on a byte boundary.
    [Fact]
    public void Decode_Group3ShortRowWithFillBits_StartsTheNextRowInItsPlace()
    {
        string bits = string.Empty;
        foreach (string codes in new[] { White8 + Black8, White4, White8 + Black8, White8 + Black8, string.Empty, string.Empty })
        {
            bits += new string('0', (20 - (bits.Length % 8)) % 8) + EndOfLine + codes;
        }

        AssertRows(TiffCompression.CcittGroup3Fax, new[] { bits }, 4, 4, HalfBlack, White, HalfBlack, HalfBlack);
    }

    [Theory]
    [InlineData(White8 + Black12)]
    [InlineData(White8 + Black8 + White2)]
    public void Decode_Group3RowTooLong_ThrowsInvalidImageContentException(string codes)
    {
        foreach (byte[] tiff in CreateTiffs(TiffCompression.CcittGroup3Fax, new[] { Group3Row + EndOfLine + codes + Group3Row }, 3))
        {
            Assert.Throws<InvalidImageContentException>(() => Image.Load<L8>(tiff).Dispose());
        }
    }

    // T4Options bit 0. Each EOL is followed by a tag bit, which is 1 before a row of one-dimensional codes.
    [Fact]
    public void Decode_Group3TwoDimensional_ThrowsNotSupportedException()
    {
        foreach (byte[] tiff in CreateTiffs(TiffCompression.CcittGroup3Fax, new[] { EndOfLine + "1" + White4 + EndOfLine + "1" + White8 + Black8 }, 2, 1))
        {
            Assert.Throws<NotSupportedException>(() => Image.Load<L8>(tiff).Dispose());
        }
    }

    // Cut and damaged data gives an image or the exception for corrupt content, and nothing else.
    [Theory]
    [InlineData(TiffCompression.CcittGroup4Fax, Group4TwoRows + Group4SameRow + EndOfFacsimileBlock)]
    [InlineData(TiffCompression.CcittGroup3Fax, Group3Row + EndOfLine + White4 + Group3Row + EndOfFacsimileBlock)]
    public void Decode_FaxStripCutOrWithAChangedBit_LoadsOrThrowsInvalidImageContentException(TiffCompression compression, string bits)
    {
        for (int i = 0; i < bits.Length; i++)
        {
            string changed = bits.Substring(0, i) + (bits[i] == '0' ? '1' : '0') + bits.Substring(i + 1);
            foreach (byte[] tiff in CreateTiffs(compression, new[] { bits.Substring(0, i) }, 4).Concat(CreateTiffs(compression, new[] { changed }, 4)))
            {
                try
                {
                    using Image<L8> image = Image.Load<L8>(tiff);
                    Assert.Equal(4, image.Height);
                }
                catch (InvalidImageContentException)
                {
                }
            }
        }
    }

    private static void AssertRows(TiffCompression compression, string[] strips, int rowsPerStrip, params string[] expected)
        => AssertRows(compression, strips, rowsPerStrip, 0, expected);

    // The interpretation gives the color of a white run: a missing row is black in a BlackIsZero file, as in Pillow and ImageMagick.
    private static void AssertRows(TiffCompression compression, string[] strips, int rowsPerStrip, uint options, params string[] expected)
    {
        foreach (TiffPhotometricInterpretation photometric in new[] { TiffPhotometricInterpretation.WhiteIsZero, TiffPhotometricInterpretation.BlackIsZero })
        {
            byte zero = photometric == TiffPhotometricInterpretation.WhiteIsZero ? (byte)255 : (byte)0;
            foreach (bool lowerOrderBitsFirst in new[] { false, true })
            {
                using Image<L8> image = Image.Load<L8>(CreateTiff(compression, photometric, lowerOrderBitsFirst, strips, rowsPerStrip, options));

                Assert.Equal(expected, Enumerable.Range(0, image.Height).Select(y => string.Concat(Enumerable.Range(0, Width).Select(x => image[x, y].PackedValue == zero ? '0' : '1'))));
            }
        }
    }

    private static byte[][] CreateTiffs(TiffCompression compression, string[] strips, int rowsPerStrip, uint options = 0)
        => new[] { false, true }.Select(lowerOrderBitsFirst => CreateTiff(compression, TiffPhotometricInterpretation.WhiteIsZero, lowerOrderBitsFirst, strips, rowsPerStrip, options)).ToArray();

    private static byte[] CreateTiff(TiffCompression compression, TiffPhotometricInterpretation photometric, bool lowerOrderBitsFirst, string[] strips, int rowsPerStrip, uint options)
    {
        byte[][] data = strips.Select(s => ToBytes(s, lowerOrderBitsFirst)).ToArray();
        const int entryCount = 11;
        const int valuesOffset = 8 + 2 + (entryCount * 12) + 4;
        int dataOffset = valuesOffset + (strips.Length * 8);
        uint[] offsets = data.Select((_, i) => (uint)(dataOffset + data.Take(i).Sum(s => s.Length))).ToArray();
        uint[] byteCounts = data.Select(s => (uint)s.Length).ToArray();

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(new byte[] { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0 });
        writer.Write((ushort)entryCount);
        WriteEntry(ExifTagValue.ImageWidth, ExifDataType.Long, Width);
        WriteEntry(ExifTagValue.ImageLength, ExifDataType.Long, (uint)(strips.Length * rowsPerStrip));
        WriteEntry(ExifTagValue.BitsPerSample, ExifDataType.Short, 1);
        WriteEntry(ExifTagValue.Compression, ExifDataType.Short, (uint)compression);
        WriteEntry(ExifTagValue.PhotometricInterpretation, ExifDataType.Short, (uint)photometric);
        WriteEntry(ExifTagValue.FillOrder, ExifDataType.Short, lowerOrderBitsFirst ? 2u : 1u);
        WriteEntry(ExifTagValue.StripOffsets, ExifDataType.Long, strips.Length == 1 ? offsets[0] : valuesOffset, strips.Length);
        WriteEntry(ExifTagValue.SamplesPerPixel, ExifDataType.Short, 1);
        WriteEntry(ExifTagValue.RowsPerStrip, ExifDataType.Long, (uint)rowsPerStrip);
        WriteEntry(ExifTagValue.StripByteCounts, ExifDataType.Long, strips.Length == 1 ? byteCounts[0] : (uint)(valuesOffset + (strips.Length * 4)), strips.Length);
        WriteEntry(compression == TiffCompression.CcittGroup4Fax ? ExifTagValue.T6Options : ExifTagValue.T4Options, ExifDataType.Long, options);
        writer.Write(0);
        foreach (uint value in offsets.Concat(byteCounts))
        {
            writer.Write(value);
        }

        writer.Write(data.SelectMany(s => s).ToArray());
        return stream.ToArray();

        void WriteEntry(ExifTagValue tag, ExifDataType type, uint value, int count = 1)
        {
            writer.Write((ushort)tag);
            writer.Write((ushort)type);
            writer.Write(count);
            writer.Write(value);
        }
    }

    private static byte[] ToBytes(string bits, bool lowerOrderBitsFirst)
        => bits.PadRight((bits.Length + 7) / 8 * 8, '0')
            .Chunk(8)
            .Select(b => Convert.ToByte(new string(lowerOrderBitsFirst ? b.Reverse().ToArray() : b), 2))
            .ToArray();
}
