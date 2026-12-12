// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// What the CR2 container says about the raw image: where its lossless JPEG lies in the file, how it is
/// sliced, and how the sensor is laid out. Reading it decodes no image data.
/// </summary>
internal sealed class Cr2Container
{
    // libopenraw, "Canon CR2" format page: "The CFA data is in IFD3", the fourth directory of the chain.
    private const int RawIfdIndex = 3;

    // ExifTool EXIF tags: 0xC640 RawImageSegmentation and 0xC5E0 CR2CFAPattern.
    private const ushort SlicesTag = 0xC640;
    private const ushort CfaPatternTag = 0xC5E0;

    // ExifTool Canon tags: 0x00E0 SensorInfo.
    private const ushort SensorInfoTag = 0x00E0;

    private const int MaxMakerNoteLength = 1 << 20;

    private const int IfdEntrySize = 12;

    private const ushort ShortType = 3;

    private Cr2Container(long rawStripOffset, long rawStripLength, Cr2Slices slices, Cr2SensorInfo sensorInfo, CfaPattern cfaPattern, int leadingSampleCount)
    {
        this.LeadingSampleCount = leadingSampleCount;
        this.RawStripOffset = rawStripOffset;
        this.RawStripLength = rawStripLength;
        this.Slices = slices;
        this.SensorInfo = sensorInfo;
        this.CfaPattern = cfaPattern;
    }

    /// <summary>
    /// Gets the offset in the file of the raw strip, which holds the raw image as one lossless JPEG.
    /// </summary>
    public long RawStripOffset { get; }

    /// <summary>
    /// Gets the length in bytes of the raw strip. The strip lies inside the file.
    /// </summary>
    public long RawStripLength { get; }

    /// <summary>
    /// Gets the slices of the raw image. Whether they tile the image depends on the lossless JPEG frame,
    /// so the reader of the raw strip checks it.
    /// </summary>
    public Cr2Slices Slices { get; }

    /// <summary>
    /// Gets the sensor size and the active area.
    /// </summary>
    public Cr2SensorInfo SensorInfo { get; }

    /// <summary>
    /// Gets the CFA pattern, named from the active area's top-left photosite.
    /// </summary>
    public CfaPattern CfaPattern { get; }

    /// <summary>
    /// Gets the number of samples the raw image holds before the sensor's first photosite.
    /// </summary>
    public int LeadingSampleCount { get; }

    /// <summary>
    /// Reads the container of a CR2 file.
    /// </summary>
    /// <param name="stream">The stream, whose start is the start of the file.</param>
    /// <param name="allocator">The allocator for the directory values.</param>
    /// <returns>The container.</returns>
    /// <exception cref="InvalidImageContentException">The file is not a valid CR2 file.</exception>
    public static Cr2Container Read(Stream stream, MemoryAllocator allocator)
    {
        Span<byte> header = stackalloc byte[Cr2Constants.HeaderSize];
        stream.Position = 0;
        if (stream.Read(header) != header.Length || !Cr2ImageFormatDetector.IsCr2(header))
        {
            throw new InvalidImageContentException("Invalid CR2 file header.");
        }

        stream.Position = 0;
        List<ExifProfile> directories;
        try
        {
            directories = new DirectoryReader(stream, allocator).Read().ToList();
        }
        catch (ImageFormatException ex) when (ex is not InvalidImageContentException)
        {
            throw new InvalidImageContentException(ex.Message, ex);
        }

        if (directories.Count <= RawIfdIndex)
        {
            throw new InvalidImageContentException("CR2 file has no raw image directory.");
        }

        ExifProfile rawDirectory = directories[RawIfdIndex];
        (long stripOffset, long stripLength) = ReadRawStrip(rawDirectory, stream.Length);
        Cr2SensorInfo sensorInfo = ReadSensorInfo(directories[0], stream);
        Cr2Slices slices = ReadSlices(rawDirectory, sensorInfo.SensorSize.Width);
        CfaPattern cfaPattern = ReadCfaPattern(rawDirectory, sensorInfo.ActiveArea);

        return new Cr2Container(stripOffset, stripLength, slices, sensorInfo, cfaPattern, GetLeadingSampleCount(directories[0]));
    }

    /// <summary>
    /// The EOS-1D Mark III sample settles this. Read as every other sample is, each row of its mosaic starts
    /// two photosites late: columns 0 and 1 hold the right end of the row above, where every other sample
    /// has masked photosites. LibRaw 0.22.3's <c>unprocessed_raw</c> writes the mosaic two photosites
    /// earlier, with zeros for its last two. No tag in the file tells this camera apart, so the model does.
    /// </summary>
    private static int GetLeadingSampleCount(ExifProfile firstDirectory)
        => firstDirectory.GetValue(ExifTag.Model)?.Value == "Canon EOS-1D Mark III" ? 2 : 0;

    private static (long Offset, long Length) ReadRawStrip(ExifProfile rawDirectory, long fileLength)
    {
        if (!TryGetIntegers(rawDirectory, (ushort)ExifTagValue.StripOffsets, out uint[] offsets) || offsets.Length != 1
            || !TryGetIntegers(rawDirectory, (ushort)ExifTagValue.StripByteCounts, out uint[] lengths) || lengths.Length != 1)
        {
            throw new InvalidImageContentException("CR2 raw image directory does not name exactly one strip.");
        }

        long offset = offsets[0];
        long length = lengths[0];
        if (length == 0 || offset + length > fileLength)
        {
            throw new InvalidImageContentException(
                $"CR2 raw strip of {length} bytes at offset {offset} does not lie inside the {fileLength} byte file.");
        }

        return (offset, length);
    }

    private static Cr2Slices ReadSlices(ExifProfile rawDirectory, int sensorWidth)
    {
        Cr2Slices slices = Cr2Slices.Single(sensorWidth);
        if (TryGetIntegers(rawDirectory, SlicesTag, out uint[] values))
        {
            if (values.Length != 3 || values.Any(x => x > ushort.MaxValue))
            {
                throw new InvalidImageContentException("CR2 slices tag does not hold three 16-bit values.");
            }

            slices = new Cr2Slices((int)values[0], (int)values[1], (int)values[2]);
        }

        return slices;
    }

    private static CfaPattern ReadCfaPattern(ExifProfile rawDirectory, Rectangle activeArea)
    {
        if (!TryGetIntegers(rawDirectory, CfaPatternTag, out uint[] values) || values.Length != 1)
        {
            throw new InvalidImageContentException("CR2 raw image directory has no CFA pattern.");
        }

        // ExifTool EXIF tags, CR2CFAPattern: 1 is [Red,Green][Green,Blue], 2 is [Blue,Green][Green,Red],
        // 3 is [Green,Blue][Red,Green] and 4 is [Green,Red][Blue,Green]. The samples settle that the tag
        // names the pattern from the sensor's top-left photosite, not the active area's: on each of the 13
        // raw samples, the place the tag calls red is the one that follows the red of the embedded preview,
        // and 6 of them (the 20D and 40D among them) have an active area that starts on an odd row.
        CfaPattern stored = values[0] switch
        {
            1 => CfaPattern.Rggb,
            2 => CfaPattern.Bggr,
            3 => CfaPattern.Gbrg,
            4 => CfaPattern.Grbg,
            _ => throw new InvalidImageContentException($"CR2 CFA pattern {values[0]} is not a Bayer pattern."),
        };

        return stored.Shift(activeArea.Y, activeArea.X);
    }

    private static Cr2SensorInfo ReadSensorInfo(ExifProfile firstDirectory, Stream stream)
    {
        // DirectoryReader reads the Exif sub-directory, which holds the MakerNote, into its parent's values.
        byte[] makerNote = firstDirectory.GetValue(ExifTag.MakerNote)?.Value;
        if (makerNote is null || makerNote.Length > MaxMakerNoteLength)
        {
            throw new InvalidImageContentException("CR2 file has no Canon MakerNote of at most 1 MiB.");
        }

        // The Canon MakerNote is a TIFF directory with no header of its own. A value longer than four
        // bytes lies at an offset from the start of the file: every sample's SensorInfo, read there, matches
        // what ExifTool reports for it.
        ReadOnlySpan<byte> note = makerNote;
        int entryCount = note.Length >= 2 ? BinaryPrimitives.ReadUInt16LittleEndian(note) : 0;
        entryCount = Math.Min(entryCount, (note.Length - 2) / IfdEntrySize);
        for (int i = 0; i < entryCount; i++)
        {
            ReadOnlySpan<byte> entry = note.Slice(2 + (i * IfdEntrySize), IfdEntrySize);
            if (BinaryPrimitives.ReadUInt16LittleEndian(entry) != SensorInfoTag)
            {
                continue;
            }

            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(entry.Slice(2));
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(4));
            long offset = BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(8));
            if (type != ShortType || count < Cr2SensorInfo.MinValueCount)
            {
                break;
            }

            int valueCount = count < Cr2SensorInfo.MaxValueCount ? Cr2SensorInfo.MinValueCount : Cr2SensorInfo.MaxValueCount;
            Span<byte> bytes = stackalloc byte[valueCount * sizeof(ushort)];
            if (offset + bytes.Length > stream.Length)
            {
                break;
            }

            stream.Position = offset;
            if (stream.Read(bytes) != bytes.Length)
            {
                break;
            }

            Span<ushort> values = stackalloc ushort[valueCount];
            for (int v = 0; v < values.Length; v++)
            {
                values[v] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(v * sizeof(ushort)));
            }

            return Cr2SensorInfo.Parse(values);
        }

        throw new InvalidImageContentException("CR2 MakerNote has no valid SensorInfo.");
    }

    private static bool TryGetIntegers(ExifProfile directory, ushort tag, out uint[] values)
    {
        foreach (IExifValue value in directory.Values)
        {
            if ((ushort)value.Tag != tag)
            {
                continue;
            }

            values = value.GetValue() switch
            {
                ushort single => new uint[] { single },
                uint single => new[] { single },
                Number single => new[] { (uint)single },
                ushort[] array => Array.ConvertAll(array, x => (uint)x),
                uint[] array => array,
                Number[] array => Array.ConvertAll(array, x => (uint)x),
                _ => null,
            };

            return values is not null;
        }

        values = null;
        return false;
    }
}
