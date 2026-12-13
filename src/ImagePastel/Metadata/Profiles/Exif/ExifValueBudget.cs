// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Metadata.Profiles.Exif;

/// <summary>
/// A byte budget for the values an Exif or TIFF reader materialises. Every value that lies outside its
/// entry counts its size when it is read, so overlapping or repeated ranges count each time. Every entry
/// also counts a fixed cost for the objects it makes, so the number of entries is bounded too.
/// </summary>
internal sealed class ExifValueBudget
{
    // About a third of the 384 bytes the reader allocates for an entry of two SHORTs (#444). Real files
    // have hundreds of entries. A 64 MiB budget stops a file of overlapping directories at half a million.
    private const ulong EntryCost = 128;

    private const ulong EntrySize = 12;

    // Holds 12 entries sharing a value of 128 KiB. Each PNG eXIf chunk gets its own budget, so the floor
    // is kept small: a 1 MB PNG of a hundred hostile 10 KB chunks allocates about 80 MB (#454).
    private const long BlockFloor = 128 * 1024;

    private long remaining;

    public ExifValueBudget(long limit)
    {
        Guard.MustBeGreaterThanOrEqualTo(limit, 0, nameof(limit));
        this.remaining = limit;
    }

    /// <summary>
    /// Creates a budget for an Exif block: <see cref="BlockFloor"/> plus ceil(<see cref="EntryCost"/> / 12)
    /// per byte of the block. A 12-byte entry counts <see cref="EntryCost"/>, less than its bytes allow, and
    /// a value byte counts once for each entry that points at it. So a profile fits when no value is shared
    /// by more than 11 entries. Each entry beyond 11 that shares a value takes the value's size from the
    /// floor, and so does each entry that overlapping or repeated directories read again. A valid profile
    /// that shares large values widely can still exceed the budget, because its values cost that memory.
    /// </summary>
    /// <param name="length">The length of the Exif block.</param>
    /// <returns>The budget.</returns>
    public static ExifValueBudget ForBlock(int length)
        => new(BlockFloor + (length * (long)((EntryCost + EntrySize - 1) / EntrySize)));

    /// <summary>
    /// Counts bytes that are about to be read.
    /// </summary>
    /// <param name="bytes">The number of bytes.</param>
    /// <exception cref="InvalidImageContentException">The bytes would exceed the budget.</exception>
    public void Charge(ulong bytes)
    {
        if (bytes > (ulong)this.remaining)
        {
            throw new InvalidImageContentException("The metadata values are larger than the limit allows.");
        }

        this.remaining -= (long)bytes;
    }

    /// <summary>
    /// Counts the fixed cost of an entry that is about to be read.
    /// </summary>
    /// <exception cref="InvalidImageContentException">The cost would exceed the budget.</exception>
    public void ChargeEntry() => this.Charge(EntryCost);
}
