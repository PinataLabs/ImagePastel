// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace PinataLabs.ImagePastel.Metadata.Profiles.Exif;

/// <summary>
/// Contains methods for writing EXIF metadata.
/// </summary>
internal sealed class ExifWriter
{
    /// <summary>
    /// Which parts will be written.
    /// </summary>
    private readonly ExifParts allowedParts;
    private readonly IReadOnlyList<IExifValue> values;
    private List<int> dataOffsets;
    private List<IExifValue> ifdValues;
    private List<IExifValue> exifValues;
    private List<IExifValue> gpsValues;

    /// <summary>
    /// Initializes a new instance of the <see cref="ExifWriter"/> class.
    /// </summary>
    /// <param name="values">The values.</param>
    /// <param name="allowedParts">The allowed parts.</param>
    public ExifWriter(IReadOnlyList<IExifValue> values, ExifParts allowedParts)
    {
        this.values = values;
        this.allowedParts = allowedParts;
        this.ifdValues = this.GetPartValues(ExifParts.IfdTags);
        this.exifValues = this.GetPartValues(ExifParts.ExifTags);
        this.gpsValues = this.GetPartValues(ExifParts.GpsTags);
    }

    private delegate int WriteMethod<T>(T value, Span<byte> destination, int offset);

    /// <summary>
    /// Returns the EXIF data.
    /// </summary>
    /// <returns>
    /// The <see cref="T:byte[]"/>.
    /// </returns>
    public byte[] GetData()
    {
        const uint startIndex = 0;

        IExifValue exifOffset = GetOffsetValue(this.ifdValues, this.exifValues, ExifTag.SubIFDOffset);
        IExifValue gpsOffset = GetOffsetValue(this.ifdValues, this.gpsValues, ExifTag.GPSIFDOffset);

        this.ifdValues = SortByTag(this.ifdValues);
        this.exifValues = SortByTag(this.exifValues);
        this.gpsValues = SortByTag(this.gpsValues);

        uint ifdLength = this.GetLength(this.ifdValues);
        uint exifLength = this.GetLength(this.exifValues);
        uint gpsLength = this.GetLength(this.gpsValues);

        uint length = ifdLength + exifLength + gpsLength;

        if (length == 0)
        {
            return Array.Empty<byte>();
        }

        // two bytes for the byte Order marker 'II' or 'MM', followed by the number 42 (0x2A) and a 0, making 4 bytes total
        length += (uint)ExifConstants.LittleEndianByteOrderMarker.Length;

        // first IFD offset
        length += 4;

        byte[] result = new byte[length];

        int i = 0;

        // The byte order marker for little-endian, followed by the number 42 and a 0
        ExifConstants.LittleEndianByteOrderMarker.CopyTo(result.AsSpan(start: i));
        i += ExifConstants.LittleEndianByteOrderMarker.Length;

        uint ifdOffset = (uint)i - startIndex + 4U;

        exifOffset?.TrySetValue(ifdOffset + ifdLength);
        gpsOffset?.TrySetValue(ifdOffset + ifdLength + exifLength);

        i = WriteUInt32(ifdOffset, result, i);
        i = this.WriteHeaders(this.ifdValues, result, i);
        i = this.WriteData(startIndex, this.ifdValues, result, i);

        if (exifLength > 0)
        {
            i = this.WriteHeaders(this.exifValues, result, i);
            i = this.WriteData(startIndex, this.exifValues, result, i);
        }

        if (gpsLength > 0)
        {
            i = this.WriteHeaders(this.gpsValues, result, i);
            i = this.WriteData(startIndex, this.gpsValues, result, i);
        }

        return result;
    }

    private static unsafe int WriteSingle(float value, Span<byte> destination, int offset)
    {
        BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(offset, 4), *((int*)&value));

        return offset + 4;
    }

    private static unsafe int WriteDouble(double value, Span<byte> destination, int offset)
    {
        BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(offset, 8), *((long*)&value));

        return offset + 8;
    }

    private static int Write(ReadOnlySpan<byte> source, Span<byte> destination, int offset)
    {
        source.CopyTo(destination.Slice(offset, source.Length));

        return offset + source.Length;
    }

    private static int WriteInt16(short value, Span<byte> destination, int offset)
    {
        BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset, 2), value);

        return offset + 2;
    }

    private static int WriteUInt16(ushort value, Span<byte> destination, int offset)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(offset, 2), value);

        return offset + 2;
    }

    private static int WriteUInt32(uint value, Span<byte> destination, int offset)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(offset, 4), value);

        return offset + 4;
    }

    private static int WriteInt64(long value, Span<byte> destination, int offset)
    {
        BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(offset, 8), value);

        return offset + 8;
    }

    private static int WriteUInt64(ulong value, Span<byte> destination, int offset)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(destination.Slice(offset, 8), value);

        return offset + 8;
    }

    private static int WriteInt32(int value, Span<byte> destination, int offset)
    {
        BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(offset, 4), value);

        return offset + 4;
    }

    // TIFF 6.0, section 2, requires the entries of a directory in ascending tag order. OrderBy is stable, so
    // entries with the same tag keep their order. List<T>.Sort is not.
    private static List<IExifValue> SortByTag(List<IExifValue> values)
        => values.OrderBy(v => (ushort)v.Tag).ToList();

    private static IExifValue GetOffsetValue(List<IExifValue> ifdValues, List<IExifValue> values, ExifTag offset)
    {
        int index = -1;

        for (int i = 0; i < ifdValues.Count; i++)
        {
            if (ifdValues[i].Tag == offset)
            {
                index = i;
            }
        }

        if (values.Count > 0)
        {
            if (index != -1)
            {
                return ifdValues[index];
            }

            ExifValue result = ExifValues.Create(offset);
            ifdValues.Add(result);

            return result;
        }
        else if (index != -1)
        {
            ifdValues.RemoveAt(index);
        }

        return null;
    }

    private List<IExifValue> GetPartValues(ExifParts part)
    {
        var result = new List<IExifValue>();

        if (!EnumUtils.HasFlag(this.allowedParts, part))
        {
            return result;
        }

        // Whether the first value of each tag fits in its entry.
        var fitsInEntry = new Dictionary<ExifTag, bool>();
        foreach (IExifValue value in GetWritableValues(this.values))
        {
            if (ExifTags.GetPart(value.Tag) != part)
            {
                continue;
            }

            // The reader takes a value inside its entry before a longer one of the same directory. Such a repeated
            // value would replace the first one, so it is left out.
            bool fits = GetLength(value) <= 4;
            if (fitsInEntry.TryAdd(value.Tag, fits) || !fits || fitsInEntry[value.Tag])
            {
                result.Add(value);
            }
        }

        return result;
    }

    /// <summary>
    /// Returns the values that can be written. If the first value of a tag is empty, its other values are left out:
    /// the caller can have cleared the first one, and a repeated one would take its place in the file.
    /// </summary>
    /// <param name="values">The values of a profile.</param>
    /// <returns>The values to write.</returns>
    internal static IEnumerable<IExifValue> GetWritableValues(IReadOnlyList<IExifValue> values)
    {
        var isFirstEmpty = new Dictionary<ExifTag, bool>();
        foreach (IExifValue value in values)
        {
            // An encoded string with empty text can be written, because it has a character code.
            bool hasValue = HasValue(value);
            bool isEmpty = !hasValue || value is ExifEncodedString { Value.Text.Length: 0 };
            if ((isFirstEmpty.TryAdd(value.Tag, isEmpty) || !isFirstEmpty[value.Tag]) && hasValue)
            {
                yield return value;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the entry has a value to write.
    /// </summary>
    /// <param name="exifValue">The entry.</param>
    /// <returns><see langword="true"/> if the value is not null, an empty string, an empty array or an encoded string with null text.</returns>
    internal static bool HasValue(IExifValue exifValue)
    {
        object value = exifValue.GetValue();
        if (value is null)
        {
            return false;
        }

        if (value is string stringValue)
        {
            return stringValue.Length > 0;
        }

        if (value is EncodedString encodedString)
        {
            return encodedString.Text is not null;
        }

        if (value is Array arrayValue)
        {
            return arrayValue.Length > 0;
        }

        return true;
    }

    private uint GetLength(IList<IExifValue> values)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        uint length = 2;

        foreach (IExifValue value in values)
        {
            uint valueLength = GetLength(value);

            length += 12;

            if (valueLength > 4)
            {
                length += valueLength;
            }
        }

        // next IFD offset
        length += 4;

        return length;
    }

    internal static uint GetLength(IExifValue value) => GetNumberOfComponents(value) * ExifDataTypes.GetSize(value.DataType);

    internal static uint GetNumberOfComponents(IExifValue exifValue)
    {
        object value = exifValue.GetValue();

        if (ExifUcs2StringHelpers.IsUcs2Tag((ExifTagValue)(ushort)exifValue.Tag))
        {
            return (uint)ExifUcs2StringHelpers.Ucs2Encoding.GetByteCount((string)value);
        }

        if (value is EncodedString encodedString)
        {
            return ExifEncodedStringHelpers.GetDataLength(encodedString);
        }

        if (exifValue.DataType == ExifDataType.Ascii)
        {
            return (uint)ExifConstants.DefaultEncoding.GetByteCount((string)value) + 1;
        }

        if (value is Array arrayValue)
        {
            return (uint)arrayValue.Length;
        }

        return 1;
    }

    private static int WriteArray(IExifValue value, Span<byte> destination, int offset)
    {
        object array = value.GetValue();
        switch (value.DataType)
        {
            case ExifDataType.Byte:
            case ExifDataType.Undefined:
                return Write((byte[])array, destination, offset);
            case ExifDataType.DoubleFloat:
                return WriteArray<double>(array, WriteDouble, destination, offset);
            case ExifDataType.Short:
                return array is Number[]
                    ? WriteArray<Number>(array, (n, d, o) => WriteUInt16((ushort)n, d, o), destination, offset)
                    : WriteArray<ushort>(array, WriteUInt16, destination, offset);
            case ExifDataType.Long:
                return array switch
                {
                    Number[] => WriteArray<Number>(array, (n, d, o) => WriteUInt32((uint)n, d, o), destination, offset),
                    ulong[] => WriteArray<ulong>(array, (n, d, o) => WriteUInt32((uint)n, d, o), destination, offset),
                    _ => WriteArray<uint>(array, WriteUInt32, destination, offset),
                };
            case ExifDataType.Long8:
                return WriteArray<ulong>(array, WriteUInt64, destination, offset);
            case ExifDataType.SignedLong8:
                return WriteArray<long>(array, WriteInt64, destination, offset);
            case ExifDataType.Rational:
                return WriteArray<Rational>(array, WriteRational, destination, offset);
            case ExifDataType.SignedByte:
                return WriteArray<sbyte>(array, WriteSByte, destination, offset);
            case ExifDataType.SignedLong:
                return WriteArray<int>(array, WriteInt32, destination, offset);
            case ExifDataType.SignedShort:
                return WriteArray<short>(array, WriteInt16, destination, offset);
            case ExifDataType.SignedRational:
                return WriteArray<SignedRational>(array, WriteSignedRational, destination, offset);
            case ExifDataType.SingleFloat:
                return WriteArray<float>(array, WriteSingle, destination, offset);
            default:
                throw new NotImplementedException();
        }
    }

    private static int WriteArray<T>(object array, WriteMethod<T> write, Span<byte> destination, int offset)
    {
        foreach (T value in (T[])array)
        {
            offset = write(value, destination, offset);
        }

        return offset;
    }

    private int WriteData(uint startIndex, List<IExifValue> values, Span<byte> destination, int offset)
    {
        if (this.dataOffsets.Count == 0)
        {
            return offset;
        }

        int newOffset = offset;

        int i = 0;
        foreach (IExifValue value in values)
        {
            if (GetLength(value) > 4)
            {
                WriteUInt32((uint)(newOffset - startIndex), destination, this.dataOffsets[i++]);
                newOffset = WriteValue(value, destination, newOffset);
            }
        }

        return newOffset;
    }

    private int WriteHeaders(List<IExifValue> values, Span<byte> destination, int offset)
    {
        this.dataOffsets = new List<int>();

        int newOffset = WriteUInt16((ushort)values.Count, destination, offset);

        if (values.Count == 0)
        {
            return newOffset;
        }

        foreach (IExifValue value in values)
        {
            newOffset = WriteUInt16((ushort)value.Tag, destination, newOffset);
            newOffset = WriteUInt16((ushort)value.DataType, destination, newOffset);
            newOffset = WriteUInt32(GetNumberOfComponents(value), destination, newOffset);

            uint length = GetLength(value);
            if (length > 4)
            {
                this.dataOffsets.Add(newOffset);
            }
            else
            {
                WriteValue(value, destination, newOffset);
            }

            newOffset += 4;
        }

        // next IFD offset
        newOffset = WriteUInt32(0, destination, newOffset);

        return newOffset;
    }

    private static int WriteSByte(sbyte value, Span<byte> destination, int offset)
    {
        destination[offset] = unchecked((byte)value);

        return offset + 1;
    }

    private static int WriteRational(Rational value, Span<byte> destination, int offset)
    {
        offset = WriteUInt32(value.Numerator, destination, offset);

        return WriteUInt32(value.Denominator, destination, offset);
    }

    private static int WriteSignedRational(SignedRational value, Span<byte> destination, int offset)
    {
        offset = WriteInt32(value.Numerator, destination, offset);

        return WriteInt32(value.Denominator, destination, offset);
    }

    private static int WriteValue(ExifDataType dataType, object value, Span<byte> destination, int offset)
    {
        switch (dataType)
        {
            case ExifDataType.Ascii:
                offset = Write(ExifConstants.DefaultEncoding.GetBytes((string)value), destination, offset);
                destination[offset] = 0;
                return offset + 1;
            case ExifDataType.Byte:
            case ExifDataType.Undefined:
                destination[offset] = (byte)value;
                return offset + 1;
            case ExifDataType.DoubleFloat:
                return WriteDouble((double)value, destination, offset);
            case ExifDataType.Short:
                if (value is Number shortNumber)
                {
                    return WriteUInt16((ushort)shortNumber, destination, offset);
                }

                return WriteUInt16((ushort)value, destination, offset);
            case ExifDataType.Long:
                if (value is Number longNumber)
                {
                    return WriteUInt32((uint)longNumber, destination, offset);
                }

                if (value is ulong long8)
                {
                    return WriteUInt32((uint)long8, destination, offset);
                }

                return WriteUInt32((uint)value, destination, offset);
            case ExifDataType.Long8:
                return WriteUInt64((ulong)value, destination, offset);
            case ExifDataType.SignedLong8:
                return WriteInt64((long)value, destination, offset);
            case ExifDataType.Rational:
                return WriteRational((Rational)value, destination, offset);
            case ExifDataType.SignedByte:
                return WriteSByte((sbyte)value, destination, offset);
            case ExifDataType.SignedLong:
                return WriteInt32((int)value, destination, offset);
            case ExifDataType.SignedShort:
                return WriteInt16((short)value, destination, offset);
            case ExifDataType.SignedRational:
                return WriteSignedRational((SignedRational)value, destination, offset);
            case ExifDataType.SingleFloat:
                return WriteSingle((float)value, destination, offset);
            default:
                throw new NotImplementedException();
        }
    }

    internal static int WriteValue(IExifValue exifValue, Span<byte> destination, int offset)
    {
        object value = exifValue.GetValue();

        if (ExifUcs2StringHelpers.IsUcs2Tag((ExifTagValue)(ushort)exifValue.Tag))
        {
            return offset + ExifUcs2StringHelpers.Write((string)value, destination.Slice(offset));
        }
        else if (value is EncodedString encodedString)
        {
            return offset + ExifEncodedStringHelpers.Write(encodedString, destination.Slice(offset));
        }

        if (exifValue.IsArray)
        {
            return WriteArray(exifValue, destination, offset);
        }

        return WriteValue(exifValue.DataType, value, destination, offset);
    }
}
