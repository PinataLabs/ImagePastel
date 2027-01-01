// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Canon;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// What the boxes of a CR3 file say: the raw image, the full-size picture, the sensor's layout and where each
/// block of metadata lies. Reading it reads no image data. Every range lies inside the file.
/// </summary>
internal sealed class Cr3Container
{
    // ExifTool Canon tags: 0x00E0 SensorInfo.
    private const ushort SensorInfoTag = 0x00E0;

    private const int MaxMakerNoteLength = 1 << 20;

    private const int UuidLength = 16;

    // The bytes between the preview's uuid and its PRVW box (the CR3 samples).
    private const int PreviewFieldsLength = 8;

    // A sample description box has a version, flags and an entry count before its entries (ISO/IEC 14496-12).
    private const int SampleDescriptionFieldsLength = 8;

    // Canon's CRAW sample entry has 82 bytes of fields before its child boxes, with the width and height at
    // bytes 24 and 26 (canon_cr3 readme, "CRAW"; the CR3 samples).
    private const int CrawFieldsLength = 82;
    private const int CrawSizeOffset = 24;

    // canon_cr3 readme, "CMP1": 4 bytes, then the 0x30 bytes that the second of them states.
    private const int Cmp1FieldsLength = 4 + 0x30;

    // The CDI1 box has a version and flags before the IAD1 box it holds (the CR3 samples).
    private const int Cdi1FieldsLength = 4;

    // canon_cr3 readme, "IAD1": the 16-bit value at byte 10 is 2 in the box of a full-size image and 0 in the
    // box of a small one. The CR3 samples agree.
    private const int Iad1KindOffset = 10;
    private const int Iad1FullImage = 2;

    private static readonly byte[] CanonUuid = { 0x85, 0xC0, 0xB6, 0x87, 0x82, 0x0F, 0x11, 0xE0, 0x81, 0x11, 0xF4, 0xCE, 0x46, 0x2B, 0x6A, 0x48 };

    private static readonly byte[] XmpUuid = { 0xBE, 0x7A, 0xCF, 0xCB, 0x97, 0xA9, 0x42, 0xE8, 0x9C, 0x71, 0x99, 0x94, 0x91, 0xE3, 0xAF, 0xAC };

    private static readonly byte[] PreviewUuid = { 0xEA, 0xF4, 0x2B, 0x5E, 0x1C, 0x98, 0x4B, 0x88, 0xB9, 0xFB, 0xB7, 0xDC, 0x40, 0x6E, 0x4D, 0x16 };

    private Cr3Container(Cr3RawImage rawImage, Cr3Picture picture, CanonSensorInfo sensorInfo)
    {
        this.RawImage = rawImage;
        this.Picture = picture;
        this.SensorInfo = sensorInfo;
    }

    /// <summary>
    /// Gets the full-size raw image. A Dual Pixel file has a second one, which is not listed here.
    /// </summary>
    public Cr3RawImage RawImage { get; }

    /// <summary>
    /// Gets the full-size picture.
    /// </summary>
    public Cr3Picture Picture { get; }

    /// <summary>
    /// Gets the sensor size, which is <see cref="Cr3RawImage.Size"/>, and the active area.
    /// </summary>
    public CanonSensorInfo SensorInfo { get; }

    /// <summary>
    /// Gets the CMT1 block, a TIFF structure that holds IFD0.
    /// </summary>
    public Cr3Range? Ifd0Block { get; private set; }

    /// <summary>
    /// Gets the CMT2 block, a TIFF structure that holds the Exif directory.
    /// </summary>
    public Cr3Range? ExifBlock { get; private set; }

    /// <summary>
    /// Gets the CMT3 block, a TIFF structure that holds the Canon MakerNote.
    /// </summary>
    public Cr3Range MakerNoteBlock { get; private set; }

    /// <summary>
    /// Gets the CMT4 block, a TIFF structure that holds the GPS directory.
    /// </summary>
    public Cr3Range? GpsBlock { get; private set; }

    /// <summary>
    /// Gets the XMP packet.
    /// </summary>
    public Cr3Range? Xmp { get; private set; }

    /// <summary>
    /// Gets the sample of the CTMD track, which holds the timed metadata records.
    /// </summary>
    public Cr3Range? TimedMetadata { get; private set; }

    /// <summary>
    /// Gets the payload of the PRVW box, a smaller preview after its header.
    /// </summary>
    public Cr3Range? Preview { get; private set; }

    /// <summary>
    /// Gets the payload of the THMB box, a thumbnail after its header.
    /// </summary>
    public Cr3Range? Thumbnail { get; private set; }

    /// <summary>
    /// Reads the container of a CR3 file.
    /// </summary>
    /// <param name="stream">A seekable stream, whose start is the start of the file.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The container.</returns>
    /// <exception cref="InvalidImageContentException">The file is not a valid CR3 file.</exception>
    /// <exception cref="InvalidMemoryOperationException">The raw image has more than 2^28 photosites.</exception>
    /// <exception cref="NotSupportedException">The file is a Canon RAW movie, a RAW burst or a frame taken from one.</exception>
    public static Cr3Container Read(Stream stream, CancellationToken cancellationToken)
    {
        var reader = new Cr3BoxReader(stream, cancellationToken);
        List<Cr3Box> top = reader.ReadChildren(reader.File);
        CheckFileType(reader, top);

        List<Cr3Box> movie = reader.ReadChildren(Cr3BoxReader.Single(top, Cr3BoxType.Moov));
        Cr3Box canonBox = FindUuid(reader, movie, CanonUuid)
            ?? throw new InvalidImageContentException("CR3 file has no Canon box in its movie box.");
        List<Cr3Box> canon = reader.ReadChildren(canonBox, UuidLength);
        CheckSinglePhoto(reader, canon);

        var tracks = new TrackScan();
        foreach (Cr3Box box in movie)
        {
            if (box.Type == Cr3BoxType.Trak)
            {
                ReadTrack(reader, box, tracks);
            }
        }

        Cr3RawImage rawImage = tracks.RawImage
            ?? throw new InvalidImageContentException("CR3 file has no track with a full-size raw image.");
        Cr3Picture picture = tracks.Picture
            ?? throw new InvalidImageContentException("CR3 file has no track with a full-size picture.");

        Cr3Box makerNote = Cr3BoxReader.Single(canon, Cr3BoxType.Cmt3);
        CanonSensorInfo sensorInfo = ReadSensorInfo(reader, makerNote);

        // Every CR3 sample agrees.
        if (sensorInfo.SensorSize != rawImage.Size)
        {
            throw new InvalidImageContentException(
                $"CR3 SensorInfo gives a {sensorInfo.SensorSize.Width}x{sensorInfo.SensorSize.Height} sensor, but the raw image is {rawImage.Size.Width}x{rawImage.Size.Height}.");
        }

        var container = new Cr3Container(rawImage, picture, sensorInfo)
        {
            Ifd0Block = Cr3BoxReader.SingleOrNone(canon, Cr3BoxType.Cmt1)?.Payload,
            ExifBlock = Cr3BoxReader.SingleOrNone(canon, Cr3BoxType.Cmt2)?.Payload,
            MakerNoteBlock = makerNote.Payload,
            GpsBlock = Cr3BoxReader.SingleOrNone(canon, Cr3BoxType.Cmt4)?.Payload,
            Thumbnail = Cr3BoxReader.SingleOrNone(canon, Cr3BoxType.Thmb)?.Payload,
            TimedMetadata = tracks.TimedMetadata,
        };

        if (FindUuid(reader, top, XmpUuid) is { } xmp)
        {
            container.Xmp = new Cr3Range(xmp.Payload.Offset + UuidLength, xmp.Payload.Length - UuidLength);
        }

        if (FindUuid(reader, top, PreviewUuid) is { } preview)
        {
            List<Cr3Box> children = reader.ReadChildren(preview, UuidLength + PreviewFieldsLength);
            container.Preview = Cr3BoxReader.Single(children, Cr3BoxType.Prvw).Payload;
        }

        return container;
    }

    /// <summary>
    /// Reads the bytes of the full-size picture. The stream that the container was read from must be open.
    /// </summary>
    /// <param name="stream">The stream of the file.</param>
    /// <param name="allocator">The allocator for the buffer.</param>
    /// <returns>The coded picture, which is not decoded. The caller disposes it.</returns>
    /// <exception cref="InvalidImageContentException">The picture is too long to read, or the file ends first.</exception>
    /// <exception cref="InvalidMemoryOperationException">The picture exceeds the allocation limit.</exception>
    public IMemoryOwner<byte> ReadPicture(Stream stream, MemoryAllocator allocator)
        => this.Picture.Data.ReadBytes(stream, allocator);

    private static void CheckFileType(Cr3BoxReader reader, List<Cr3Box> top)
    {
        Span<byte> brand = stackalloc byte[4];
        if (top.Count > 0 && top[0].Type == Cr3BoxType.Ftyp)
        {
            reader.Read(top[0], 0, brand);
        }

        if (!brand.SequenceEqual(Cr3Constants.MajorBrand))
        {
            throw new InvalidImageContentException("Invalid CR3 file header.");
        }
    }

    // canon_cr3 readme, "CNCV": a CRM movie names itself CanonCRM there and a CR3 file CanonCR3. It gives one
    // value for a RAW burst roll.
    private static void CheckSinglePhoto(Cr3BoxReader reader, List<Cr3Box> canon)
    {
        Cr3Box version = Cr3BoxReader.Single(canon, Cr3BoxType.Cncv);
        Span<byte> name = stackalloc byte[Cr3Constants.BurstRollVersion.Length];
        name = name.Slice(0, (int)Math.Min(name.Length, version.Payload.Length));
        reader.Read(version, 0, name);
        if (name.StartsWith(Cr3Constants.MovieVersionPrefix))
        {
            throw new NotSupportedException("This is a Canon RAW movie (CRM). Only CR3 photos are read.");
        }

        if (name.SequenceEqual(Cr3Constants.BurstRollVersion))
        {
            throw new NotSupportedException("This is a Canon RAW burst, which holds several pictures. Only single CR3 photos are read.");
        }
    }

    private static Cr3Box? FindUuid(Cr3BoxReader reader, List<Cr3Box> boxes, byte[] uuid)
    {
        Cr3Box? found = null;
        Span<byte> value = stackalloc byte[UuidLength];
        foreach (Cr3Box box in boxes)
        {
            if (box.Type != Cr3BoxType.Uuid)
            {
                continue;
            }

            reader.Read(box, 0, value);
            if (!value.SequenceEqual(uuid))
            {
                continue;
            }

            if (found is not null)
            {
                throw new InvalidImageContentException("CR3 file has the same uuid box twice.");
            }

            found = box;
        }

        return found;
    }

    private static void ReadTrack(Cr3BoxReader reader, Cr3Box track, TrackScan tracks)
    {
        Cr3Box media = Cr3BoxReader.Single(reader.ReadChildren(track), Cr3BoxType.Mdia);
        Cr3Box information = Cr3BoxReader.Single(reader.ReadChildren(media), Cr3BoxType.Minf);
        List<Cr3Box> tables = reader.ReadChildren(Cr3BoxReader.Single(reader.ReadChildren(information), Cr3BoxType.Stbl));

        Cr3Range sample = ReadSample(reader, tables);
        List<Cr3Box> entries = reader.ReadChildren(Cr3BoxReader.Single(tables, Cr3BoxType.Stsd), SampleDescriptionFieldsLength);
        if (entries.Count != 1)
        {
            throw new InvalidImageContentException("CR3 track does not have exactly one sample description.");
        }

        Cr3Box entry = entries[0];
        if (entry.Type == Cr3BoxType.Ctmd)
        {
            if (tracks.TimedMetadata is not null)
            {
                throw new InvalidImageContentException("CR3 file has two timed metadata tracks.");
            }

            tracks.TimedMetadata = sample;
        }
        else if (entry.Type == Cr3BoxType.Craw)
        {
            ReadImageEntry(reader, entry, sample, tracks);
        }
    }

    // Every track of every CR3 sample holds one sample. The "stsz" and "co64" layouts: ISO/IEC 14496-12.
    private static Cr3Range ReadSample(Cr3BoxReader reader, List<Cr3Box> tables)
    {
        Cr3Box sizes = Cr3BoxReader.Single(tables, Cr3BoxType.Stsz);
        Span<byte> fields = stackalloc byte[16];
        reader.Read(sizes, 0, fields.Slice(0, 12));
        uint length = BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(4));
        uint count = BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(8));
        if (count != 1)
        {
            throw new InvalidImageContentException($"CR3 track has {count} samples, not one.");
        }

        // A size of 0 for all samples means that the box lists each sample's size.
        if (length == 0)
        {
            reader.Read(sizes, 12, fields.Slice(0, 4));
            length = BinaryPrimitives.ReadUInt32BigEndian(fields);
        }

        reader.Read(Cr3BoxReader.Single(tables, Cr3BoxType.Co64), 0, fields);
        if (BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(4)) != 1)
        {
            throw new InvalidImageContentException("CR3 track does not have exactly one chunk.");
        }

        return reader.GetSampleRange(BinaryPrimitives.ReadUInt64BigEndian(fields.Slice(8)), length);
    }

    private static void ReadImageEntry(Cr3BoxReader reader, Cr3Box entry, Cr3Range sample, TrackScan tracks)
    {
        List<Cr3Box> children = reader.ReadChildren(entry, CrawFieldsLength);
        if (Cr3BoxReader.SingleOrNone(children, Cr3BoxType.Cmp1) is { } header)
        {
            Cr3RawImage image = ReadRawImage(reader, header, sample);
            if (IsFullImage(reader, Cr3BoxReader.Single(children, Cr3BoxType.Cdi1)))
            {
                // The first of a Dual Pixel file's two is the normal picture (canon_cr3 readme).
                tracks.RawImage ??= image;
            }

            return;
        }

        bool jpeg = Cr3BoxReader.SingleOrNone(children, Cr3BoxType.Jpeg) is not null;
        if (!jpeg && Cr3BoxReader.SingleOrNone(children, Cr3BoxType.Hevc) is null)
        {
            return;
        }

        if (tracks.Picture is not null)
        {
            throw new InvalidImageContentException("CR3 file has two tracks with a full-size picture.");
        }

        Span<byte> size = stackalloc byte[4];
        reader.Read(entry, CrawSizeOffset, size);
        int width = BinaryPrimitives.ReadUInt16BigEndian(size);
        int height = BinaryPrimitives.ReadUInt16BigEndian(size.Slice(2));
        if (width == 0 || height == 0)
        {
            throw new InvalidImageContentException("CR3 full-size picture is empty.");
        }

        tracks.Picture = new Cr3Picture(jpeg ? Cr3PictureCodec.Jpeg : Cr3PictureCodec.Hevc, new Size(width, height), sample);
    }

    private static bool IsFullImage(Cr3BoxReader reader, Cr3Box cdi1)
    {
        Cr3Box iad1 = Cr3BoxReader.Single(reader.ReadChildren(cdi1, Cdi1FieldsLength), Cr3BoxType.Iad1);
        Span<byte> kind = stackalloc byte[2];
        reader.Read(iad1, Iad1KindOffset, kind);
        return BinaryPrimitives.ReadUInt16BigEndian(kind) == Iad1FullImage;
    }

    // ExifTool Canon tags, CMP1, and the canon_cr3 readme, "CMP1": after 4 bytes, a 16-bit version and 2 more
    // bytes, then the image and tile sizes as 32-bit values, the bits per sample, a byte with the plane count
    // above the CFA layout, and a byte with the encoding type above the wavelet levels. A byte with flags for tiles,
    // the length of the headers in front of the image, a 32-bit value whose top bit says that more fields follow, and
    // four 32-bit values, one for each plane, come after them.
    private static Cr3RawImage ReadRawImage(Cr3BoxReader reader, Cr3Box header, Cr3Range sample)
    {
        Span<byte> fields = stackalloc byte[Cmp1FieldsLength];
        reader.Read(header, 0, fields);
        uint width = BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(8));
        uint height = BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(12));
        uint tileWidth = BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(16));
        uint tileHeight = BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(20));
        int bitsPerSample = fields[24];
        int planes = fields[25] >> 4;
        int layout = fields[25] & 15;
        int encodingType = fields[26] >> 4;
        int waveletLevels = fields[26] & 15;

        if ((ulong)width * height > (ulong)Cr3Constants.MaxMosaicPixels)
        {
            throw new InvalidMemoryOperationException(
                $"The CR3 sensor of {width}x{height} exceeds {Cr3Constants.MaxMosaicPixels} photosites.");
        }

        // canon_cr3 readme, "CMP1": the encoding type is 0 for RAW and C-RAW, and 3 for a frame taken from a
        // RAW burst roll. Every CR3 sample has 0.
        if (encodingType == 3)
        {
            throw new NotSupportedException("This CR3 file is a frame taken from a Canon RAW burst, whose encoding is not supported.");
        }

        if (encodingType != 0)
        {
            throw new InvalidImageContentException($"CR3 raw image has the unknown encoding type {encodingType}.");
        }

        if (width == 0 || height == 0 || tileWidth == 0 || tileHeight == 0 || tileWidth > width || tileHeight > height)
        {
            throw new InvalidImageContentException($"CR3 raw image of {width}x{height} with {tileWidth}x{tileHeight} tiles is not valid.");
        }

        // Every CR3 sample has four planes, one for each place of the 2x2 CFA block.
        if (planes != 4 || bitsPerSample is < 1 or > 16)
        {
            throw new InvalidImageContentException($"CR3 raw image has {planes} planes of {bitsPerSample} bits.");
        }

        CfaPattern cfaPattern = layout switch
        {
            0 => CfaPattern.Rggb,
            1 => CfaPattern.Grbg,
            2 => CfaPattern.Gbrg,
            3 => CfaPattern.Bggr,
            _ => throw new InvalidImageContentException($"CR3 CFA layout {layout} is not a Bayer pattern."),
        };

        return new Cr3RawImage(
            new Size((int)width, (int)height),
            new Size((int)tileWidth, (int)tileHeight),
            bitsPerSample,
            cfaPattern,
            waveletLevels,
            GetForm(fields, waveletLevels, hasTiles: tileWidth < width),
            BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(28)),
            sample);
    }

    // docs/cr3/crx.md, entries 4 and 32.
    private static CrxForm GetForm(ReadOnlySpan<byte> fields, int waveletLevels, bool hasTiles)
    {
        const uint EveryPlane = 0x01010000;
        if (BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(32)) != 0
            || BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(36)) != EveryPlane
            || BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(40)) != EveryPlane
            || BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(44)) != EveryPlane
            || BinaryPrimitives.ReadUInt32BigEndian(fields.Slice(48)) != EveryPlane)
        {
            return CrxForm.Unknown;
        }

        ulong version = BinaryPrimitives.ReadUInt64BigEndian(fields);
        byte tileFlags = fields[27];
        return (version, waveletLevels) switch
        {
            (0xFF00003001000000, 0) when tileFlags == 0 => CrxForm.Lossless,
            (0xFF00003001000000, CrxWaveletPlaneDecoder.Levels) when tileFlags == (hasTiles ? 0x80 : 0) => CrxForm.FixedQuantizer,
            (0xFF10003002000000, CrxWaveletPlaneDecoder.Levels) when tileFlags == 0 => CrxForm.QuantizerMap,
            _ => CrxForm.Unknown,
        };
    }

    private static CanonSensorInfo ReadSensorInfo(Cr3BoxReader reader, Cr3Box makerNoteBox)
    {
        var makerNote = CanonMakerNote.ReadTiffBlock(reader.ReadPayload(makerNoteBox, MaxMakerNoteLength));
        Span<ushort> values = stackalloc ushort[CanonSensorInfo.MaxValueCount];
        if (!makerNote.TryReadShorts(SensorInfoTag, values, out int count) || count < CanonSensorInfo.MinValueCount)
        {
            throw new InvalidImageContentException("CR3 MakerNote has no valid SensorInfo.");
        }

        return CanonSensorInfo.Parse(values.Slice(0, count < CanonSensorInfo.MaxValueCount ? CanonSensorInfo.MinValueCount : CanonSensorInfo.MaxValueCount));
    }

    private sealed class TrackScan
    {
        public Cr3RawImage RawImage { get; set; }

        public Cr3Picture Picture { get; set; }

        public Cr3Range? TimedMetadata { get; set; }
    }
}
