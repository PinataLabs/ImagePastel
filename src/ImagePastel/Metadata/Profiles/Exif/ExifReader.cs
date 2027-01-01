// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Metadata.Profiles.Exif;

internal class ExifReader : BaseExifReader
{
    public ExifReader(byte[] exifData)
        : this(exifData, null)
    {
    }

    public ExifReader(byte[] exifData, MemoryAllocator allocator)
        : base(new MemoryStream(exifData ?? throw new ArgumentNullException(nameof(exifData))), allocator)
        => this.ValueBudget = ExifValueBudget.ForBlock(exifData.Length);

    /// <summary>
    /// Reads and returns the collection of EXIF values.
    /// </summary>
    /// <returns>
    /// The <see cref="Collection{ExifValue}"/>.
    /// </returns>
    public List<IExifValue> ReadValues()
    {
        var values = new List<IExifValue>();

        // II == 0x4949
        this.IsBigEndian = this.ReadUInt16() != 0x4949;

        if (this.ReadUInt16() != 0x002A)
        {
            return values;
        }

        uint ifdOffset = this.ReadUInt32();
        uint thumbnailOffset = 0;
        try
        {
            this.ReadDirectory(values, ifdOffset);
            thumbnailOffset = this.ReadUInt32();

            // An XMP packet stays queued, because a second one is read if the queue is empty.
            if (!this.ReadOnlyXmp)
            {
                this.ReadBigValuesBeforeSubIfds(values);
            }

            this.ReadSubIfd(values, null);
        }
        catch (InvalidImageContentException)
        {
            // The budget ran out: the directories overlap or repeat, or many entries share large values.
            // Metadata does not fail the image, so the reading stops at the first entry or value that does
            // not fit, and everything before it is kept.
        }

        // Every queued value has been charged already.
        this.ReadBigValues(values);

        // Read last, so the values and the sub-directories that the thumbnail directory queues are never
        // read into the values of the main image.
        try
        {
            this.GetThumbnail(thumbnailOffset);
        }
        catch (InvalidImageContentException)
        {
            // The budget ran out. The values of the main image are complete, so only the thumbnail is lost.
        }

        return values;
    }

    /// <summary>
    /// Reads the first XMP packet in tag 0x02BC, without making the other values of the block.
    /// </summary>
    /// <returns>The packet, or <see langword="null"/> if there is none.</returns>
    public byte[] ReadXmp()
    {
        this.ReadOnlyXmp = true;
        List<IExifValue> values = this.ReadValues();
        return values.Count > 0 ? (byte[])values[0].GetValue() : null;
    }

    private void GetThumbnail(uint offset)
    {
        if (offset == 0)
        {
            return;
        }

        var values = new List<IExifValue>();
        this.ReadValues(values, offset, null);

        foreach (ExifValue value in values)
        {
            if (value == ExifTag.JPEGInterchangeFormat)
            {
                this.ThumbnailOffset = ((ExifLong)value).Value;
            }
            else if (value == ExifTag.JPEGInterchangeFormatLength)
            {
                this.ThumbnailLength = ((ExifLong)value).Value;
            }
        }
    }
}

/// <summary>
/// Reads and parses EXIF data from a stream.
/// </summary>
internal abstract class BaseExifReader
{
    private readonly byte[] buf8 = new byte[8];
    private readonly byte[] buf4 = new byte[4];
    private readonly byte[] buf2 = new byte[2];

    private readonly MemoryAllocator allocator;
    private readonly Stream data;
    private List<ExifTag> invalidTags;
    private List<ExifTag> tagsPastEndOfData;

    private List<ulong> subIfds;

    // The directories read or queued to be read, so none is read twice and pointers that form a cycle end.
    private HashSet<ulong> directoryOffsets;

    protected BaseExifReader(Stream stream, MemoryAllocator allocator)
    {
        this.data = stream ?? throw new ArgumentNullException(nameof(stream));
        this.allocator = allocator;
    }

    private delegate TDataType ConverterMethod<TDataType>(ReadOnlySpan<byte> data);

    /// <summary>
    /// Gets the invalid tags.
    /// </summary>
    public IReadOnlyList<ExifTag> InvalidTags => this.invalidTags ?? (IReadOnlyList<ExifTag>)Array.Empty<ExifTag>();

    /// <summary>
    /// Gets the invalid tags whose value lies past the end of the data.
    /// </summary>
    public IReadOnlyList<ExifTag> TagsPastEndOfData => this.tagsPastEndOfData ?? (IReadOnlyList<ExifTag>)Array.Empty<ExifTag>();

    /// <summary>
    /// Gets or sets the thumbnail length in the byte stream.
    /// </summary>
    public uint ThumbnailLength { get; protected set; }

    /// <summary>
    /// Gets or sets the thumbnail offset position in the byte stream.
    /// </summary>
    public uint ThumbnailOffset { get; protected set; }

    public bool IsBigEndian { get; protected set; }

    /// <summary>
    /// Gets or sets the budget for the bytes of the values read. Null means no limit.
    /// </summary>
    public ExifValueBudget ValueBudget { get; set; }

    public List<(ulong Offset, ExifDataType DataType, ulong NumberOfComponents, ExifValue Exif)> BigValues { get; } = new();

    /// <summary>
    /// Gets or sets a value indicating whether to skip every entry of a classic TIFF directory except the pointers to
    /// other directories and the first XMP packet.
    /// </summary>
    protected bool ReadOnlyXmp { get; set; }

    protected void ReadBigValues(List<IExifValue> values)
    {
        if (this.BigValues.Count == 0)
        {
            return;
        }

        int maxSize = 0;
        foreach ((ulong offset, ExifDataType dataType, ulong numberOfComponents, ExifValue exif) in this.BigValues)
        {
            ulong size = numberOfComponents * ExifDataTypes.GetSize(dataType);

            if ((int)size > maxSize)
            {
                maxSize = (int)size;
            }
        }

        if (this.allocator != null)
        {
            // tiff, bigTiff
            using IMemoryOwner<byte> memory = this.allocator.Allocate<byte>(maxSize);
            Span<byte> buf = memory.GetSpan();
            foreach ((ulong Offset, ExifDataType DataType, ulong NumberOfComponents, ExifValue Exif) tag in this.BigValues)
            {
                ulong size = tag.NumberOfComponents * ExifDataTypes.GetSize(tag.DataType);
                this.ReadBigValue(values, tag, buf.Slice(0, (int)size));
            }
        }
        else
        {
            // embedded exif
            Span<byte> buf = maxSize <= 256 ? stackalloc byte[256] : new byte[maxSize];
            foreach ((ulong Offset, ExifDataType DataType, ulong NumberOfComponents, ExifValue Exif) tag in this.BigValues)
            {
                ulong size = tag.NumberOfComponents * ExifDataTypes.GetSize(tag.DataType);
                this.ReadBigValue(values, tag, buf.Slice(0, (int)size));
            }
        }

        this.BigValues.Clear();
    }

    /// <summary>
    /// Reads the values of the directory whose sub-directories <see cref="ReadSubIfd"/> reads next. A
    /// sub-directory pointer back to this directory is not followed.
    /// </summary>
    /// <param name="values">The values.</param>
    /// <param name="offset">The IFD offset.</param>
    protected void ReadDirectory(List<IExifValue> values, uint offset)
    {
        (this.directoryOffsets ??= new HashSet<ulong>()).Add(offset);
        this.ReadValues(values, offset, null);
    }

    /// <summary>
    /// Reads the values of the BigTIFF directory whose sub-directories <see cref="ReadSubIfd64"/> reads next. A
    /// sub-directory pointer back to this directory is not followed.
    /// </summary>
    /// <param name="values">The values.</param>
    /// <param name="offset">The IFD offset.</param>
    protected void ReadDirectory64(List<IExifValue> values, ulong offset)
    {
        (this.directoryOffsets ??= new HashSet<ulong>()).Add(offset);
        this.Seek(offset);
        this.ReadValues64(values, this.ReadUInt64(), null);
    }

    /// <summary>
    /// Reads the values to the values collection.
    /// </summary>
    /// <param name="values">The values.</param>
    /// <param name="offset">The IFD offset.</param>
    /// <param name="isRefused">Selects the tags that are not read. They become invalid tags. Null reads every tag.</param>
    protected void ReadValues(List<IExifValue> values, uint offset, Predicate<ExifTag> isRefused)
    {
        if (offset > this.data.Length)
        {
            return;
        }

        this.Seek(offset);
        int count = this.ReadUInt16();

        Span<byte> offsetBuffer = stackalloc byte[4];
        for (int i = 0; i < count; i++)
        {
            this.ReadValue(values, offsetBuffer, isRefused);
        }
    }

    /// <summary>
    /// Reads the queued values if there are sub-directories to read. The first value of a tag counts, so the values of
    /// the directory itself then win over those of its sub-directories.
    /// </summary>
    /// <param name="values">The values.</param>
    protected void ReadBigValuesBeforeSubIfds(List<IExifValue> values)
    {
        if (this.subIfds is not null)
        {
            this.ReadBigValues(values);
        }
    }

    /// <summary>
    /// Reads the sub-directories of a classic TIFF directory.
    /// </summary>
    /// <param name="values">The values.</param>
    /// <param name="isRefused">
    /// Selects the tags that are not read from a sub-directory. They become invalid tags. Null reads every tag.
    /// </param>
    protected void ReadSubIfd(List<IExifValue> values, Predicate<ExifTag> isRefused)
    {
        if (this.subIfds is not null)
        {
            // A sub-IFD can point to further sub-IFDs, which are added to the list while it is read.
            for (int i = 0; i < this.subIfds.Count; i++)
            {
                this.ReadValues(values, (uint)this.subIfds[i], isRefused);
            }
        }
    }

    /// <summary>
    /// Reads the sub-directories of a BigTIFF directory.
    /// </summary>
    /// <param name="values">The values.</param>
    /// <param name="isRefused">Selects the tags that are not read from a sub-directory. They become invalid tags.</param>
    protected void ReadSubIfd64(List<IExifValue> values, Predicate<ExifTag> isRefused)
    {
        if (this.subIfds is null)
        {
            return;
        }

        // A sub-IFD can point to further sub-IFDs, which are added to the list while it is read.
        for (int i = 0; i < this.subIfds.Count; i++)
        {
            if (this.subIfds[i] >= (ulong)this.data.Length)
            {
                continue;
            }

            this.Seek(this.subIfds[i]);
            ulong count = this.ReadUInt64();

            // A tag has 16 bits and is in a directory once, so with a larger count this is other data. Reading it
            // could use up the budget, which fails the image.
            if (count <= ushort.MaxValue)
            {
                this.ReadValues64(values, count, isRefused);
            }
        }
    }

    private void ReadValues64(List<IExifValue> values, ulong count, Predicate<ExifTag> isRefused)
    {
        // Each entry is 20 bytes, and ReadValue64 reads nothing once fewer than that remain, so a count
        // beyond the entries the data holds would loop without advancing: up to 2^64 times.
        count = Math.Min(count, (ulong)Math.Max(0, this.data.Length - this.data.Position) / 20);

        Span<byte> offsetBuffer = stackalloc byte[8];
        for (ulong i = 0; i < count; i++)
        {
            this.ReadValue64(values, offsetBuffer, isRefused);
        }
    }

    /// <summary>
    /// Creates the entry for a value that is about to be read.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <param name="dataType">The field type in the file.</param>
    /// <param name="numberOfComponents">The number of values.</param>
    /// <returns>The entry, or null if there is none for an unknown tag with this type.</returns>
    protected virtual ExifValue CreateValue(ExifTagValue tag, ExifDataType dataType, ulong numberOfComponents)
        => ExifValues.Create(tag) ?? ExifValues.Create(tag, dataType, numberOfComponents);

    /// <summary>
    /// Gives a value that was read to its entry.
    /// </summary>
    /// <param name="exif">The entry.</param>
    /// <param name="value">The value. Null if the entry holds no bytes.</param>
    /// <param name="isEmpty">Whether the entry has a count of 0. The value is then what its value field holds.</param>
    /// <returns>False if the entry does not accept the value. Its tag is then an invalid tag.</returns>
    protected virtual bool TrySetValue(IExifValue exif, object value, bool isEmpty) => exif.TrySetValue(value);

    protected void ReadBigValue(IList<IExifValue> values, (ulong Offset, ExifDataType DataType, ulong NumberOfComponents, ExifValue Exif) tag, Span<byte> buffer)
    {
        this.Seek(tag.Offset);
        if (!this.TryReadSpan(buffer))
        {
            this.AddTagPastEndOfData(tag.Exif.Tag);
            return;
        }

        if (tag.Exif is ExifByteArray bytes)
        {
            bytes.Offset = tag.Offset;
        }

        object value = this.ConvertValue(tag.DataType, buffer, tag.NumberOfComponents > 1 || tag.Exif.IsArray);
        this.Add(values, tag.Exif, value);
    }

    private static TDataType[] ToArray<TDataType>(ExifDataType dataType, ReadOnlySpan<byte> data, ConverterMethod<TDataType> converter)
    {
        int dataTypeSize = (int)ExifDataTypes.GetSize(dataType);
        int length = data.Length / dataTypeSize;

        var result = new TDataType[length];

        for (int i = 0; i < length; i++)
        {
            ReadOnlySpan<byte> buffer = data.Slice(i * dataTypeSize, dataTypeSize);

            result[i] = converter(buffer);
        }

        return result;
    }

    private static string ConvertToString(Encoding encoding, ReadOnlySpan<byte> buffer)
    {
        int nullCharIndex = buffer.IndexOf((byte)0);

        if (nullCharIndex > -1)
        {
            buffer = buffer.Slice(0, nullCharIndex);
        }

        return encoding.GetString(buffer);
    }

    private byte ConvertToByte(ReadOnlySpan<byte> buffer) => buffer[0];

    private object ConvertValue(ExifDataType dataType, ReadOnlySpan<byte> buffer, bool isArray)
    {
        if (buffer.Length == 0)
        {
            return null;
        }

        switch (dataType)
        {
            case ExifDataType.Unknown:
                return null;
            case ExifDataType.Ascii:
                return ConvertToString(ExifConstants.DefaultEncoding, buffer);
            case ExifDataType.Byte:
            case ExifDataType.Undefined:
                if (!isArray)
                {
                    return this.ConvertToByte(buffer);
                }

                return buffer.ToArray();
            case ExifDataType.DoubleFloat:
                if (!isArray)
                {
                    return this.ConvertToDouble(buffer);
                }

                return ToArray(dataType, buffer, this.ConvertToDouble);
            case ExifDataType.Long:
            case ExifDataType.Ifd:
                if (!isArray)
                {
                    return this.ConvertToUInt32(buffer);
                }

                return ToArray(dataType, buffer, this.ConvertToUInt32);
            case ExifDataType.Rational:
                if (!isArray)
                {
                    return this.ToRational(buffer);
                }

                return ToArray(dataType, buffer, this.ToRational);
            case ExifDataType.Short:
                if (!isArray)
                {
                    return this.ConvertToShort(buffer);
                }

                return ToArray(dataType, buffer, this.ConvertToShort);
            case ExifDataType.SignedByte:
                if (!isArray)
                {
                    return this.ConvertToSignedByte(buffer);
                }

                return ToArray(dataType, buffer, this.ConvertToSignedByte);
            case ExifDataType.SignedLong:
                if (!isArray)
                {
                    return this.ConvertToInt32(buffer);
                }

                return ToArray(dataType, buffer, this.ConvertToInt32);
            case ExifDataType.SignedRational:
                if (!isArray)
                {
                    return this.ToSignedRational(buffer);
                }

                return ToArray(dataType, buffer, this.ToSignedRational);
            case ExifDataType.SignedShort:
                if (!isArray)
                {
                    return this.ConvertToSignedShort(buffer);
                }

                return ToArray(dataType, buffer, this.ConvertToSignedShort);
            case ExifDataType.SingleFloat:
                if (!isArray)
                {
                    return this.ConvertToSingle(buffer);
                }

                return ToArray(dataType, buffer, this.ConvertToSingle);
            case ExifDataType.Long8:
            case ExifDataType.Ifd8:
                if (!isArray)
                {
                    return this.ConvertToUInt64(buffer);
                }

                return ToArray(dataType, buffer, this.ConvertToUInt64);
            case ExifDataType.SignedLong8:
                if (!isArray)
                {
                    return this.ConvertToInt64(buffer);
                }

                return ToArray(dataType, buffer, this.ConvertToInt64);

            default:
                throw new NotSupportedException($"Data type {dataType} is not supported.");
        }
    }

    private void ReadValue(List<IExifValue> values, Span<byte> offsetBuffer, Predicate<ExifTag> isRefused)
    {
        // 2   | 2    | 4     | 4
        // tag | type | count | value offset
        if ((this.data.Length - this.data.Position) < 12)
        {
            return;
        }

        this.ValueBudget?.ChargeEntry();

        var tag = (ExifTagValue)this.ReadUInt16();
        if (this.ReadOnlyXmp && tag is not (ExifTagValue.XMP or ExifTagValue.SubIFDOffset or ExifTagValue.GPSIFDOffset))
        {
            this.data.Seek(10, SeekOrigin.Current);
            return;
        }

        ExifDataType dataType = EnumUtils.Parse(this.ReadUInt16(), ExifDataType.Unknown);

        uint numberOfComponents = this.ReadUInt32();

        this.TryReadSpan(offsetBuffer);

        // Ensure that the data type is valid
        var unknownTag = new UnkownExifTag(tag);
        if (dataType == ExifDataType.Unknown || isRefused?.Invoke(unknownTag) == true)
        {
            this.AddInvalidTag(unknownTag);
            return;
        }

        // Issue #132: ExifDataType == Undefined is treated like a byte array.
        // If numberOfComponents == 0 this value can only be handled as an inline value and must fallback to 4 (bytes)
        bool isEmpty = numberOfComponents == 0;
        if (isEmpty)
        {
            numberOfComponents = 4 / ExifDataTypes.GetSize(dataType);
        }

        if (this.ReadOnlyXmp && !(tag == ExifTagValue.XMP ? this.IsFirstXmpPacket(dataType, numberOfComponents) : IsInsideEntry(dataType, numberOfComponents)))
        {
            return;
        }

        ExifValue exifValue = this.CreateValue(tag, dataType, numberOfComponents);

        if (exifValue is null)
        {
            this.AddInvalidTag(new UnkownExifTag(tag));
            return;
        }

        ulong size = (ulong)numberOfComponents * ExifDataTypes.GetSize(dataType);
        if (size > 4)
        {
            uint newOffset = this.ConvertToUInt32(offsetBuffer);

            // Ensure that the new index does not overrun the data.
            if (newOffset > int.MaxValue || (newOffset + size) > (ulong)this.data.Length)
            {
                this.AddTagPastEndOfData(new UnkownExifTag(tag));
                return;
            }

            this.QueueBigValue(newOffset, dataType, numberOfComponents, size, exifValue);
        }
        else
        {
            object value = this.ConvertValue(dataType, offsetBuffer.Slice(0, (int)size), numberOfComponents > 1 || exifValue.IsArray);
            this.Add(values, exifValue, value, isEmpty);
        }
    }

    // Only a pointer inside its entry is followed. In this mode, any other would be queued in the place of the XMP.
    private static bool IsInsideEntry(ExifDataType dataType, uint numberOfComponents)
        => (ulong)numberOfComponents * ExifDataTypes.GetSize(dataType) <= 4;

    // A value inside the entry is too short for XMP. An entry without a value is read as such.
    // Only the first packet is queued, because any number of entries can share the bytes of a large one.
    private bool IsFirstXmpPacket(ExifDataType dataType, uint numberOfComponents)
        => dataType is ExifDataType.Byte or ExifDataType.Undefined && numberOfComponents > 4 && this.BigValues.Count == 0;

    private void ReadValue64(List<IExifValue> values, Span<byte> offsetBuffer, Predicate<ExifTag> isRefused)
    {
        if ((this.data.Length - this.data.Position) < 20)
        {
            return;
        }

        this.ValueBudget?.ChargeEntry();

        var tag = (ExifTagValue)this.ReadUInt16();
        ExifDataType dataType = EnumUtils.Parse(this.ReadUInt16(), ExifDataType.Unknown);

        ulong numberOfComponents = this.ReadUInt64();

        this.TryReadSpan(offsetBuffer);

        var unknownTag = new UnkownExifTag(tag);
        if (dataType == ExifDataType.Unknown || isRefused?.Invoke(unknownTag) == true)
        {
            this.AddInvalidTag(unknownTag);
            return;
        }

        bool isEmpty = numberOfComponents == 0;
        if (isEmpty)
        {
            numberOfComponents = 8 / ExifDataTypes.GetSize(dataType);
        }

        // The StripOffsets, StripByteCounts, TileOffsets, and TileByteCounts tags are allowed to have the datatype TIFF_LONG8 in BigTIFF.
        // Old datatypes TIFF_LONG, and TIFF_SHORT where allowed in the TIFF 6.0 specification, are still valid in BigTIFF, too.
        // Likewise, tags that point to other IFDs, like e.g. the SubIFDs tag, are now allowed to have the datatype TIFF_IFD8 in BigTIFF.
        // Again, the old datatypes TIFF_IFD, and the hardly recommendable TIFF_LONG, are still valid, too.
        // https://www.awaresystems.be/imaging/tiff/bigtiff.html
        ExifValue exifValue;
        switch (tag)
        {
            case ExifTagValue.StripOffsets:
                exifValue = new ExifLong8Array(ExifTagValue.StripOffsets);
                break;
            case ExifTagValue.StripByteCounts:
                exifValue = new ExifLong8Array(ExifTagValue.StripByteCounts);
                break;
            case ExifTagValue.TileOffsets:
                exifValue = new ExifLong8Array(ExifTagValue.TileOffsets);
                break;
            case ExifTagValue.TileByteCounts:
                exifValue = new ExifLong8Array(ExifTagValue.TileByteCounts);
                break;
            case ExifTagValue.SubIFDOffset:
            case ExifTagValue.GPSIFDOffset:
                exifValue = new ExifLong8(tag);
                break;
            default:
                exifValue = this.CreateValue(tag, dataType, numberOfComponents);
                break;
        }

        if (exifValue is null)
        {
            this.AddInvalidTag(new UnkownExifTag(tag));
            return;
        }

        uint typeSize = ExifDataTypes.GetSize(dataType);
        if (numberOfComponents > (ulong)this.data.Length / typeSize)
        {
            this.AddTagPastEndOfData(new UnkownExifTag(tag));
            return;
        }

        ulong size = numberOfComponents * typeSize;
        if (size > 8)
        {
            ulong newOffset = this.ConvertToUInt64(offsetBuffer);
            if (newOffset > ((ulong)this.data.Length - size))
            {
                this.AddTagPastEndOfData(new UnkownExifTag(tag));
                return;
            }

            this.QueueBigValue(newOffset, dataType, numberOfComponents, size, exifValue);
        }
        else
        {
            object value = this.ConvertValue(dataType, offsetBuffer.Slice(0, (int)size), numberOfComponents > 1 || exifValue.IsArray);
            this.Add(values, exifValue, value, isEmpty);
        }
    }

    private void Add(IList<IExifValue> values, IExifValue exif, object value, bool isEmpty = false)
    {
        // Encoded strings are parsed here because UNICODE text is stored in the byte order of the profile.
        if (exif is ExifEncodedString && value is byte[] buffer && ExifEncodedStringHelpers.TryParse(buffer, this.IsBigEndian, out EncodedString encodedString))
        {
            value = encodedString;
        }

        if (!this.TrySetValue(exif, value, isEmpty))
        {
            this.AddInvalidTag(exif.Tag);
            return;
        }

        if (exif.Tag == ExifTag.SubIFDOffset)
        {
            this.AddSubIfd(exif.GetValue());
        }
        else if (exif.Tag == ExifTag.GPSIFDOffset)
        {
            this.AddSubIfd(exif.GetValue());
        }
        else
        {
            values.Add(exif);
        }
    }

    // Charged when queued, before ReadBigValues allocates anything, and in the order the entries are read,
    // so a reader that stops when the budget runs out still has every value queued before that point.
    // ReadBigValues reads each value into one buffer, so a value too large for one is dropped here. Only a
    // stream longer than 2 GiB can hold one.
    private void QueueBigValue(ulong offset, ExifDataType dataType, ulong numberOfComponents, ulong size, ExifValue exif)
    {
        if (size > int.MaxValue)
        {
            this.AddInvalidTag(exif.Tag);
            return;
        }

        this.ValueBudget?.Charge(size);
        this.BigValues.Add((offset, dataType, numberOfComponents, exif));
    }

    private void AddInvalidTag(ExifTag tag)
        => (this.invalidTags ??= new List<ExifTag>()).Add(tag);

    /// <summary>
    /// Removes one entry of the tag from the invalid tags, because its value can be used after all.
    /// </summary>
    /// <param name="tag">The tag.</param>
    protected void RemoveInvalidTag(ExifTag tag) => this.invalidTags.Remove(tag);

    private void AddTagPastEndOfData(ExifTag tag)
    {
        this.AddInvalidTag(tag);
        (this.tagsPastEndOfData ??= new List<ExifTag>()).Add(tag);
    }

    private void AddSubIfd(object val)
    {
        ulong offset = Convert.ToUInt64(val);
        this.subIfds ??= new List<ulong>();
        this.directoryOffsets ??= new HashSet<ulong>();
        if (this.directoryOffsets.Add(offset))
        {
            this.subIfds.Add(offset);
        }
    }

    private void Seek(ulong pos)
        => this.data.Seek((long)pos, SeekOrigin.Begin);

    private bool TryReadSpan(Span<byte> span)
    {
        int length = span.Length;
        if ((this.data.Length - this.data.Position) < length)
        {
            return false;
        }

        int read = this.data.Read(span);
        return read == length;
    }

    protected ulong ReadUInt64() =>
        this.TryReadSpan(this.buf8)
            ? this.ConvertToUInt64(this.buf8)
            : default;

    // Known as Long in Exif Specification.
    protected uint ReadUInt32() =>
        this.TryReadSpan(this.buf4)
            ? this.ConvertToUInt32(this.buf4)
            : default;

    protected ushort ReadUInt16() => this.TryReadSpan(this.buf2)
            ? this.ConvertToShort(this.buf2)
            : default;

    private long ConvertToInt64(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 8)
        {
            return default;
        }

        return this.IsBigEndian
            ? BinaryPrimitives.ReadInt64BigEndian(buffer)
            : BinaryPrimitives.ReadInt64LittleEndian(buffer);
    }

    private ulong ConvertToUInt64(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 8)
        {
            return default;
        }

        return this.IsBigEndian
            ? BinaryPrimitives.ReadUInt64BigEndian(buffer)
            : BinaryPrimitives.ReadUInt64LittleEndian(buffer);
    }

    private double ConvertToDouble(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 8)
        {
            return default;
        }

        long intValue = this.IsBigEndian
            ? BinaryPrimitives.ReadInt64BigEndian(buffer)
            : BinaryPrimitives.ReadInt64LittleEndian(buffer);

        return Unsafe.As<long, double>(ref intValue);
    }

    private uint ConvertToUInt32(ReadOnlySpan<byte> buffer)
    {
        // Known as Long in Exif Specification.
        if (buffer.Length < 4)
        {
            return default;
        }

        return this.IsBigEndian
            ? BinaryPrimitives.ReadUInt32BigEndian(buffer)
            : BinaryPrimitives.ReadUInt32LittleEndian(buffer);
    }

    private ushort ConvertToShort(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 2)
        {
            return default;
        }

        return this.IsBigEndian
            ? BinaryPrimitives.ReadUInt16BigEndian(buffer)
            : BinaryPrimitives.ReadUInt16LittleEndian(buffer);
    }

    private float ConvertToSingle(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 4)
        {
            return default;
        }

        int intValue = this.IsBigEndian
            ? BinaryPrimitives.ReadInt32BigEndian(buffer)
            : BinaryPrimitives.ReadInt32LittleEndian(buffer);

        return Unsafe.As<int, float>(ref intValue);
    }

    private Rational ToRational(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 8)
        {
            return default;
        }

        uint numerator = this.ConvertToUInt32(buffer.Slice(0, 4));
        uint denominator = this.ConvertToUInt32(buffer.Slice(4, 4));

        return new Rational(numerator, denominator, false);
    }

    private sbyte ConvertToSignedByte(ReadOnlySpan<byte> buffer) => unchecked((sbyte)buffer[0]);

    private int ConvertToInt32(ReadOnlySpan<byte> buffer) // SignedLong in Exif Specification
    {
        if (buffer.Length < 4)
        {
            return default;
        }

        return this.IsBigEndian
            ? BinaryPrimitives.ReadInt32BigEndian(buffer)
            : BinaryPrimitives.ReadInt32LittleEndian(buffer);
    }

    private SignedRational ToSignedRational(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 8)
        {
            return default;
        }

        int numerator = this.ConvertToInt32(buffer.Slice(0, 4));
        int denominator = this.ConvertToInt32(buffer.Slice(4, 4));

        return new SignedRational(numerator, denominator, false);
    }

    private short ConvertToSignedShort(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 2)
        {
            return default;
        }

        return this.IsBigEndian
            ? BinaryPrimitives.ReadInt16BigEndian(buffer)
            : BinaryPrimitives.ReadInt16LittleEndian(buffer);
    }
}
