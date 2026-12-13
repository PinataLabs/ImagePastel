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

    private long remaining;

    public ExifValueBudget(long limit) => this.remaining = limit;

    /// <summary>
    /// Creates a budget for an Exif block that no valid profile in it can exceed. A 12-byte entry counts
    /// <see cref="EntryCost"/>, less than the 12 times ceil(<see cref="EntryCost"/> / 12) its bytes allow.
    /// A value byte counts once for each entry that points at it, so a value shared by up to that many
    /// entries still fits. Only directories that overlap or repeat count the same bytes as entries twice.
    /// </summary>
    /// <param name="length">The length of the Exif block.</param>
    /// <returns>The budget.</returns>
    public static ExifValueBudget ForBlock(int length)
        => new(length * (long)((EntryCost + EntrySize - 1) / EntrySize));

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
