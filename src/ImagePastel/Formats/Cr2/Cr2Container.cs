// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using PinataLabs.ImagePastel.Formats.Canon;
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

    private const long MaxExifLength = 64L << 20;

    private Cr2Container(
        long rawStripOffset,
        long rawStripLength,
        Cr2FrameHeader frameHeader,
        Cr2Slices slices,
        CanonSensorInfo sensorInfo,
        CfaPattern cfaPattern,
        int leadingSampleCount)
    {
        this.LeadingSampleCount = leadingSampleCount;
        this.RawStripOffset = rawStripOffset;
        this.RawStripLength = rawStripLength;
        this.FrameHeader = frameHeader;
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
    /// Gets the frame header of the raw strip's lossless JPEG.
    /// </summary>
    public Cr2FrameHeader FrameHeader { get; }

    /// <summary>
    /// Gets the first directory of the file with the values of its Exif sub-directory, which include the
    /// MakerNote. It is at most 64 MiB.
    /// </summary>
    public ExifProfile ExifProfile { get; private set; }

    /// <summary>
    /// Gets the as-shot white balance as red, green and blue multipliers with green as 1, or all 1 when
    /// <see cref="WhiteBalanceSource"/> is <see cref="Cr2WhiteBalanceSource.Fallback"/>.
    /// </summary>
    public Vector3 AsShotWhiteBalance { get; private set; } = Vector3.One;

    /// <summary>
    /// Gets where <see cref="AsShotWhiteBalance"/> comes from.
    /// </summary>
    public Cr2WhiteBalanceSource WhiteBalanceSource { get; private set; } = Cr2WhiteBalanceSource.Fallback;

    /// <summary>
    /// Gets the offset in the file of the embedded preview JPEG, or 0 when the first directory names none.
    /// Neither it nor <see cref="PreviewLength"/> is checked against the file until the preview is read.
    /// </summary>
    public long PreviewOffset { get; private set; }

    /// <summary>
    /// Gets the length in bytes of the embedded preview JPEG, or 0 when the first directory names none.
    /// </summary>
    public long PreviewLength { get; private set; }

    /// <summary>
    /// Gets the slices of the raw image. Whether they tile the image depends on the lossless JPEG frame,
    /// so the reader of the raw strip checks it.
    /// </summary>
    public Cr2Slices Slices { get; }

    /// <summary>
    /// Gets the sensor size and the active area.
    /// </summary>
    public CanonSensorInfo SensorInfo { get; }

    /// <summary>
    /// Gets the CFA pattern, named from the active area's top-left photosite.
    /// </summary>
    public CfaPattern CfaPattern { get; }

    /// <summary>
    /// Gets the number of samples the raw image holds before the sensor's first photosite.
    /// </summary>
    public int LeadingSampleCount { get; }

    private CanonMakerNote MakerNote { get; set; }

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
        List<ExifProfile> directories = new DirectoryReader(stream, allocator, MaxExifLength).Read().ToList();

        if (directories.Count <= RawIfdIndex)
        {
            throw new InvalidImageContentException("CR2 file has no raw image directory.");
        }

        ExifProfile firstDirectory = directories[0];
        ExifProfile rawDirectory = directories[RawIfdIndex];
        CheckExifLength(firstDirectory);
        (long stripOffset, long stripLength) = ReadRawStrip(rawDirectory, stream.Length);
        Cr2FrameHeader frameHeader = Cr2FrameHeader.Read(stream, stripOffset, stripLength);
        var makerNote = CanonMakerNote.Read(firstDirectory, stream);
        CanonSensorInfo sensorInfo = ReadSensorInfo(makerNote);
        Cr2Slices slices = ReadSlices(rawDirectory, sensorInfo.SensorSize.Width);
        CfaPattern cfaPattern = ReadCfaPattern(rawDirectory, sensorInfo.ActiveArea);

        var container = new Cr2Container(stripOffset, stripLength, frameHeader, slices, sensorInfo, cfaPattern, GetLeadingSampleCount(firstDirectory))
        {
            ExifProfile = firstDirectory,
            MakerNote = makerNote,
        };

        if (CanonColorData.Read(makerNote).AsShotWhiteBalance is { } whiteBalance)
        {
            container.AsShotWhiteBalance = whiteBalance;
            container.WhiteBalanceSource = Cr2WhiteBalanceSource.AsShot;
        }

        // ExifTool names the first directory's strip PreviewImageStart and PreviewImageLength: the sample
        // files' preview JPEG lies there, and its bytes hash to what ExifTool's -b -PreviewImage writes.
        if (TryGetIntegers(firstDirectory, (ushort)ExifTagValue.StripOffsets, out uint[] previewOffsets) && previewOffsets.Length == 1
            && TryGetIntegers(firstDirectory, (ushort)ExifTagValue.StripByteCounts, out uint[] previewLengths) && previewLengths.Length == 1)
        {
            container.PreviewOffset = previewOffsets[0];
            container.PreviewLength = previewLengths[0];
        }

        return container;
    }

    /// <summary>
    /// Reads how an sRAW or mRAW file stores its colours. The stream that the container was read from must be open.
    /// </summary>
    /// <returns>The layout and the levels.</returns>
    /// <exception cref="InvalidImageContentException">The levels are missing or zero.</exception>
    /// <exception cref="NotSupportedException">The file does not have a known layout.</exception>
    public Cr2SRawColor ReadSRawColor() => Cr2ColorData.ReadSRawColor(this.MakerNote, this.FrameHeader.Kind);

    /// <summary>
    /// Reads the bytes of the embedded preview JPEG.
    /// </summary>
    /// <param name="stream">The stream of the file.</param>
    /// <param name="allocator">The allocator for the preview's buffer.</param>
    /// <returns>The preview JPEG, which is not decoded. The caller disposes it.</returns>
    /// <exception cref="InvalidImageContentException">The file has no preview, or the preview is not inside the file.</exception>
    public IMemoryOwner<byte> ReadPreview(Stream stream, MemoryAllocator allocator)
    {
        if (this.PreviewLength == 0 || this.PreviewOffset + this.PreviewLength > stream.Length)
        {
            throw new InvalidImageContentException(
                $"CR2 preview of {this.PreviewLength} bytes at offset {this.PreviewOffset} does not lie inside the {stream.Length} byte file.");
        }

        IMemoryOwner<byte> owner = allocator.Allocate<byte>((int)this.PreviewLength);
        try
        {
            Memory<byte> bytes = owner.Memory;
            stream.Position = this.PreviewOffset;
            int read = 0;
            while (read < bytes.Length)
            {
                int count = stream.Read(bytes.Span.Slice(read));
                if (count == 0)
                {
                    throw new InvalidImageContentException("CR2 preview ends before the file does.");
                }

                read += count;
            }

            return owner;
        }
        catch
        {
            owner.Dispose();
            throw;
        }
    }

    // The read budget counts the bytes in the file, but the writer's output differs: an ASCII value that is
    // not valid UTF-8 grows to three bytes per byte. This bounds the length of Exif as it would be written,
    // after the budgeted read, so its cost is bounded too.
    private static void CheckExifLength(ExifProfile exifProfile)
    {
        long length = 0;
        foreach (IExifValue value in exifProfile.Values)
        {
            // The Exif writer skips valueless tags too, and GetLength cannot measure them.
            if (value.GetValue() is null)
            {
                continue;
            }

            length += ExifWriter.GetLength(value);
            if (length > MaxExifLength)
            {
                throw new InvalidImageContentException("CR2 Exif data is longer than 64 MiB.");
            }
        }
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

    private static CanonSensorInfo ReadSensorInfo(CanonMakerNote makerNote)
    {
        Span<ushort> values = stackalloc ushort[CanonSensorInfo.MaxValueCount];
        if (!makerNote.TryReadShorts(SensorInfoTag, values, out int count) || count < CanonSensorInfo.MinValueCount)
        {
            throw new InvalidImageContentException("CR2 MakerNote has no valid SensorInfo.");
        }

        return CanonSensorInfo.Parse(values.Slice(0, count < CanonSensorInfo.MaxValueCount ? CanonSensorInfo.MinValueCount : CanonSensorInfo.MaxValueCount));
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
