// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Metadata.Profiles.Icc;

/// <summary>
/// Provides methods to read ICC data types
/// </summary>
internal sealed partial class IccDataReader
{
    // Every byte of a profile may be read this many times on average. A byte can take several bytes of
    // memory: up to eight in most types.
    private const long ReadsPerByte = 8;

    // Lets small profiles share a text between many languages.
    private const long MinReadLimit = 512 * 1024;

    // Bounds the memory for a large profile that compresses to almost nothing.
    private const long MaxReadLimit = 64 * 1024 * 1024;

    // The cost of the objects that hold a nested element, in the unit of the read limit.
    private const ulong ElementCost = 16;

    /// <summary>
    /// The data that is read
    /// </summary>
    private readonly byte[] data;

    /// <summary>
    /// The current reading position
    /// </summary>
    private int currentIndex;

    /// <summary>
    /// The number of bytes that may still be read. Tags can point at the same bytes, and some types
    /// can read them once for each of their entries, so bytes count each time they are read.
    /// </summary>
    private long remainingBytes;

    /// <summary>
    /// Initializes a new instance of the <see cref="IccDataReader"/> class.
    /// </summary>
    /// <param name="data">The data to read</param>
    public IccDataReader(byte[] data)
    {
        this.data = data ?? throw new ArgumentNullException(nameof(data));
        this.remainingBytes = GetReadLimit(data.Length);
    }

    /// <summary>
    /// Gets the length in bytes of the raw data
    /// </summary>
    public int DataLength => this.data.Length;

    /// <summary>
    /// Gets the number of bytes counted against the read limit
    /// </summary>
    public long BytesRead => GetReadLimit(this.data.Length) - this.remainingBytes;

    /// <summary>
    /// Sets the reading position to the given value
    /// </summary>
    /// <param name="index">The new index position</param>
    public void SetIndex(int index)
    {
        this.currentIndex = Numerics.Clamp(index, 0, this.data.Length);
    }

    private static long GetReadLimit(int length) => Math.Clamp(length * ReadsPerByte, MinReadLimit, MaxReadLimit);

    /// <summary>
    /// Returns the current <see cref="currentIndex"/> without increment and adds the given increment
    /// </summary>
    /// <param name="increment">The value to increment <see cref="currentIndex"/></param>
    /// <returns>The current <see cref="currentIndex"/> without the increment</returns>
    private int AddIndex(int increment)
    {
        int tmp = this.currentIndex;
        this.currentIndex += increment;
        return tmp;
    }

    /// <summary>
    /// Counts bytes against the read limit. Call this before the memory for them is allocated.
    /// </summary>
    /// <param name="bytes">The number of bytes.</param>
    /// <exception cref="InvalidIccProfileException">The bytes exceed the read limit.</exception>
    private void Charge(ulong bytes)
    {
        if (bytes > (ulong)this.remainingBytes)
        {
            throw new InvalidIccProfileException("The tags of the profile read more data than the limit for its size allows.");
        }

        this.remainingBytes -= (long)bytes;
    }

    /// <summary>
    /// Calculates the 4 byte padding and adds it to the <see cref="currentIndex"/> variable
    /// </summary>
    private void AddPadding()
    {
        this.currentIndex += this.CalcPadding();
    }

    /// <summary>
    /// Calculates the 4 byte padding
    /// </summary>
    /// <returns>the number of bytes to pad</returns>
    private int CalcPadding()
    {
        int p = 4 - (this.currentIndex % 4);
        return p >= 4 ? 0 : p;
    }

    /// <summary>
    /// Gets the bit value at a specified position
    /// </summary>
    /// <param name="value">The value from where the bit will be extracted</param>
    /// <param name="position">Position of the bit. Zero based index from left to right.</param>
    /// <returns>The bit value at specified position</returns>
    private bool GetBit(byte value, int position)
    {
        return ((value >> (7 - position)) & 1) == 1;
    }
}
