// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

/// <summary>
/// A small CR3 file built in memory: the boxes that <c>Identify</c> reads, for a 64x48 sensor with a 56x40
/// active area. A test changes one box and builds the bytes.
/// </summary>
internal sealed class Cr3TestFile
{
    public const int SensorWidth = 64;
    public const int SensorHeight = 48;
    public const int ActiveWidth = 56;
    public const int ActiveHeight = 40;
    public const uint SampleLength = 8;

    public static readonly byte[] CanonUuid = Convert.FromHexString("85c0b687820f11e08111f4ce462b6a48");
    public static readonly byte[] XmpUuid = Convert.FromHexString("be7acfcb97a942e89c71999491e3afac");
    public static readonly byte[] PreviewUuid = Convert.FromHexString("eaf42b5e1c984b88b9fbb7dc406e4d16");

    private Cr3TestFile(List<Box> top) => this.Top = top;

    public List<Box> Top { get; }

    public Box Movie => this.Top.Single(b => b.Type == "moov");

    public Box Canon => this.Movie.Child("uuid");

    public Box PictureTrack => this.Movie.Children("trak").ElementAt(0);

    public Box RawTrack => this.Movie.Children("trak").ElementAt(1);

    public Box TimedTrack => this.Movie.Children("trak").ElementAt(2);

    public Box RawHeader => Table(this.RawTrack, "stsd").Child("CRAW").Child("CMP1");

    public static Box Table(Box track, string type) => track.Child("mdia").Child("minf").Child("stbl").Child(type);

    /// <summary>
    /// The <c>free</c> box after <c>ftyp</c>, which holds the CTMD track's sample. Nothing before it changes
    /// length in a test, so the sample stays where the track says.
    /// </summary>
    public Box TimedSample => this.Top[1];

    public void SetPreview(byte[] preview)
    {
        Box data = this.Top[this.Top.Count - 1];
        data.Fields = preview;
        long end = this.ToArray().Length;
        SetSample(this.PictureTrack, (ulong)(end - preview.Length), (uint)preview.Length);
    }

    /// <summary>
    /// Puts a coded raw image before the last box, which keeps the picture's sample at the end of the file.
    /// </summary>
    public void SetRawData(byte[] data)
    {
        var box = new Box("mdat", data);
        this.Top.Insert(this.Top.Count - 1, box);
        int after = 8 + this.Top[^1].Fields.Length;
        SetSample(this.RawTrack, (ulong)(this.ToArray().Length - after - data.Length), (uint)data.Length);
    }

    public static Cr3TestFile Create(int sensorWidth = SensorWidth, int sensorHeight = SensorHeight, int activeLeft = 4, int activeTop = 4)
    {
        var canon = new Box(
            "uuid",
            CanonUuid,
            new Box("CNCV", Encoding.ASCII.GetBytes("CanonCR3_001/00.09.00/00.00.00")),
            new Box("free", new byte[2]),
            new Box("CMT1", TiffBlock()),
            new Box("CMT2", TiffBlock()),
            new Box("CMT3", MakerNoteBlock(sensorWidth, sensorHeight, activeLeft, activeTop)),
            new Box("CMT4", TiffBlock()),
            new Box("THMB", new byte[16]));

        var picture = new Box("CRAW", CrawFields(ActiveWidth, ActiveHeight), new Box("JPEG", new byte[4]));
        var raw = new Box(
            "CRAW",
            CrawFields(sensorWidth, sensorHeight),
            new Box("CMP1", Cmp1(sensorWidth, sensorHeight, sensorWidth, sensorHeight)),
            new Box("CDI1", new byte[4], new Box("IAD1", Iad1(2))));

        var file = new Cr3TestFile(new List<Box>
        {
            new("ftyp", Encoding.ASCII.GetBytes("crx \0\0\0\u0001crx isom")),
            new("free", Array.Empty<byte>()),
            new("moov", Array.Empty<byte>(), canon, Track(picture), Track(raw), Track(new Box("CTMD", new byte[8]))),
            new("uuid", XmpUuid.Concat(new byte[4]).ToArray()),
            new("uuid", PreviewUuid.Concat(new byte[8]).ToArray(), new Box("PRVW", new byte[16])),
            new("mdat", new byte[32]),
        });
        file.SetTimedSample(Record(8, Block(0x927C, ColorDataBlock(ColorData(34)))));
        return file;
    }

    /// <summary>
    /// Makes noise for the 64x48 sensor. The masked columns at the left hold a level of their own at each place of
    /// the CFA block.
    /// </summary>
    public static ushort[] CreateSamples()
    {
        var random = new Random(684);
        ushort[] samples = new ushort[SensorWidth * SensorHeight];
        for (int i = 0; i < samples.Length; i++)
        {
            int x = i % SensorWidth;
            int y = i / SensorWidth;
            samples[i] = (ushort)(x < 4 ? 511 + ((y & 1) * 2) + (x & 1) : random.Next(512, 9000));
        }

        return samples;
    }

    /// <summary>
    /// Makes a file whose raw track holds these samples of the 64x48 sensor.
    /// </summary>
    public static Cr3TestFile CreateLossless(ushort[] samples, int tileCount = 1, int activeLeft = 4)
    {
        Cr3TestFile file = Create(activeLeft: activeLeft);
        file.RawHeader.Fields = Cmp1(SensorWidth, SensorHeight, SensorWidth / tileCount, SensorHeight);
        file.SetRawData(CrxWriter.Write(samples, SensorWidth, tileCount));
        return file;
    }

    /// <summary>
    /// Makes a C-RAW file with steps of 1, which keep these samples of the 64x48 sensor as they are.
    /// </summary>
    public static Cr3TestFile CreateCRaw(ushort[] samples, int tileCount = 1, bool hasMap = false)
    {
        CRawQuantizer quantizer = hasMap
            ? new(null, Enumerable.Repeat((0, 1), CRawWriter.BandCount).ToArray(), CRawQuantizer.CreateMap(SensorWidth, SensorHeight, (x, y) => x + y))
            : CRawQuantizer.None;
        return CreateCRaw(samples, tileCount, quantizer);
    }

    /// <summary>
    /// Makes a file whose raw track holds these samples of the 64x48 sensor as a C-RAW image.
    /// </summary>
    public static Cr3TestFile CreateCRaw(ushort[] samples, int tileCount, CRawQuantizer quantizer)
    {
        Cr3TestFile file = Create();
        byte[] fields = Cmp1(SensorWidth, SensorHeight, SensorWidth / tileCount, SensorHeight, levels: 3);
        BinaryPrimitives.WriteInt32BigEndian(fields.AsSpan(28), CRawWriter.HeadersLength(tileCount, quantizer.HasMap));
        if (quantizer.HasMap)
        {
            fields[1] = 0x10;
            fields[4] = 2;
        }

        // Only the samples of version 0x100 that have two tiles set this flag.
        fields[27] = (byte)(tileCount > 1 ? 0x80 : 0);
        file.RawHeader.Fields = fields;
        file.SetRawData(CRawWriter.Write(samples, SensorWidth, tileCount, quantizer));
        return file;
    }

    /// <summary>
    /// Makes a Dual Pixel file: a second raw track of the same size follows the first.
    /// </summary>
    public static Cr3TestFile CreateDualPixel(ushort[] first, ushort[] second)
    {
        Cr3TestFile file = CreateLossless(first);
        Box firstTrack = file.RawTrack;
        Cr3TestFile other = CreateLossless(second);
        file.Movie.Boxes.Add(other.RawTrack);
        file.Top.Insert(file.Top.Count - 1, new Box("mdat", other.Top[^2].Fields));
        int length = other.Top[^2].Fields.Length;
        int last = 8 + file.Top[^1].Fields.Length;
        int end = file.ToArray().Length - last - length;
        SetSample(other.RawTrack, (ulong)end, (uint)length);
        SetSample(firstTrack, (ulong)(end - 8 - file.Top[^3].Fields.Length), (uint)file.Top[^3].Fields.Length);
        return file;
    }

    public void SetTimedSample(params byte[][] records)
    {
        byte[] sample = records.SelectMany(r => r).ToArray();
        this.TimedSample.Fields = sample;
        SetSample(this.TimedTrack, (ulong)(8 + this.Top[0].Fields.Length + 8), (uint)sample.Length);
    }

    /// <summary>
    /// A CTMD record: its length, type and 6 more header bytes, then the payload.
    /// </summary>
    public static byte[] Record(int type, params byte[][] payload)
    {
        byte[] body = payload.SelectMany(p => p).ToArray();
        byte[] record = new byte[12 + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(record, (uint)record.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(4), (ushort)type);
        body.CopyTo(record, 12);
        return record;
    }

    /// <summary>
    /// A block of a record of type 7, 8 or 9: its length and tag, then a TIFF structure.
    /// </summary>
    public static byte[] Block(uint tag, byte[] tiff)
    {
        byte[] block = new byte[8 + tiff.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(block, (uint)block.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), tag);
        tiff.CopyTo(block, 8);
        return block;
    }

    /// <summary>
    /// The values of a ColorData of the version 34 layout when the version is 34: as-shot white balance at 105,
    /// black levels at 363 and white levels at 640. Other versions move them to their own indexes.
    /// </summary>
    public static ushort[] ColorData(int version, int asShot = 105, int black = 363, int white = 640, int count = 1000)
    {
        ushort[] values = new ushort[count];
        values[0] = (ushort)version;
        new ushort[] { 2048, 1024, 1024, 1536 }.CopyTo(values, asShot);
        new ushort[] { 501, 502, 503, 504 }.CopyTo(values, black);
        values[white] = 12000;
        values[white + 1] = 13000;
        return values;
    }

    /// <summary>
    /// A TIFF structure whose one entry is ColorData, with its values after the directory.
    /// </summary>
    public static byte[] ColorDataBlock(ushort[] values) => ShortTagBlock(0x4001, values);

    /// <summary>
    /// A TIFF structure with one entry of 16-bit values, which lie at byte 26.
    /// </summary>
    public static byte[] ShortTagBlock(int tag, ushort[] values)
    {
        const int ValuesOffset = 26;
        byte[] block = new byte[ValuesOffset + (values.Length * 2)];
        "II*\0"u8.CopyTo(block);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(10), (ushort)tag);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(12), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(14), (uint)values.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(18), ValuesOffset);
        for (int i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(ValuesOffset + (i * 2)), values[i]);
        }

        return block;
    }

    public static byte[] Cmp1(int width, int height, int tileWidth, int tileHeight, int bits = 14, int planes = 4, int layout = 0, int levels = 0, int encodingType = 0)
    {
        byte[] fields = new byte[52];
        BinaryPrimitives.WriteUInt32BigEndian(fields, 0xFF000030);
        BinaryPrimitives.WriteUInt32BigEndian(fields.AsSpan(4), 0x01000000);
        BinaryPrimitives.WriteUInt32BigEndian(fields.AsSpan(8), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(fields.AsSpan(12), (uint)height);
        BinaryPrimitives.WriteUInt32BigEndian(fields.AsSpan(16), (uint)tileWidth);
        BinaryPrimitives.WriteUInt32BigEndian(fields.AsSpan(20), (uint)tileHeight);
        fields[24] = (byte)bits;
        fields[25] = (byte)((planes << 4) | layout);
        fields[26] = (byte)((encodingType << 4) | levels);
        BinaryPrimitives.WriteInt32BigEndian(fields.AsSpan(28), CrxWriter.HeadersLength(Math.Max(1, width / Math.Max(1, tileWidth))));
        for (int plane = 0; plane < 4; plane++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(fields.AsSpan(36 + (4 * plane)), 0x01010000);
        }

        return fields;
    }

    public static byte[] Iad1(int kind)
    {
        byte[] fields = new byte[48];
        BinaryPrimitives.WriteUInt16BigEndian(fields.AsSpan(10), (ushort)kind);
        return fields;
    }

    /// <summary>
    /// A TIFF structure whose one entry is SensorInfo.
    /// </summary>
    public static byte[] MakerNoteBlock(int sensorWidth, int sensorHeight, int left = 4, int top = 4)
    {
        ushort[] values = { 26, (ushort)sensorWidth, (ushort)sensorHeight, 1, 1, (ushort)left, (ushort)top, (ushort)(left + ActiveWidth - 1), (ushort)(top + ActiveHeight - 1), 0, 0, 0, 0 };
        return ShortTagBlock(0x00E0, values);
    }

    /// <summary>
    /// A TIFF structure whose entries hold their values themselves, followed by an empty directory that an
    /// entry can point to at <see cref="EmptyDirectoryOffset"/>.
    /// </summary>
    public static byte[] InlineBlock(params (ushort Tag, ushort Type, uint Count, uint Value)[] entries)
    {
        byte[] block = new byte[(int)EmptyDirectoryOffset(entries.Length) + 2];
        "II*\0"u8.CopyTo(block);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(8), (ushort)entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            Span<byte> entry = block.AsSpan(10 + (i * 12), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, entries[i].Tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(2), entries[i].Type);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(4), entries[i].Count);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(8), entries[i].Value);
        }

        return block;
    }

    public static uint EmptyDirectoryOffset(int entryCount) => (uint)(8 + 2 + (entryCount * 12) + 4);

    public byte[] ToArray()
    {
        using var stream = new MemoryStream();
        foreach (Box box in this.Top)
        {
            box.WriteTo(stream);
        }

        return stream.ToArray();
    }

    private static byte[] TiffBlock() => new byte[] { 0x49, 0x49, 0x2A, 0, 8, 0, 0, 0, 0, 0 };

    private static byte[] CrawFields(int width, int height)
    {
        byte[] fields = new byte[82];
        BinaryPrimitives.WriteUInt16BigEndian(fields.AsSpan(24), (ushort)width);
        BinaryPrimitives.WriteUInt16BigEndian(fields.AsSpan(26), (ushort)height);
        return fields;
    }

    private static Box Track(Box entry)
    {
        byte[] sizes = new byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(sizes.AsSpan(8), 1);
        byte[] offsets = new byte[16];
        BinaryPrimitives.WriteUInt32BigEndian(offsets.AsSpan(4), 1);
        byte[] descriptions = new byte[8];
        descriptions[7] = 1;

        var table = new Box("stbl", Array.Empty<byte>(), new Box("stsd", descriptions, entry), new Box("stsz", sizes), new Box("co64", offsets));
        var track = new Box("trak", Array.Empty<byte>(), new Box("mdia", Array.Empty<byte>(), new Box("minf", Array.Empty<byte>(), table)));
        SetSample(track, 0, SampleLength);
        return track;
    }

    public static void SetSample(Box track, ulong offset, uint length)
    {
        BinaryPrimitives.WriteUInt64BigEndian(Table(track, "co64").Fields.AsSpan(8), offset);
        BinaryPrimitives.WriteUInt32BigEndian(Table(track, "stsz").Fields.AsSpan(4), length);
    }

    /// <summary>
    /// A box: its own fields, then its children.
    /// </summary>
    internal sealed class Box
    {
        public Box(string type, byte[] fields, params Box[] children)
        {
            this.Type = type;
            this.Fields = fields;
            this.Boxes = children.ToList();
        }

        public string Type { get; set; }

        public byte[] Fields { get; set; }

        public List<Box> Boxes { get; }

        /// <summary>
        /// Gets or sets the size written in the header, when it must differ from the true one.
        /// </summary>
        public uint? StatedSize { get; set; }

        /// <summary>
        /// Gets or sets a 64-bit size, which writes the header in its large form.
        /// </summary>
        public ulong? StatedLargeSize { get; set; }

        public Box Child(string type) => this.Boxes.Single(b => b.Type == type);

        public IEnumerable<Box> Children(string type) => this.Boxes.Where(b => b.Type == type);

        public void WriteTo(Stream stream)
        {
            using var payload = new MemoryStream();
            payload.Write(this.Fields);
            foreach (Box box in this.Boxes)
            {
                box.WriteTo(payload);
            }

            byte[] header = new byte[this.StatedLargeSize is null ? 8 : 16];
            uint size = this.StatedLargeSize is null ? (uint)(header.Length + payload.Length) : 1;
            BinaryPrimitives.WriteUInt32BigEndian(header, this.StatedSize ?? size);
            Encoding.ASCII.GetBytes(this.Type, header.AsSpan(4, 4));
            if (this.StatedLargeSize is { } large)
            {
                BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(8), large);
            }

            stream.Write(header);
            payload.Position = 0;
            payload.CopyTo(stream);
        }
    }
}
