// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;

namespace PinataLabs.ImagePastel.Formats.Tiff;

/// <summary>
/// The TIFF IFD reader class.
/// </summary>
internal class DirectoryReader
{
    private const int DirectoryMax = 65534;

    private readonly Stream stream;

    private readonly MemoryAllocator allocator;

    private ulong nextIfdOffset;

    private readonly ExifValueBudget valueBudget;

    /// <summary>
    /// Initializes a new instance of the <see cref="DirectoryReader"/> class.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="allocator">The allocator.</param>
    /// <param name="maxValueBytes">
    /// The most bytes the values of all directories may total, counted each time a range is read, with a
    /// fixed cost for each entry. Reading past it throws <see cref="InvalidImageContentException"/>.
    /// </param>
    public DirectoryReader(Stream stream, MemoryAllocator allocator, long maxValueBytes)
    {
        this.stream = stream;
        this.allocator = allocator;
        this.valueBudget = new ExifValueBudget(maxValueBytes);
    }

    /// <summary>
    /// Gets the byte order.
    /// </summary>
    public ByteOrder ByteOrder { get; private set; }

    public bool IsBigTiff { get; private set; }

    /// <summary>
    /// Reads image file directories.
    /// </summary>
    /// <returns>Image file directories.</returns>
    public IEnumerable<ExifProfile> Read()
    {
        this.ByteOrder = ReadByteOrder(this.stream);
        HeaderReader headerReader = new(this.stream, this.ByteOrder);
        headerReader.ReadFileHeader();

        this.nextIfdOffset = headerReader.FirstIfdOffset;
        this.IsBigTiff = headerReader.IsBigTiff;

        return this.ReadIfds(headerReader.IsBigTiff);
    }

    /// <summary>
    /// Gets the MakerNote of a directory this reader read. The MakerNote is a tag of the Exif sub-directory,
    /// and the reader puts the values of a sub-directory in the profile of the directory that points to it.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <returns>The bytes of the MakerNote, or null when the directory has none.</returns>
    public static byte[] GetMakerNote(ExifProfile directory) => directory.GetValue(ExifTag.MakerNote)?.Value;

    private static ByteOrder ReadByteOrder(Stream stream)
    {
        Span<byte> headerBytes = stackalloc byte[2];

        if (stream.Read(headerBytes) != 2)
        {
            throw TiffThrowHelper.ThrowInvalidHeader();
        }

        if (headerBytes[0] == TiffConstants.ByteOrderLittleEndian && headerBytes[1] == TiffConstants.ByteOrderLittleEndian)
        {
            return ByteOrder.LittleEndian;
        }

        if (headerBytes[0] == TiffConstants.ByteOrderBigEndian && headerBytes[1] == TiffConstants.ByteOrderBigEndian)
        {
            return ByteOrder.BigEndian;
        }

        throw TiffThrowHelper.ThrowInvalidHeader();
    }

    private IEnumerable<ExifProfile> ReadIfds(bool isBigTiff)
    {
        var readers = new List<EntryReader>();
        var visitedOffsets = new HashSet<ulong>();
        while (this.nextIfdOffset != 0 && this.nextIfdOffset < (ulong)this.stream.Length)
        {
            visitedOffsets.Add(this.nextIfdOffset);
            EntryReader reader = new(this.stream, this.ByteOrder, this.allocator, this.valueBudget);
            reader.ReadTags(isBigTiff, this.nextIfdOffset);

            if (reader.BigValues.Count > 0)
            {
                reader.BigValues.Sort((t1, t2) => t1.Offset.CompareTo(t2.Offset));

                // this means that most likely all elements are placed  before next IFD
                if (reader.BigValues[0].Offset < reader.NextIfdOffset)
                {
                    reader.ReadBigValues();
                }
            }

            // IFDs may be stored in any order, so only an offset that has already been read is a loop.
            if (visitedOffsets.Contains(reader.NextIfdOffset))
            {
                TiffThrowHelper.ThrowInvalidImageContentException("TIFF image contains circular directory offsets");
            }

            this.nextIfdOffset = reader.NextIfdOffset;
            readers.Add(reader);

            if (readers.Count >= DirectoryMax)
            {
                TiffThrowHelper.ThrowInvalidImageContentException("TIFF image contains too many directories");
            }
        }

        if (readers.Count == 0)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("TIFF image has no image file directory.");
        }

        var list = new List<ExifProfile>(readers.Count);
        foreach (EntryReader reader in readers)
        {
            reader.ReadBigValues();
            var profile = new ExifProfile(reader.Values, reader.InvalidTags)
            {
                UnresolvedTags = reader.UnresolvedTags,
                TagsPastEndOfFile = reader.TagsPastEndOfData,
            };
            list.Add(profile);
        }

        return list;
    }
}
