// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Metadata.Profiles.Exif;

/// <summary>
/// A byte budget for the values an Exif or TIFF reader materialises. Every value that lies outside its
/// entry counts its size when it is read, so overlapping or repeated ranges count each time.
/// </summary>
internal sealed class ExifValueBudget
{
    private long remaining;

    public ExifValueBudget(long limit) => this.remaining = limit;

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
}
