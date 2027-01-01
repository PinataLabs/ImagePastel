// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Cr3;

namespace PinataLabs.ImagePastel.Fuzz;

/// <summary>
/// Shrinks CR3 samples into seeds of a few tens of KB. Each seed keeps its camera's boxes, Exif blocks, MakerNote
/// entries, the start of ColorData and the timed metadata records. The raw pixels, the padding, most of the XMP and
/// the long MakerNote values go, and a tiny JPEG stands for the previews, because a fuzzer cannot work on files of
/// 10 MB.
/// </summary>
internal static class Cr3SeedGenerator
{
    // CanonColorData reads at most the first 812 values of ColorData, which are 1,624 bytes.
    private const int MaxColorDataBytes = 2000;

    // Longer values of the other MakerNote tags are cut to this. No reader asks for them.
    private const int MaxOtherValueBytes = 16;

    private const ushort SensorInfoTag = 0x00E0;
    private const ushort ColorDataTag = 0x4001;
    private const uint MakerNoteBlockTag = 0x927C;

    private static readonly string CanonUuid = "85c0b687820f11e08111f4ce462b6a48";
    private static readonly string XmpUuid = "be7acfcb97a942e89c71999491e3afac";
    private static readonly string PreviewUuid = "eaf42b5e1c984b88b9fbb7dc406e4d16";

    // No sample has these, so these seeds change one of the samples (canon_cr3 readme, "CNCV" and "CMP1").
    private static readonly (string Name, Action<List<Box>> Change)[] Unsupported =
    [
        ("crm-movie", top => SetVersion(top, "CanonCRM0001/02.09.00/00.00.00")),
        ("burst-roll", top => SetVersion(top, "CanonCR3_001/01.09.00/01.00.00")),
        ("burst-frame", top => RawHeader(top).Fields[26] = (byte)((RawHeader(top).Fields[26] & 15) | 0x30)),
    ];

    // The ColorData versions that no sample of the corpus has, and the table of 582 values, which has no version and
    // starts with its size in bytes (CanonColorData). Only the first value and the count change, not the layout.
    private static readonly (string Name, short Version, int Count)[] ColorDataVariants =
    [
        ("colordata-19", 19, 0),
        ("colordata-34", 34, 0),
        ("colordata-66", 66, 0),
        ("colordata-67", 67, 0),
        ("colordata-unversioned", 1164, 582),
    ];

    public static void Write(string corpus, string[] samples)
    {
        Directory.CreateDirectory(corpus);
        foreach (string sample in samples)
        {
            byte[] original = File.ReadAllBytes(sample);
            byte[] seed = Serialize(Shrink(original));
            Check(original, seed, sample);
            Save(corpus, Path.GetFileNameWithoutExtension(sample), seed);
        }

        byte[] template = File.ReadAllBytes(samples[0]);
        foreach ((string name, Action<List<Box>> change) in Unsupported)
        {
            List<Box> top = Shrink(template);
            change(top);
            byte[] seed = Serialize(top);
            CheckRefused(seed, name);
            Save(corpus, name, seed);
        }

        foreach ((string name, short version, int count) in ColorDataVariants)
        {
            Save(corpus, name, Serialize(Shrink(template, (version, count))));
        }

        foreach (string sample in samples)
        {
            WriteMosaicSeeds(corpus, sample);
        }

        SaveMosaic(corpus, "flat", (x, y) => 8192);
        SaveMosaic(corpus, "stripes", (x, y) => y % 8 < 4 ? 512 : 16383);
        SaveMosaic(corpus, "specks", (x, y) => (x * 7) + (y * 13) is var place && place % 61 == 0 ? 600 : 512);
        SaveMosaic(corpus, "extremes", (x, y) => (((x * 5) ^ (y * 3)) & 4) == 0 ? 0 : 16383);
    }

    // Crops of a sample, coded again in each form: the edge of the masked columns, and the middle of the picture. They
    // start at even places, so each photosite keeps its color.
    private static void WriteMosaicSeeds(string corpus, string sample)
    {
        using BufferedReadStream stream = new(Configuration.Default, File.OpenRead(sample));
        Cr3DecoderCore decoder = new(Configuration.Default, Cr3DecodeTarget.Developed, ignoreMetadata: true);
        using RawMosaic mosaic = decoder.DecodeMosaic(stream, CancellationToken.None);
        string name = Path.GetFileNameWithoutExtension(sample);
        Rectangle active = mosaic.ActiveArea;
        Save("edge", (active.X / 2 * 2) - 16, active.Y / 2 * 2);
        Save("middle", mosaic.Samples.Width / 4 * 2, mosaic.Samples.Height / 4 * 2);

        void Save(string place, int left, int top) => SaveMosaic(corpus, $"{name}-{place}", (x, y) => mosaic.Samples[left + x, top + y]);
    }

    private static void SaveMosaic(string corpus, string name, Func<int, int, int> sample)
    {
        ushort[] samples = new ushort[Cr3TestFile.SensorWidth * Cr3TestFile.SensorHeight];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (ushort)sample(i % Cr3TestFile.SensorWidth, i / Cr3TestFile.SensorWidth);
        }

        for (int tileCount = 1; tileCount <= 2; tileCount++)
        {
            Save(corpus, $"mosaic-{name}-{tileCount}", Cr3TestFile.CreateLossless(samples, tileCount).ToArray());
            Save(corpus, $"craw-{name}-{tileCount}", Cr3TestFile.CreateCRaw(samples, tileCount, CRawQuantizer.Camera).ToArray());
        }

        // The samples' quantizer parameters are 26 to 38.
        int[][] map = CRawQuantizer.CreateMap(Cr3TestFile.SensorWidth, Cr3TestFile.SensorHeight, (x, y) => 22 + (((x * 5) + (y * 3)) % 13));
        Save(corpus, $"craw-{name}-map", Cr3TestFile.CreateCRaw(samples, 1, CRawQuantizer.CameraWithMap(map)).ToArray());
    }

    private static void Save(string corpus, string name, byte[] seed)
    {
        File.WriteAllBytes(Path.Combine(corpus, name + ".cr3"), seed);
        Console.WriteLine($"{name}.cr3\t{seed.Length} bytes");
    }

    // A seed that lost what the reader takes from the sample would leave that code unreached.
    private static void Check(byte[] original, byte[] seed, string sample)
    {
        Cr3Metadata expected = Identify(original, out int expectedTags);
        Cr3Metadata actual = Identify(seed, out int actualTags);
        if (expected.SensorSize != actual.SensorSize
            || expected.ActiveArea != actual.ActiveArea
            || expected.RawKind != actual.RawKind
            || expected.AsShotWhiteBalance != actual.AsShotWhiteBalance
            || expected.BlackLevels != actual.BlackLevels
            || actual.WhiteBalanceSource != Cr3WhiteBalanceSource.AsShot
            || expectedTags != actualTags)
        {
            throw new InvalidOperationException($"The seed of {sample} does not give the sample's metadata.");
        }

        try
        {
            using Image preview = new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview }.Decode(Configuration.Default, new MemoryStream(seed), CancellationToken.None);
        }
        catch (NotSupportedException) when (seed.AsSpan().IndexOf("HEVC"u8) >= 0)
        {
            // The preview of an HDR PQ file is HEVC.
        }
    }

    private static Cr3Metadata Identify(byte[] file, out int exifTags)
    {
        IImageInfo info = new Cr3Decoder().Identify(Configuration.Default, new MemoryStream(file), CancellationToken.None);
        exifTags = info.Metadata.ExifProfile.Values.Count;
        return info.Metadata.GetCr3Metadata();
    }

    private static void CheckRefused(byte[] seed, string name)
    {
        try
        {
            new Cr3Decoder().Identify(Configuration.Default, new MemoryStream(seed), CancellationToken.None);
        }
        catch (NotSupportedException)
        {
            return;
        }

        throw new InvalidOperationException($"The {name} seed is not refused as unsupported.");
    }

    private static List<Box> Shrink(byte[] file, (short Version, int Count)? colorData = null)
    {
        List<Box> top = Box.ReadAll(file, 0, file.Length);
        top.RemoveAll(b => b.Type == "mdat");

        Box movie = top.Single(b => b.Type == "moov");
        Box canon = movie.Child("uuid", CanonUuid);
        Box cmt3 = canon.Child("CMT3");
        cmt3.Fields = ShrinkMakerNote(cmt3.Fields, null);
        ReplaceImage(canon.Child("THMB"));

        foreach (Box box in top)
        {
            if (box.Uuid == XmpUuid)
            {
                box.Fields = box.Fields.AsSpan(0, Math.Min(box.Fields.Length, 16 + 256)).ToArray();
            }
            else if (box.Uuid == PreviewUuid)
            {
                ReplaceImage(box.Child("PRVW"));
            }
        }

        foreach (Box track in movie.Boxes.Where(b => b.Type == "trak"))
        {
            Box table = track.Child("mdia").Child("minf").Child("stbl");
            Box entry = table.Child("stsd").Boxes.Single();
            Box sizes = table.Child("stsz");
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(sizes.Fields.AsSpan(4));
            if (length == 0)
            {
                length = (int)BinaryPrimitives.ReadUInt32BigEndian(sizes.Fields.AsSpan(12));
            }

            long offset = (long)BinaryPrimitives.ReadUInt64BigEndian(table.Child("co64").Fields.AsSpan(8));
            ReadOnlySpan<byte> sample = file.AsSpan((int)offset, length);

            table.Sample = entry.Type switch
            {
                "CTMD" => ShrinkTimedMetadata(sample, colorData),
                _ when entry.Boxes.Any(b => b.Type == "JPEG") => TinyJpeg(),

                // The start of the HEVC picture, which nothing decodes.
                _ when entry.Boxes.Any(b => b.Type == "HEVC") => sample[..32].ToArray(),
                _ => sample[..16].ToArray(),
            };

            BinaryPrimitives.WriteUInt32BigEndian(sizes.Fields.AsSpan(4), (uint)table.Sample.Length);
            sizes.Fields = sizes.Fields.AsSpan(0, 12).ToArray();
        }

        top.Add(new Box("mdat"));
        return top;
    }

    private static byte[] Serialize(List<Box> top)
    {
        List<Box> tables = top.Single(b => b.Type == "moov").Boxes
            .Where(b => b.Type == "trak")
            .Select(t => t.Child("mdia").Child("minf").Child("stbl"))
            .ToList();

        Box data = top.Single(b => b.Type == "mdat");
        data.Fields = tables.SelectMany(t => t.Sample).ToArray();

        long offset = top.TakeWhile(b => b != data).Sum(b => b.Length) + 8;
        foreach (Box table in tables)
        {
            BinaryPrimitives.WriteUInt64BigEndian(table.Child("co64").Fields.AsSpan(8), (ulong)offset);
            offset += table.Sample.Length;
        }

        using MemoryStream stream = new();
        foreach (Box box in top)
        {
            box.WriteTo(stream);
        }

        return stream.ToArray();
    }

    // The first 16 bytes of THMB and PRVW are their headers (canon_cr3 readme). Nothing reads what follows.
    private static void ReplaceImage(Box box) => box.Fields = [.. box.Fields.AsSpan(0, 16), .. TinyJpeg()];

    private static byte[] TinyJpeg()
    {
        using Image<Rgb24> image = new(16, 8);
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                image[x, y] = new Rgb24((byte)(x * 16), (byte)(y * 31), (byte)((x ^ y) * 8));
            }
        }

        using MemoryStream stream = new();
        image.Save(stream, new JpegEncoder());
        return stream.ToArray();
    }

    // Records of a 32-bit length, a 16-bit type and 6 more bytes. Those of types 7, 8 and 9 hold blocks of a 32-bit
    // length, a 32-bit tag and a TIFF structure (Cr3TimedMetadata).
    private static byte[] ShrinkTimedMetadata(ReadOnlySpan<byte> sample, (short Version, int Count)? colorData)
    {
        using MemoryStream result = new();
        while (!sample.IsEmpty)
        {
            int length = BinaryPrimitives.ReadInt32LittleEndian(sample);
            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(sample[4..]);
            byte[] record = sample[..length].ToArray();
            if (type is 7 or 8 or 9)
            {
                using MemoryStream blocks = new();
                blocks.Write(record, 0, 12);
                for (int at = 12; at < length;)
                {
                    int blockLength = BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(at));
                    uint tag = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(at + 4));
                    byte[] tiff = record.AsSpan(at + 8, blockLength - 8).ToArray();
                    if (tag == MakerNoteBlockTag)
                    {
                        tiff = ShrinkMakerNote(tiff, colorData);
                    }

                    byte[] header = record.AsSpan(at, 8).ToArray();
                    BinaryPrimitives.WriteInt32LittleEndian(header, tiff.Length + 8);
                    blocks.Write(header);
                    blocks.Write(tiff);
                    at += blockLength;
                }

                record = blocks.ToArray();
                BinaryPrimitives.WriteInt32LittleEndian(record, record.Length);
            }

            result.Write(record);
            sample = sample[length..];
        }

        return result.ToArray();
    }

    // A little-endian TIFF structure of one directory, rebuilt with the long values cut.
    private static byte[] ShrinkMakerNote(byte[] block, (short Version, int Count)? colorData)
    {
        int directory = BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(4));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(directory));
        byte[] header = new byte[8 + 2 + (count * 12) + 4];
        "II*\0"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), (ushort)count);

        using MemoryStream values = new();
        for (int i = 0; i < count; i++)
        {
            Span<byte> entry = header.AsSpan(10 + (i * 12), 12);
            block.AsSpan(directory + 2 + (i * 12), 12).CopyTo(entry);
            ushort tag = BinaryPrimitives.ReadUInt16LittleEndian(entry);
            int size = TypeSize(BinaryPrimitives.ReadUInt16LittleEndian(entry[2..]));
            long length = (long)BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]) * size;
            if (length <= 4)
            {
                continue;
            }

            long max = tag switch
            {
                ColorDataTag => MaxColorDataBytes,
                SensorInfoTag => length,
                _ => MaxOtherValueBytes,
            };
            byte[] value = block.AsSpan(BinaryPrimitives.ReadInt32LittleEndian(entry[8..]), (int)Math.Min(length, max)).ToArray();
            if (tag == ColorDataTag && colorData is { } variant)
            {
                BinaryPrimitives.WriteInt16LittleEndian(value, variant.Version);
                if (variant.Count > 0)
                {
                    value = value.AsSpan(0, variant.Count * sizeof(ushort)).ToArray();
                }
            }

            BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], (uint)(value.Length / size));
            if (value.Length <= 4)
            {
                entry[8..].Clear();
                value.CopyTo(entry[8..]);
                continue;
            }

            BinaryPrimitives.WriteInt32LittleEndian(entry[8..], header.Length + (int)values.Length);
            values.Write(value);
        }

        return [.. header, .. values.ToArray()];
    }

    // TIFF 6.0, "Types", and type 13, IFD, of the Adobe PageMaker 6.0 TIFF technical notes.
    private static int TypeSize(ushort type) => type switch
    {
        3 or 8 => 2,
        4 or 9 or 11 or 13 => 4,
        5 or 10 or 12 => 8,
        _ => 1,
    };

    private static void SetVersion(List<Box> top, string version)
        => top.Single(b => b.Type == "moov").Child("uuid", CanonUuid).Child("CNCV").Fields = Encoding.ASCII.GetBytes(version);

    private static Box RawHeader(List<Box> top)
        => top.Single(b => b.Type == "moov").Boxes
            .Where(b => b.Type == "trak")
            .SelectMany(t => t.Child("mdia").Child("minf").Child("stbl").Child("stsd").Boxes)
            .SelectMany(e => e.Boxes)
            .First(b => b.Type == "CMP1");

    // A box of ISO/IEC 14496-12: its own fields, then its children. Cr3Container cites the lengths of the fields.
    private sealed class Box
    {
        public Box(string type) => this.Type = type;

        public string Type { get; }

        public byte[] Fields { get; set; } = [];

        public List<Box> Boxes { get; private set; } = [];

        public byte[] Sample { get; set; }

        public string Uuid => this.Type == "uuid" ? Convert.ToHexStringLower(this.Fields.AsSpan(0, 16)) : null;

        public long Length => 8 + this.Fields.Length + this.Boxes.Sum(b => b.Length);

        public Box Child(string type, string uuid = null) => this.Boxes.Single(b => b.Type == type && (uuid is null || b.Uuid == uuid));

        // Reads the boxes that hold the boxes the reader looks at. It leaves out free boxes and the payload of mdat.
        public static List<Box> ReadAll(byte[] file, long start, long end)
        {
            List<Box> boxes = [];
            while (start < end)
            {
                ulong size = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan((int)start));
                Box box = new(Encoding.ASCII.GetString(file, (int)start + 4, 4));
                int header = 8;
                if (size == 1)
                {
                    size = BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan((int)start + 8));
                    header = 16;
                }

                long payload = start + header;
                long next = start + (long)size;
                if (box.Type != "mdat")
                {
                    int fields = box.FieldsLength(file, payload);
                    long children = fields < 0 ? next : payload + fields;
                    box.Fields = file.AsSpan((int)payload, (int)(children - payload)).ToArray();
                    box.Boxes = ReadAll(file, children, next);
                }

                if (box.Type != "free")
                {
                    boxes.Add(box);
                }

                start = next;
            }

            return boxes;
        }

        public void WriteTo(Stream stream)
        {
            Span<byte> header = stackalloc byte[8];
            BinaryPrimitives.WriteUInt32BigEndian(header, checked((uint)this.Length));
            Encoding.ASCII.GetBytes(this.Type, header[4..]);
            stream.Write(header);
            stream.Write(this.Fields);
            foreach (Box box in this.Boxes)
            {
                box.WriteTo(stream);
            }
        }

        // The length of the box's fields before its children, or -1 when it has no children.
        private int FieldsLength(byte[] file, long payload) => this.Type switch
        {
            "moov" or "trak" or "mdia" or "minf" or "stbl" => 0,
            "CDI1" => 4,
            "stsd" => 8,
            "CRAW" => 82,
            "uuid" => Convert.ToHexStringLower(file.AsSpan((int)payload, 16)) switch
            {
                string u when u == CanonUuid => 16,
                string u when u == PreviewUuid => 24,
                _ => -1,
            },
            _ => -1,
        };
    }
}
