// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;

namespace PinataLabs.ImagePastel.Formats.Tiff;

internal class EntryReader : BaseExifReader
{
    /// <summary>
    /// The Compression entry whose values differ, with the first of them, and how many values from the start are equal.
    /// </summary>
    private (IExifValue Exif, int EqualValues)? mixedCompression;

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

            this.ReadBigValuesBeforeSubIfds(this.Values);
            this.ReadSubIfd(this.Values, TiffExifTags.IsImageDataTag);
        }
        else
        {
            this.ReadDirectory64(this.Values, ifdOffset);
            this.NextIfdOffset = this.ReadUInt64();
            this.CollectUnresolvedTags();

            this.ReadBigValuesBeforeSubIfds(this.Values);
            this.ReadSubIfd64(this.Values, TiffExifTags.IsImageDataTag);
        }
    }

    /// <summary>
    /// Reads the values that are not read yet. The directory is then complete.
    /// </summary>
    public void ReadBigValues()
    {
        this.ReadBigValues(this.Values);
        this.ResolveMixedCompression();
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The entries of a TIFF can decide the pixels, so this accepts a value of any numeric type that the tag can hold
    /// exactly, and refuses one that the entry would replace with its default.
    /// </remarks>
    protected override bool TrySetValue(IExifValue exif, object value, bool isEmpty)
    {
        if (value is null)
        {
            return false;
        }

        // An entry without a value holds zeros. Only for the tags of type LONG, such as T4Options, is that the default.
        Array numbers = value as Array ?? new[] { value };
        if (isEmpty && exif is not ExifLong && numbers.Cast<object>().All(n => ToInteger(n) == 0))
        {
            return false;
        }

        // These classes hold offsets and byte counts, and would turn a negative value into 0.
        if (exif is ExifLong8Array or ExifNumberArray && HasNegativeValue(value))
        {
            return false;
        }

        if (!exif.TrySetValue(value))
        {
            // The value field does not tell how many values an array without a count has.
            object converted = isEmpty && exif.IsArray ? null : this.Convert(exif, numbers);
            if (converted is null || !exif.TrySetValue(converted))
            {
                if (exif.Tag == ExifTag.Compression && !isEmpty)
                {
                    this.KeepMixedCompression(exif, numbers);
                }

                return false;
            }
        }

        // Some classes accept a value out of their range, but do not store it.
        return exif.GetValue() is not null;
    }

    private void KeepMixedCompression(IExifValue exif, Array numbers)
    {
        object first = numbers.GetValue(0);
        if (ToUInt16(first) is ushort compression && exif.TrySetValue(compression))
        {
            // Two such entries contradict each other, so neither counts.
            int equalValues = this.mixedCompression is null ? numbers.Cast<object>().TakeWhile(n => n.Equals(first)).Count() : 0;
            this.mixedCompression = (exif, equalValues);
        }
    }

    /// <summary>
    /// Uses the first value of a Compression entry with different values if the first SamplesPerPixel values are equal. If they
    /// differ, the entry stays invalid. libtiff has the same rule.
    /// </summary>
    private void ResolveMixedCompression()
    {
        if (this.mixedCompression is not (IExifValue exif, int equalValues))
        {
            return;
        }

        this.mixedCompression = null;
        var directory = new ExifProfile(this.Values, this.InvalidTags);
        if (directory.GetValue(ExifTag.Compression) is null && equalValues >= TiffDecoderOptionsParser.GetSamplesPerPixel(directory))
        {
            this.Values.Add(exif);
            this.RemoveInvalidTag(ExifTag.Compression);
        }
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
    /// Converts numbers to the type of the tag, or returns null if the tag cannot hold them exactly.
    /// </summary>
    private object Convert(IExifValue exif, Array numbers)
    {
        return exif switch
        {
            IExifValue<byte> => ToSingle(numbers, ToByte),
            IExifValue<ushort> => ToSingle(numbers, ToUInt16),
            IExifValue<uint> or IExifValue<Number> => ToSingle(numbers, ToUInt32),
            IExifValue<ulong> => ToSingle(numbers, ToUInt64),
            IExifValue<Rational> => ToSingle(numbers, ToRational),

            // Such a tag holds a block of data, which is not one byte per number if the entry has another type. LONG8 is read like LONG.
            IExifValue<byte[]> when numbers is long[] => this.ToArray(numbers, ToByte),
            IExifValue<ushort[]> => this.ToArray(numbers, ToUInt16),
            IExifValue<short[]> => this.ToArray(numbers, ToInt16),
            IExifValue<uint[]> or IExifValue<Number[]> or IExifValue<ulong[]> => this.ToArray(numbers, ToUInt32),
            IExifValue<Rational[]> => this.ToArray(numbers, ToRational),
            _ => null,
        };
    }

    /// <summary>
    /// Converts the value of a tag that has only one. It can be repeated, as for each sample, or have zeros after it.
    /// </summary>
    private static object ToSingle<T>(Array numbers, Func<object, T?> convert)
        where T : struct
    {
        object first = numbers.GetValue(0);
        bool isRepeated = true;
        bool isPadded = true;
        for (int i = 1; i < numbers.Length && (isRepeated || isPadded); i++)
        {
            object number = numbers.GetValue(i);
            isRepeated &= number.Equals(first);
            isPadded &= ToInteger(number) == 0;
        }

        return isRepeated || isPadded ? convert(first) : null;
    }

    private T[] ToArray<T>(Array numbers, Func<object, T?> convert)
        where T : struct
    {
        // The values can need more memory here than in the file.
        this.ValueBudget?.Charge((ulong)numbers.Length * (ulong)Unsafe.SizeOf<T>());

        var converted = new T[numbers.Length];
        for (int i = 0; i < converted.Length; i++)
        {
            if (convert(numbers.GetValue(i)) is not T number)
            {
                return null;
            }

            converted[i] = number;
        }

        return converted;
    }

    private static byte? ToByte(object number) => ToInteger(number) is >= 0 and <= byte.MaxValue and long n ? (byte)n : null;

    private static ushort? ToUInt16(object number) => ToInteger(number) is >= 0 and <= ushort.MaxValue and long n ? (ushort)n : null;

    private static short? ToInt16(object number) => ToInteger(number) is >= short.MinValue and <= short.MaxValue and long n ? (short)n : null;

    private static uint? ToUInt32(object number) => ToInteger(number) is >= 0 and <= uint.MaxValue and long n ? (uint)n : null;

    private static ulong? ToUInt64(object number) => ToInteger(number) is >= 0 and long n ? (ulong)n : null;

    private static Rational? ToRational(object number)
    {
        if (ToUInt32(number) is uint integer)
        {
            return new Rational(integer, 1, false);
        }

        double value = number switch
        {
            float f => f,
            double d => d,
            _ => double.NaN,
        };

        // Continued fraction. The denominators grow with each step, so it ends after a few dozen steps. Rational(double) can
        // take billions of steps.
        (ulong numerator, ulong previousNumerator) = (1, 0);
        (ulong denominator, ulong previousDenominator) = (0, 1);
        double rest = value;
        while (rest is >= 0 and <= uint.MaxValue)
        {
            ulong whole = (ulong)rest;
            (numerator, previousNumerator) = ((whole * numerator) + previousNumerator, numerator);
            (denominator, previousDenominator) = ((whole * denominator) + previousDenominator, denominator);
            if (numerator > uint.MaxValue || denominator > uint.MaxValue)
            {
                return null;
            }

            var rational = new Rational((uint)numerator, (uint)denominator, false);
            if (number is float single ? rational.ToSingle() == single : rational.ToDouble() == value)
            {
                return rational;
            }

            rest = 1 / (rest - whole);
        }

        return null;
    }

    private static long? ToInteger(object number)
    {
        return number switch
        {
            byte n => n,
            sbyte n => n,
            ushort n => n,
            short n => n,
            uint n => n,
            int n => n,
            long n => n,
            ulong n when n <= long.MaxValue => (long)n,
            float n => FromDouble(n),
            double n => FromDouble(n),
            Rational n when n.Denominator != 0 => FromDouble(n.ToDouble()),
            SignedRational n when n.Denominator != 0 => FromDouble(n.ToDouble()),
            _ => null,
        };

        // No tag that takes an integer can hold one that a double cannot.
        static long? FromDouble(double n) => n is >= int.MinValue and <= uint.MaxValue && Math.Floor(n) == n ? (long)n : null;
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
