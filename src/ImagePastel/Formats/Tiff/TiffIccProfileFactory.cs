// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;

namespace PinataLabs.ImagePastel.Formats.Tiff;

/// <summary>
/// Creates the ICC profiles of the pages of one file. Pages can point to the same profile, and hostile pages can point
/// to different profiles that overlap, so the lengths of the profiles can add up to far more than the file.
/// </summary>
internal sealed class TiffIccProfileFactory
{
    private readonly Dictionary<(ulong Offset, int Length), IccProfileStorage> storages = [];

    private long remainingFileLength;

    /// <summary>
    /// Initializes a new instance of the <see cref="TiffIccProfileFactory"/> class.
    /// </summary>
    /// <param name="fileLength">The length of the file. The lengths of all <see cref="IccProfileStorage"/> add up to at most this.</param>
    public TiffIccProfileFactory(long fileLength) => this.remainingFileLength = fileLength;

    /// <summary>
    /// Creates the profile of a page.
    /// </summary>
    /// <param name="value">The value of the profile tag of the page.</param>
    /// <returns>A new instance.</returns>
    public IccProfile Create(IExifValue<byte[]> value)
    {
        byte[] data = value.Value;

        // A value inside its entry has no offset. It is too short for a profile.
        return value is ExifByteArray { Offset: ulong offset }
            ? new IccProfile(data, this.GetStorage(offset, data.Length))
            : new IccProfile(data);
    }

    private IccProfileStorage GetStorage(ulong offset, int length)
    {
        if (!this.storages.TryGetValue((offset, length), out IccProfileStorage storage))
        {
            storage = new IccProfileStorage(Math.Min(length, this.remainingFileLength));
            this.remainingFileLength -= storage.Length;
            this.storages.Add((offset, length), storage);
        }

        return storage;
    }
}
