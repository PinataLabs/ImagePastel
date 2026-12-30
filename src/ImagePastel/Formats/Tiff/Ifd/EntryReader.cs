// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;

namespace PinataLabs.ImagePastel.Formats.Tiff;

internal class EntryReader : BaseExifReader
{
    public EntryReader(Stream stream, ByteOrder byteOrder, MemoryAllocator allocator, ExifValueBudget valueBudget = null)
        : base(stream, allocator)
    {
        this.IsBigEndian = byteOrder == ByteOrder.BigEndian;
        this.ValueBudget = valueBudget;
    }

    public List<IExifValue> Values { get; } = new();

    /// <summary>
    /// Gets the tags of the entries that had no value yet when the directory itself was read: the value is one of the
    /// <see cref="BaseExifReader.BigValues"/>, or cannot be read. Tags of the sub-directories are not included.
    /// </summary>
    public HashSet<ExifTag> UnresolvedTags { get; } = new();

    public ulong NextIfdOffset { get; private set; }

    public void ReadTags(bool isBigTiff, ulong ifdOffset)
    {
        if (!isBigTiff)
        {
            this.ReadDirectory(this.Values, (uint)ifdOffset);
            this.NextIfdOffset = this.ReadUInt32();
            this.CollectUnresolvedTags();

            this.ReadSubIfd(this.Values);
        }
        else
        {
            this.ReadValues64(this.Values, ifdOffset);
            this.NextIfdOffset = this.ReadUInt64();
            this.CollectUnresolvedTags();

            //// this.ReadSubIfd64(this.Values);
        }
    }

    public void ReadBigValues() => this.ReadBigValues(this.Values);

    /// <inheritdoc/>
    /// <remarks>
    /// Accepts integers of a wider type than the tag has, if they fit. The entries of a TIFF can decide the pixels, so
    /// a value that the entry would replace with its default is refused.
    /// </remarks>
    protected override bool TrySetValue(IExifValue exif, object value)
    {
        if (value is null)
        {
            return false;
        }

        // These classes hold offsets and byte counts, and would turn a negative value into 0.
        if (exif is ExifLong8Array or ExifNumberArray && HasNegativeValue(value))
        {
            return false;
        }

        if (!exif.TrySetValue(value) && !(TryNarrow(exif, value, out object narrowed) && exif.TrySetValue(narrowed)))
        {
            return false;
        }

        // Some classes accept a value out of their range, but do not store it.
        return exif.GetValue() is not null;
    }

    // Runs before the sub-directories add their tags to the same lists.
    private void CollectUnresolvedTags()
    {
        this.UnresolvedTags.UnionWith(this.InvalidTags);
        foreach ((ulong Offset, ExifDataType DataType, ulong NumberOfComponents, ExifValue Exif) value in this.BigValues)
        {
            this.UnresolvedTags.Add(value.Exif.Tag);
        }
    }

    // Matches the exact type of an array, because the runtime treats ulong[] and long[] as each other in type checks.
    private static bool HasNegativeValue(object value)
    {
        Type type = value.GetType();
        return (type == typeof(long[]) && Array.Exists((long[])value, v => v < 0))
            || (type == typeof(int[]) && Array.Exists((int[])value, v => v < 0))
            || (type == typeof(short[]) && Array.Exists((short[])value, v => v < 0));
    }

    /// <summary>
    /// Converts 64-bit integers to the LONG or SLONG values that most tags accept, and integers to a SHORT for a tag
    /// that accepts only that, if they fit.
    /// </summary>
    private static bool TryNarrow(IExifValue exif, object value, out object narrowed)
    {
        long? number = value switch
        {
            uint n => n,
            ulong n when n <= uint.MaxValue => (long)n,
            long n => n,
            _ => null,
        };

        narrowed = null;
        Type type = value.GetType();
        if (exif is ExifShort)
        {
            if (number is >= 0 and <= ushort.MaxValue)
            {
                narrowed = (ushort)number;
            }
        }
        else if (number is >= 0 and <= uint.MaxValue)
        {
            narrowed = (uint)number;
        }
        else if (number is >= int.MinValue and < 0)
        {
            narrowed = (int)number;
        }
        else if (type == typeof(ulong[]))
        {
            ulong[] numbers = (ulong[])value;
            if (Array.TrueForAll(numbers, n => n <= uint.MaxValue))
            {
                narrowed = Array.ConvertAll(numbers, n => (uint)n);
            }
        }
        else if (type == typeof(long[]))
        {
            long[] numbers = (long[])value;
            if (Array.TrueForAll(numbers, n => n is >= 0 and <= uint.MaxValue))
            {
                narrowed = Array.ConvertAll(numbers, n => (uint)n);
            }
            else if (Array.TrueForAll(numbers, n => n is >= int.MinValue and <= int.MaxValue))
            {
                narrowed = Array.ConvertAll(numbers, n => (int)n);
            }
        }

        return narrowed is not null;
    }
}

internal class HeaderReader : BaseExifReader
{
    public HeaderReader(Stream stream, ByteOrder byteOrder)
        : base(stream, null) =>
        this.IsBigEndian = byteOrder == ByteOrder.BigEndian;

    public bool IsBigTiff { get; private set; }

    public ulong FirstIfdOffset { get; private set; }

    public void ReadFileHeader()
    {
        ushort magic = this.ReadUInt16();
        if (magic == TiffConstants.HeaderMagicNumber)
        {
            this.IsBigTiff = false;
            this.FirstIfdOffset = this.ReadUInt32();
            return;
        }
        else if (magic == TiffConstants.BigTiffHeaderMagicNumber)
        {
            this.IsBigTiff = true;

            ushort bytesize = this.ReadUInt16();
            ushort reserve = this.ReadUInt16();
            if (bytesize == TiffConstants.BigTiffBytesize && reserve == 0)
            {
                this.FirstIfdOffset = this.ReadUInt64();
                return;
            }
        }

        TiffThrowHelper.ThrowInvalidHeader();
    }
}
