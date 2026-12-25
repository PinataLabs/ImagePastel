// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Decodes hand-built TIFF files with CCITT strips. In the expected rows 0 is a pixel of a white run and 1 a pixel
/// of a black run. TIFF 6.0 stores these runs as 0 and 1 bits, and the PhotometricInterpretation then gives the color.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderFaxTests
{
    private const string EndOfLine = "000000000001";

    // The terminating codes of T.4 for runs of 0 to 17 pixels.
    private static readonly string[] WhiteCodes =
    {
        "00110101", "000111", "0111", "1000", "1011", "1100", "1110", "1111", "10011", "10100", "00111", "01000", "001000", "000011", "110100", "110101", "101010", "101011"
    };

    private static readonly string[] BlackCodes =
    {
        "0000110111", "010", "11", "10", "011", "0011", "0010", "00011", "000101", "000100", "0000100", "0000101", "0000111", "00000100", "00000111", "000011000", "0000010111", "0000011000"
    };

    public enum FaxCoding
    {
        ModifiedHuffman,
        Group3,
        Group3WithEolAtTheEnd,
        Group3WithReturnToControl,
        Group3WithEolPadding,
        Group4
    }

    public static TheoryData<FaxCoding, TiffPhotometricInterpretation, int> Codings
    {
        get
        {
            var data = new TheoryData<FaxCoding, TiffPhotometricInterpretation, int>();
            foreach (FaxCoding coding in Enum.GetValues<FaxCoding>())
            {
                foreach (int width in new[] { 1, 3, 4, 8, 9, 16, 17 })
                {
                    data.Add(coding, TiffPhotometricInterpretation.WhiteIsZero, width);
                    data.Add(coding, TiffPhotometricInterpretation.BlackIsZero, width);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Codings))]
    public void Decode_Fax_TakesTheColorsFromThePhotometricInterpretation(FaxCoding coding, TiffPhotometricInterpretation photometric, int width)
    {
        string[] rows = CreateRows(width);
        foreach (int rowsPerStrip in new[] { 1, 3, rows.Length })
        {
            byte[][] strips = Enumerable.Range(0, (rows.Length + rowsPerStrip - 1) / rowsPerStrip)
                .Select(i => ToBytes(Encode(coding, rows.Skip(i * rowsPerStrip).Take(rowsPerStrip))))
                .ToArray();
            uint? t4Options = coding == FaxCoding.Group3WithEolPadding ? 4u : null;

            byte[] tiff = CreateTiff(CompressionOf(coding), photometric, width, rows.Length, rowsPerStrip, strips, t4Options: t4Options);
            byte[] reversed = CreateTiff(CompressionOf(coding), photometric, width, rows.Length, rowsPerStrip, strips.Select(ReverseBits).ToArray(), TiffFillOrder.LeastSignificantBitFirst, t4Options);

            Assert.Equal(rows, DecodeRows(tiff, photometric));
            Assert.Equal(rows, DecodeRows(reversed, photometric));
        }
    }

    [Theory]
    [InlineData(FaxCoding.ModifiedHuffman)]
    [InlineData(FaxCoding.Group3)]
    [InlineData(FaxCoding.Group4)]
    public void Decode_FaxWithPalette_UsesEntryZeroForWhiteRuns(FaxCoding coding)
    {
        // Entry 0 is red and entry 1 is green.
        uint[] colorMap = { 0xFFFF, 0, 0, 0xFFFF, 0, 0 };
        byte[] tiff = CreateTiff(CompressionOf(coding), TiffPhotometricInterpretation.PaletteColor, 8, 1, 1, new[] { ToBytes(Encode(coding, new[] { "00110001" })) }, colorMap: colorMap);

        using Image<Rgb24> image = Image.Load<Rgb24>(tiff);

        Assert.Equal(new Rgb24(255, 0, 0), image[0, 0]);
        Assert.Equal(new Rgb24(0, 255, 0), image[2, 0]);
    }

    [Theory]
    [InlineData(TiffPhotometricInterpretation.WhiteIsZero)]
    [InlineData(TiffPhotometricInterpretation.BlackIsZero)]
    public void Decode_Group3WithSeveralRunsInTheLastByte_ReadsAllOfThem(TiffPhotometricInterpretation photometric)
    {
        // The last byte holds black 2, white 2 and black 2.
        byte[] strip = ToBytes(EndOfLine + "0111" + "11" + "0111" + "11");
        Assert.Equal(new byte[] { 0x00, 0x17, 0xDF }, strip);

        Assert.Equal(new[] { "00110011" }, DecodeRows(CreateTiff(TiffCompression.CcittGroup3Fax, photometric, 8, 1, 1, new[] { strip }), photometric));
    }

    // These strips lack codes for some pixels. They decode, and what follows the last run that fits is ignored.
    [Theory]
    [InlineData(TiffCompression.CcittGroup3Fax, "000000000001" + "0111" + "010" + "0111" + "0", "00100000", "00000000")] // No code after white 2.
    [InlineData(TiffCompression.CcittGroup3Fax, "000000000001" + "00110101" + "000101" + "000000000001" + "00", "11111111", "00000000")] // The last row has no codes.
    [InlineData(TiffCompression.Ccitt1D, "0011010100010100" + "00000000", "11111111", "00000000")] // The last row has no codes.
    [InlineData(TiffCompression.Ccitt1D, "0011010100010100" + "0111" + "11" + "00", "11111111", "00110000")] // The last row ends early.
    [InlineData(TiffCompression.Ccitt1D, "0011010100010100" + "1111" + "11" + "00", "11111111", "00000000")] // Black 2 does not fit after white 7.
    public void Decode_FaxStripWithoutAllOfItsRows_LeavesTheRestAtZero(TiffCompression compression, string bits, string first, string second)
    {
        foreach (TiffPhotometricInterpretation photometric in new[] { TiffPhotometricInterpretation.WhiteIsZero, TiffPhotometricInterpretation.BlackIsZero })
        {
            Assert.Equal(new[] { first, second }, DecodeRows(CreateTiff(compression, photometric, 8, 2, 2, new[] { ToBytes(bits) }), photometric));
        }
    }

    // The strip is read in blocks of 1024 bytes, so its last byte is alone in the last block. The code of the last run is
    // in that byte.
    [Theory]
    [InlineData(FaxCoding.ModifiedHuffman, 1025)]
    [InlineData(FaxCoding.ModifiedHuffman, 2049)]
    [InlineData(FaxCoding.Group3, 1025)]
    [InlineData(FaxCoding.Group3, 2049)]
    public void Decode_FaxStripWithItsLastByteInANewBlock_ReadsTheLastRun(FaxCoding coding, int stripLength)
    {
        // A white row takes 8 bits, or 17 with the EOL. The last row has white 3 and black 5.
        int whiteRows = coding == FaxCoding.ModifiedHuffman ? stripLength - 1 : ((stripLength * 8) - 20) / 17;
        string[] rows = Enumerable.Repeat("00000000", whiteRows).Append("00011111").ToArray();
        byte[] strip = ToBytes(Encode(coding, rows));
        Assert.Equal(stripLength, strip.Length);

        foreach (TiffFillOrder fillOrder in new[] { TiffFillOrder.MostSignificantBitFirst, TiffFillOrder.LeastSignificantBitFirst })
        {
            byte[] data = fillOrder == TiffFillOrder.LeastSignificantBitFirst ? ReverseBits(strip) : strip;
            byte[] tiff = CreateTiff(CompressionOf(coding), TiffPhotometricInterpretation.WhiteIsZero, 8, rows.Length, rows.Length, new[] { data }, fillOrder);

            Assert.Equal(rows, DecodeRows(tiff, TiffPhotometricInterpretation.WhiteIsZero));
        }
    }

    private static string[] CreateRows(int width)
    {
        var random = new Random(width);
        var rows = new List<string> { new('0', width), new('1', width) };
        for (int i = 0; i < 8; i++)
        {
            rows.Add(new string(Enumerable.Range(0, width).Select(_ => random.Next(2) == 0 ? '0' : '1').ToArray()));
        }

        // A repeated row uses the vertical codes of Group 4.
        rows.Add(rows[^1]);
        return rows.ToArray();
    }

    private static TiffCompression CompressionOf(FaxCoding coding) => coding switch
    {
        FaxCoding.ModifiedHuffman => TiffCompression.Ccitt1D,
        FaxCoding.Group4 => TiffCompression.CcittGroup4Fax,
        _ => TiffCompression.CcittGroup3Fax
    };

    private static string Encode(FaxCoding coding, IEnumerable<string> rows)
    {
        string bits = string.Empty;
        string previous = null;
        foreach (string row in rows)
        {
            // The fill bits of Group3WithEolPadding make each EOL end on a byte boundary.
            List<int> runs = GetRuns(row);
            string codes = string.Concat(runs.Select((run, i) => (i % 2 == 0 ? WhiteCodes : BlackCodes)[run]));
            bits += coding switch
            {
                FaxCoding.ModifiedHuffman => PadToByte(codes),
                FaxCoding.Group3WithEolPadding => new string('0', (20 - (bits.Length % 8)) % 8) + EndOfLine + codes,
                FaxCoding.Group4 when row == previous => new string('1', runs.Count),
                FaxCoding.Group4 => EncodeHorizontal(runs),
                _ => EndOfLine + codes
            };
            previous = row;
        }

        bits += coding switch
        {
            FaxCoding.Group3WithEolAtTheEnd => EndOfLine,
            FaxCoding.Group3WithReturnToControl => string.Concat(Enumerable.Repeat(EndOfLine, 6)),
            FaxCoding.Group4 => EndOfLine + EndOfLine,
            _ => string.Empty
        };

        return bits;
    }

    private static string EncodeHorizontal(List<int> runs)
    {
        string bits = string.Empty;
        for (int i = 0; i < runs.Count; i += 2)
        {
            bits += "001" + WhiteCodes[runs[i]] + BlackCodes[i + 1 < runs.Count ? runs[i + 1] : 0];
        }

        return bits;
    }

    /// <summary>
    /// Gets the lengths of the white and black runs of a row in turn. The first run is white and can be empty.
    /// </summary>
    private static List<int> GetRuns(string row)
    {
        var runs = new List<int>();
        char color = '0';
        for (int x = 0; x < row.Length;)
        {
            int start = x;
            while (x < row.Length && row[x] == color)
            {
                x++;
            }

            runs.Add(x - start);
            color = color == '0' ? '1' : '0';
        }

        return runs;
    }

    private static string PadToByte(string bits) => bits.PadRight((bits.Length + 7) / 8 * 8, '0');

    private static byte[] ToBytes(string bits)
    {
        bits = PadToByte(bits);
        return Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
    }

    private static byte[] ReverseBits(byte[] bytes)
        => bytes.Select(b => (byte)Enumerable.Range(0, 8).Sum(i => ((b >> i) & 1) << (7 - i))).ToArray();

    private static string[] DecodeRows(byte[] tiff, TiffPhotometricInterpretation photometric)
    {
        using Image<L8> image = Image.Load<L8>(tiff);
        byte zero = photometric == TiffPhotometricInterpretation.WhiteIsZero ? (byte)255 : (byte)0;
        return Enumerable.Range(0, image.Height)
            .Select(y => new string(Enumerable.Range(0, image.Width).Select(x => image[x, y].PackedValue == zero ? '0' : '1').ToArray()))
            .ToArray();
    }

    private static byte[] CreateTiff(
        TiffCompression compression,
        TiffPhotometricInterpretation photometric,
        int width,
        int height,
        int rowsPerStrip,
        byte[][] strips,
        TiffFillOrder fillOrder = TiffFillOrder.MostSignificantBitFirst,
        uint? t4Options = null,
        uint[] colorMap = null)
    {
        const int headerSize = 8;
        byte[] data = strips.SelectMany(s => s).ToArray();
        uint[] offsets = strips.Select((_, i) => (uint)(headerSize + strips.Take(i).Sum(s => s.Length))).ToArray();

        var entries = new List<(ExifTagValue Tag, ushort Type, uint[] Values)>
        {
            (ExifTagValue.ImageWidth, 4, new[] { (uint)width }),
            (ExifTagValue.ImageLength, 4, new[] { (uint)height }),
            (ExifTagValue.BitsPerSample, 3, new[] { 1u }),
            (ExifTagValue.Compression, 3, new[] { (uint)compression }),
            (ExifTagValue.PhotometricInterpretation, 3, new[] { (uint)photometric }),
            (ExifTagValue.FillOrder, 3, new[] { (uint)fillOrder }),
            (ExifTagValue.StripOffsets, 4, offsets),
            (ExifTagValue.SamplesPerPixel, 3, new[] { 1u }),
            (ExifTagValue.RowsPerStrip, 4, new[] { (uint)rowsPerStrip }),
            (ExifTagValue.StripByteCounts, 4, strips.Select(s => (uint)s.Length).ToArray())
        };

        if (t4Options.HasValue)
        {
            entries.Add((ExifTagValue.T4Options, 4, new[] { t4Options.Value }));
        }

        if (colorMap != null)
        {
            entries.Add((ExifTagValue.ColorMap, 3, colorMap));
        }

        int directoryOffset = headerSize + data.Length + (data.Length % 2);
        int valuesOffset = directoryOffset + 2 + (entries.Count * 12) + 4;
        using var values = new MemoryStream();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(new byte[] { (byte)'I', (byte)'I', 42, 0 });
        writer.Write(directoryOffset);
        writer.Write(data);
        writer.Write(new byte[data.Length % 2]);
        writer.Write((ushort)entries.Count);
        foreach ((ExifTagValue tag, ushort type, uint[] entryValues) in entries)
        {
            byte[] raw = entryValues.SelectMany(v => type == 3 ? BitConverter.GetBytes((ushort)v) : BitConverter.GetBytes(v)).ToArray();
            writer.Write((ushort)tag);
            writer.Write(type);
            writer.Write(entryValues.Length);
            if (raw.Length <= 4)
            {
                writer.Write(raw);
                writer.Write(new byte[4 - raw.Length]);
            }
            else
            {
                writer.Write(valuesOffset + (int)values.Length);
                values.Write(raw);
            }
        }

        writer.Write(0);
        writer.Write(values.ToArray());
        return stream.ToArray();
    }
}
