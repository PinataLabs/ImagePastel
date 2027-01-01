// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace PinataLabs.ImagePastel.Formats.Tiff;

/// <summary>
/// The numbers of a TIFF entry of any numeric type. An entry can have millions, so none is boxed.
/// </summary>
internal abstract class EntryNumbers
{
    public abstract int Length { get; }

    /// <summary>
    /// Gets a value indicating whether the entry has the type LONG8 or SLONG8.
    /// </summary>
    public abstract bool Is64Bit { get; }

    /// <summary>
    /// Gets a value indicating whether the entry has an integer type.
    /// </summary>
    public abstract bool IsIntegerType { get; }

    public abstract EntryNumber this[int index] { get; }

    /// <summary>
    /// Creates an instance for the value of an entry.
    /// </summary>
    /// <param name="value">A number, or an array with at least one. Any other value counts as one number that is not an integer.</param>
    /// <returns>The numbers.</returns>
    public static EntryNumbers Create(object value)
    {
        // Matches the type of a value, because the runtime treats uint[] and int[] as each other in type checks.
        object first = value is Array array ? array.GetValue(0) : value;
        return first switch
        {
            byte => new Typed<byte>(value, n => new EntryNumber(n)),
            sbyte => new Typed<sbyte>(value, n => new EntryNumber(n)),
            ushort => new Typed<ushort>(value, n => new EntryNumber(n)),
            short => new Typed<short>(value, n => new EntryNumber(n)),
            uint => new Typed<uint>(value, n => new EntryNumber(n)),
            int => new Typed<int>(value, n => new EntryNumber(n)),
            long => new Typed<long>(value, n => new EntryNumber(n)),
            ulong => new Typed<ulong>(value, n => new EntryNumber(n <= long.MaxValue ? (long)n : null)),
            float => new Typed<float>(value, n => new EntryNumber(ToInteger(n), n, true)),
            double => new Typed<double>(value, n => new EntryNumber(ToInteger(n), n)),
            Rational => new Typed<Rational>(value, n => new EntryNumber(n.Denominator != 0 ? ToInteger(n.ToDouble()) : null, fraction: new LongRational(n.Numerator, n.Denominator))),
            SignedRational => new Typed<SignedRational>(value, n => new EntryNumber(n.Denominator != 0 ? ToInteger(n.ToDouble()) : null, fraction: new LongRational(n.Numerator, n.Denominator))),
            _ => new Typed<object>(value, _ => new EntryNumber(null)),
        };
    }

    /// <summary>
    /// Returns how many numbers from the start are equal.
    /// </summary>
    /// <returns>The count, at least 1.</returns>
    public abstract int CountEqualToFirst();

    /// <summary>
    /// Returns the numbers of an integer type as the bytes that the file has.
    /// </summary>
    /// <param name="isBigEndian">Whether the file is big-endian.</param>
    /// <returns>The bytes.</returns>
    public abstract byte[] ToFileBytes(bool isBigEndian);

    /// <summary>
    /// Returns whether all numbers from an index on are zero.
    /// </summary>
    /// <param name="start">The index.</param>
    /// <returns><see langword="true"/> if all are zero or there are none.</returns>
    public bool AreZero(int start)
    {
        for (int i = start; i < this.Length; i++)
        {
            if (this[i].Integer != 0)
            {
                return false;
            }
        }

        return true;
    }

    // No tag that takes an integer can hold one that a double cannot.
    private static long? ToInteger(double n) => n is >= int.MinValue and <= uint.MaxValue && Math.Floor(n) == n ? (long)n : null;

    private sealed class Typed<T> : EntryNumbers
    {
        private readonly T[] values;
        private readonly Func<T, EntryNumber> convert;

        public Typed(object value, Func<T, EntryNumber> convert)
        {
            this.values = value as T[] ?? new[] { (T)value };
            this.convert = convert;
        }

        public override int Length => this.values.Length;

        public override bool Is64Bit => typeof(T) == typeof(long) || typeof(T) == typeof(ulong);

        public override bool IsIntegerType => default(T) is byte or sbyte or ushort or short or uint or int or ulong or long;

        public override EntryNumber this[int index] => this.convert(this.values[index]);

        public override int CountEqualToFirst()
        {
            int count = 1;
            while (count < this.values.Length && EqualityComparer<T>.Default.Equals(this.values[count], this.values[0]))
            {
                count++;
            }

            return count;
        }

        public override byte[] ToFileBytes(bool isBigEndian)
        {
            byte[] bytes = new byte[Buffer.ByteLength(this.values)];
            Buffer.BlockCopy(this.values, 0, bytes, 0, bytes.Length);

            int size = Unsafe.SizeOf<T>();
            if (size > 1 && isBigEndian == BitConverter.IsLittleEndian)
            {
                for (int i = 0; i < bytes.Length; i += size)
                {
                    Array.Reverse(bytes, i, size);
                }
            }

            return bytes;
        }
    }
}
