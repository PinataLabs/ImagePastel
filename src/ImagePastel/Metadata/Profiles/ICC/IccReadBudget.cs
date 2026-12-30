// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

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

    private long remaining = Base;

    /// <summary>
    /// Counts a profile whose tags are about to be read. The profile that crosses the limit is still read, so that
    /// a single profile has only its own limit.
    /// </summary>
    /// <param name="unsharedLength">The <see cref="IccProfile.UnsharedLength"/> of the profile.</param>
    /// <exception cref="InvalidImageContentException">The profiles before this one used up the budget.</exception>
    public void AddProfile(int unsharedLength)
    {
        if (this.remaining < 0)
        {
            throw new InvalidImageContentException("The ICC profiles of the image read more data than the limit for their size allows.");
        }

        this.remaining += unsharedLength * ReadsPerByte;
    }

    /// <summary>
    /// Counts what was read from a profile.
    /// </summary>
    /// <param name="bytes">The number of bytes.</param>
    public void Charge(long bytes) => this.remaining -= bytes;
}
