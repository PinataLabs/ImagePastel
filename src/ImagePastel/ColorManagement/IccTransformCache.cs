// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;

namespace PinataLabs.ImagePastel.ColorManagement;

/// <summary>
/// Keeps the transforms used last during one decode or one processor run, by the bytes of their source
/// profile, so frames whose profiles are equal but separate instances (TIFF) share one transform.
/// </summary>
/// <remarks>
/// A file can have a different profile on each of its pages. The fixed capacity limits the time of a
/// lookup and the memory of the transforms, which can be larger than their profiles. A transform that is
/// no longer kept is built again, in time proportional to the profile.
/// </remarks>
internal sealed class IccTransformCache
{
    /// <summary>
    /// The number of transforms kept.
    /// </summary>
    public const int Capacity = 16;

    // In the order they were last used, the latest at the end.
    private readonly List<(IccProfile Profile, byte[] Bytes, IccColorTransform Transform)> entries = new(Capacity);

    /// <summary>
    /// Gets the number of transforms held now.
    /// </summary>
    public int Count => this.entries.Count;

    /// <summary>
    /// Gets the transform built for a profile with the same bytes, or builds and keeps a new one.
    /// </summary>
    /// <param name="profile">The source profile, or <see langword="null"/> for sRGB.</param>
    /// <param name="create">Builds the transform; it may return <see langword="null"/>, which is kept too.</param>
    /// <returns>The transform.</returns>
    public IccColorTransform GetOrCreate(IccProfile profile, Func<IccColorTransform> create)
    {
        // The frames of a GIF all pass the instance of the image, so its bytes are not copied for each of them.
        if (this.entries.Count > 0 && ReferenceEquals(this.entries[^1].Profile, profile))
        {
            return this.entries[^1].Transform;
        }

        byte[] bytes = profile?.ToByteArray();
        int index = this.entries.FindLastIndex(kept => HasSameBytes(kept.Bytes, bytes));
        (IccProfile Profile, byte[] Bytes, IccColorTransform Transform) entry;
        if (index >= 0)
        {
            entry = this.entries[index];
            this.entries.RemoveAt(index);
        }
        else
        {
            entry = (profile, bytes, create());
            if (this.entries.Count == Capacity)
            {
                this.entries.RemoveAt(0);
            }
        }

        this.entries.Add(entry);
        return entry.Transform;
    }

    private static bool HasSameBytes(byte[] a, byte[] b)
        => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
}
