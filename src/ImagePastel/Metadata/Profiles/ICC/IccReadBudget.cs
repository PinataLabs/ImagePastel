// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Metadata.Profiles.Icc;

/// <summary>
/// Limits what is read from all the profiles of one decode, or of one image that is converted.
/// <see cref="IccDataReader"/> limits each profile, but every page of a file can have another profile.
/// </summary>
internal sealed class IccReadBudget
{
    // As for one profile. The profiles that printer drivers and Windows install, and those in the test images, need less than 5.
    private const long ReadsPerByte = 8;

    // Every profile that IccTransformCache can hold may use up the smallest limit of IccDataReader.
    private const long Base = 16 * 512 * 1024;

    private readonly HashSet<IccProfileStorage> storages = [];

    private long remaining = Base;

    /// <summary>
    /// Counts a profile whose tags are about to be read. The profile that crosses the limit is still read, so that
    /// a single profile has only its own limit. A place in a file adds to the budget once, also when its profile is
    /// read again.
    /// </summary>
    /// <param name="length">The length of the profile.</param>
    /// <param name="storage">Where the file stores the profile, or <see langword="null"/> when no other profile can share that place.</param>
    /// <exception cref="InvalidImageContentException">The profiles before this one used up the budget.</exception>
    public void AddProfile(int length, IccProfileStorage storage)
    {
        if (this.remaining < 0)
        {
            throw new InvalidImageContentException("The ICC profiles of the image read more data than the limit for their size allows.");
        }

        if (storage is null)
        {
            this.remaining += length * ReadsPerByte;
        }
        else if (this.storages.Add(storage))
        {
            this.remaining += storage.Length * ReadsPerByte;
        }
    }

    /// <summary>
    /// Counts what was read from a profile.
    /// </summary>
    /// <param name="bytes">The number of bytes.</param>
    public void Charge(long bytes) => this.remaining -= bytes;
}
