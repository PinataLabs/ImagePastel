// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace PinataLabs.ImagePastel.Metadata.Profiles.Iptc;

/// <summary>
/// Represents an IPTC profile providing access to the collection of values.
/// </summary>
public sealed class IptcProfile : IDeepCloneable<IptcProfile>
{
    private List<IptcValue> values;

    // Whether the data that the profile was made from declares UTF-8. UpdateData does not change it.
    private bool isDeclaredAsUtf8;

    private const byte IptcTagMarkerByte = 0x1c;

    private const int MaxStandardDataTagSize = 0x7FFF;

    // The top bit of the size of an extended DataSet. The other bits hold the length of the size that follows.
    private const int ExtendedDataSetFlag = 0x8000;

    private const int StandardHeaderLength = 5;

    private const int ExtendedSizeLength = 4;

    private const byte EnvelopeRecord = 1;

    private const byte ApplicationRecord = 2;

    private const byte CodedCharacterSetDataSet = 90;

    /// <summary>
    /// Initializes a new instance of the <see cref="IptcProfile"/> class.
    /// </summary>
    public IptcProfile()
        : this((byte[])null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="IptcProfile"/> class.
    /// </summary>
    /// <param name="data">The byte array to read the iptc profile from.</param>
    public IptcProfile(byte[] data)
    {
        this.Data = data;
        this.Initialize();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="IptcProfile"/> class
    /// by making a copy from another IPTC profile.
    /// </summary>
    /// <param name="other">The other IPTC profile, from which the clone should be made from.</param>
    private IptcProfile(IptcProfile other)
    {
        Guard.NotNull(other, nameof(other));

        this.isDeclaredAsUtf8 = other.isDeclaredAsUtf8;

        if (other.values != null)
        {
            this.values = new List<IptcValue>();

            foreach (IptcValue value in other.Values)
            {
                this.values.Add(value.DeepClone());
            }
        }

        if (other.Data != null)
        {
            this.Data = new byte[other.Data.Length];
            other.Data.AsSpan().CopyTo(this.Data);
        }
    }

    /// <summary>
    /// Gets the byte data of the IPTC profile, or null if the profile was made without data.
    /// </summary>
    /// <remarks>Changes to the values are included only after a call to <see cref="UpdateData"/>.</remarks>
    public byte[] Data { get; private set; }

    /// <summary>
    /// Gets the values of this iptc profile.
    /// </summary>
    public IEnumerable<IptcValue> Values
    {
        get
        {
            this.Initialize();
            return this.values;
        }
    }

    /// <summary>
    /// Gets the ISO 2022 escape sequence ESC % G, which declares UTF-8 in the Coded Character Set DataSet.
    /// </summary>
    private static ReadOnlySpan<byte> Utf8CharacterSet => new byte[] { 0x1B, 0x25, 0x47 };

    /// <inheritdoc/>
    public IptcProfile DeepClone() => new(this);

    /// <summary>
    /// Returns all values with the specified tag.
    /// </summary>
    /// <param name="tag">The tag of the iptc value.</param>
    /// <returns>The values found with the specified tag.</returns>
    public List<IptcValue> GetValues(IptcTag tag)
    {
        var iptcValues = new List<IptcValue>();
        foreach (IptcValue iptcValue in this.Values)
        {
            if (iptcValue.Tag == tag)
            {
                iptcValues.Add(iptcValue);
            }
        }

        return iptcValues;
    }

    /// <summary>
    /// Removes all values with the specified tag.
    /// </summary>
    /// <param name="tag">The tag of the iptc value to remove.</param>
    /// <returns>True when the value was found and removed.</returns>
    public bool RemoveValue(IptcTag tag)
    {
        this.Initialize();

        return this.values.RemoveAll(v => v.Tag == tag) > 0;
    }

    /// <summary>
    /// Removes values with the specified tag and value.
    /// </summary>
    /// <param name="tag">The tag of the iptc value to remove.</param>
    /// <param name="value">The value of the iptc item to remove.</param>
    /// <returns>True when the value was found and removed.</returns>
    public bool RemoveValue(IptcTag tag, string value)
    {
        this.Initialize();

        return this.values.RemoveAll(v => v.Tag == tag && v.Value.Equals(value)) > 0;
    }

    /// <summary>
    /// Changes the encoding for all the values.
    /// </summary>
    /// <param name="encoding">The encoding to use when storing the bytes.</param>
    public void SetEncoding(Encoding encoding)
    {
        Guard.NotNull(encoding, nameof(encoding));

        foreach (IptcValue value in this.Values)
        {
            value.Encoding = encoding;
        }
    }

    /// <summary>
    /// Sets the value for the specified tag.
    /// </summary>
    /// <param name="tag">The tag of the iptc value.</param>
    /// <param name="encoding">The encoding to use when storing the bytes.</param>
    /// <param name="value">The value.</param>
    /// <param name="strict">
    /// Indicates if length restrictions from the specification should be followed strictly.
    /// Defaults to true.
    /// </param>
    public void SetValue(IptcTag tag, Encoding encoding, string value, bool strict = true)
    {
        Guard.NotNull(encoding, nameof(encoding));
        Guard.NotNull(value, nameof(value));

        if (!tag.IsRepeatable())
        {
            foreach (IptcValue iptcValue in this.Values)
            {
                if (iptcValue.Tag == tag)
                {
                    iptcValue.Strict = strict;
                    iptcValue.Encoding = encoding;
                    iptcValue.Value = value;
                    return;
                }
            }
        }

        this.values.Add(new IptcValue(tag, encoding, value, strict));
    }

    /// <summary>
    /// Makes sure the datetime is formatted according to the iptc specification.
    /// <example>
    /// A date will be formatted as CCYYMMDD, e.g. "19890317" for 17 March 1989.
    /// A time value will be formatted as HHMMSS±HHMM, e.g. "090000+0200" for 9 o'clock Berlin time,
    /// two hours ahead of UTC.
    /// </example>
    /// </summary>
    /// <param name="tag">The tag of the iptc value.</param>
    /// <param name="dateTimeOffset">The datetime.</param>
    public void SetDateTimeValue(IptcTag tag, DateTimeOffset dateTimeOffset)
    {
        if (!tag.IsDate() && !tag.IsTime())
        {
            throw new ArgumentException("iptc tag is not a time or date type");
        }

        string formattedDate = tag.IsDate()
            ? dateTimeOffset.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)
            : dateTimeOffset.ToString("HHmmsszzzz", System.Globalization.CultureInfo.InvariantCulture)
                .Replace(":", string.Empty);

        this.SetValue(tag, Encoding.UTF8, formattedDate);
    }

    /// <summary>
    /// Sets the value of the specified tag.
    /// </summary>
    /// <param name="tag">The tag of the iptc value.</param>
    /// <param name="value">The value.</param>
    /// <param name="strict">
    /// Indicates if length restrictions from the specification should be followed strictly.
    /// Defaults to true.
    /// </param>
    public void SetValue(IptcTag tag, string value, bool strict = true) => this.SetValue(tag, Encoding.UTF8, value, strict);

    /// <summary>
    /// Updates the data of the profile.
    /// </summary>
    /// <remarks>
    /// When a value holds non-ASCII text encoded as UTF-8, the data starts with the 1:90 Coded Character Set
    /// DataSet declaring UTF-8, so other applications decode the text correctly. It is not written when all values
    /// are ASCII, which reads the same in every character set, or when a value holds non-ASCII text in another
    /// encoding, which a UTF-8 declaration would misdescribe.
    /// If the profile was read from data that declares UTF-8, the declaration is kept while any value holds non-ASCII
    /// text encoded as UTF-8. One damaged, binary or added value then does not make the other values unreadable.
    /// A value over 32,767 bytes is written as an extended DataSet.
    /// </remarks>
    public void UpdateData() => this.Data = this.ToByteArray();

    /// <summary>
    /// Returns the bytes that <see cref="UpdateData"/> stores, without a change to the profile.
    /// </summary>
    /// <returns>A new array.</returns>
    internal byte[] ToByteArray()
    {
        bool declareUtf8 = this.ShouldDeclareUtf8();

        int length = declareUtf8 ? StandardHeaderLength + Utf8CharacterSet.Length : 0;
        foreach (IptcValue value in this.Values)
        {
            length += GetHeaderLength(value.Length) + value.Length;
        }

        var data = new byte[length];

        int i = 0;
        if (declareUtf8)
        {
            i = WriteDataSetHeader(data, i, EnvelopeRecord, CodedCharacterSetDataSet, Utf8CharacterSet.Length);
            Utf8CharacterSet.CopyTo(data.AsSpan(i));
            i += Utf8CharacterSet.Length;
        }

        foreach (IptcValue value in this.Values)
        {
            i = WriteDataSetHeader(data, i, ApplicationRecord, (byte)value.Tag, value.Length);
            value.Bytes.CopyTo(data.AsSpan(i));
            i += value.Length;
        }

        return data;
    }

    private static int GetHeaderLength(int length)
        => length > MaxStandardDataTagSize ? StandardHeaderLength + ExtendedSizeLength : StandardHeaderLength;

    private static int WriteDataSetHeader(byte[] data, int offset, byte record, byte dataSet, int length)
    {
        // Standard DataSet Tag
        // +-----------+----------------+---------------------------------------------------------------------------------+
        // | Octet Pos | Name           | Description                                                                     |
        // +==========-+================+=================================================================================+
        // | 1         | Tag Marker     | Is the tag marker that initiates the start of a DataSet 0x1c.                   |
        // +-----------+----------------+---------------------------------------------------------------------------------+
        // | 2         | Record Number  | Octet 2 is the binary representation of the record number. Note that the        |
        // |           |                | envelope record number is always 1, and that the application records are        |
        // |           |                | numbered 2 through 6, the pre-object descriptor record is 7, the object record  |
        // |           |                | is 8, and the post - object descriptor record is 9.                             |
        // +-----------+----------------+---------------------------------------------------------------------------------+
        // | 3         | DataSet Number | Octet 3 is the binary representation of the DataSet number.                     |
        // +-----------+----------------+---------------------------------------------------------------------------------+
        // | 4 and 5   | Data Field     | Octets 4 and 5, taken together, are the binary count of the number of octets in |
        // |           | Octet Count    | the following data field(32767 or fewer octets). Note that the value of bit 7 of|
        // |           |                | octet 4(most significant bit) always will be 0.                                 |
        // +-----------+----------------+---------------------------------------------------------------------------------+
        data[offset++] = IptcTagMarkerByte;
        data[offset++] = record;
        data[offset++] = dataSet;

        // An extended DataSet has the length of the size in octets 4 and 5, with the top bit set, and then the size.
        bool isExtended = length > MaxStandardDataTagSize;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), (ushort)(isExtended ? ExtendedDataSetFlag | ExtendedSizeLength : length));
        offset += 2;
        if (isExtended)
        {
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(offset), length);
            offset += ExtendedSizeLength;
        }

        return offset;
    }

    /// <summary>
    /// Returns whether at least one value holds non-ASCII text and every such value is UTF-8. If the source declares
    /// UTF-8, one value with such text is enough.
    /// </summary>
    private bool ShouldDeclareUtf8()
    {
        bool hasUtf8 = false;
        bool hasOther = false;
        foreach (IptcValue value in this.Values)
        {
            if (value.IsAscii)
            {
                continue;
            }

            // Dataset 202 holds a binary preview, and some of its bytes can be valid UTF-8 by chance.
            if (this.isDeclaredAsUtf8 && value.Tag != IptcTag.CustomField3 && value.HasUtf8Text)
            {
                return true;
            }

            // IsUtf8 throws and catches an exception for invalid bytes, so it is not called again after the first one.
            if (hasOther || !value.IsUtf8)
            {
                if (!this.isDeclaredAsUtf8)
                {
                    return false;
                }

                hasOther = true;
                continue;
            }

            hasUtf8 = true;
        }

        return hasUtf8 && !hasOther;
    }

    /// <summary>
    /// Reads the size of an extended DataSet.
    /// </summary>
    /// <param name="sizeLength">The number of bytes that hold the size.</param>
    /// <param name="offset">The offset of the size, moved to the data of the DataSet.</param>
    /// <param name="byteCount">The size.</param>
    /// <returns>False if the size or the data runs past the end of the profile.</returns>
    private bool TryReadExtendedSize(int sizeLength, ref int offset, out int byteCount)
    {
        byteCount = 0;
        int remaining = this.Data.Length - offset - sizeLength;
        if (sizeLength == 0 || remaining < 0)
        {
            return false;
        }

        long size = 0;
        for (int end = offset + sizeLength; offset < end; offset++)
        {
            size = (size << 8) | this.Data[offset];
            if (size > remaining)
            {
                return false;
            }
        }

        byteCount = (int)size;
        return true;
    }

    private void Initialize()
    {
        if (this.values != null)
        {
            return;
        }

        this.values = new List<IptcValue>();

        if (this.Data == null || this.Data.Length == 0 || this.Data[0] != IptcTagMarkerByte)
        {
            return;
        }

        int offset = 0;
        while (offset < this.Data.Length - 4)
        {
            bool isValidTagMarker = this.Data[offset++] == IptcTagMarkerByte;
            byte recordNumber = this.Data[offset++];
            var tag = (IptcTag)this.Data[offset++];

            // IptcTag holds the DataSets of the application record. DataSets of other records are skipped, but
            // UpdateData needs the 1:90 Coded Character Set.
            bool isValidEntry = isValidTagMarker && recordNumber == ApplicationRecord;

            int byteCount = BinaryPrimitives.ReadUInt16BigEndian(this.Data.AsSpan(offset, 2));
            offset += 2;
            if (byteCount > MaxStandardDataTagSize
                && (!isValidTagMarker || !this.TryReadExtendedSize(byteCount & MaxStandardDataTagSize, ref offset, out byteCount)))
            {
                break;
            }

            if (isValidEntry && byteCount > 0 && (offset <= this.Data.Length - byteCount))
            {
                var iptcData = new byte[byteCount];
                Buffer.BlockCopy(this.Data, offset, iptcData, 0, byteCount);
                this.values.Add(new IptcValue(tag, iptcData, false));
            }
            else if (isValidTagMarker && recordNumber == EnvelopeRecord && (byte)tag == CodedCharacterSetDataSet
                && offset <= this.Data.Length - byteCount)
            {
                this.isDeclaredAsUtf8 = this.Data.AsSpan(offset, byteCount).SequenceEqual(Utf8CharacterSet);
            }

            offset += byteCount;
        }
    }
}
