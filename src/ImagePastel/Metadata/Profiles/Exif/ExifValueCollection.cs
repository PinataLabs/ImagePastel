// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace PinataLabs.ImagePastel.Metadata.Profiles.Exif;

/// <summary>
/// The values of an <see cref="ExifProfile"/>, in their order. A tag can have several values.
/// Callers of the library get this collection as a read-only list, so only the profile can change it.
/// </summary>
internal sealed class ExifValueCollection : ReadOnlyCollection<IExifValue>
{
    private readonly List<IExifValue> values;

    /// <summary>
    /// The tag of each value, at the same index. A removal must look at every tag to find the repeated ones,
    /// and a search in a list of numbers is many times faster than one in the values.
    /// </summary>
    private readonly List<ushort> tags;

    /// <summary>
    /// Initializes a new instance of the <see cref="ExifValueCollection"/> class.
    /// </summary>
    /// <param name="values">The values to copy.</param>
    public ExifValueCollection(IReadOnlyCollection<IExifValue> values)
        : base(new List<IExifValue>(values))
    {
        this.values = (List<IExifValue>)this.Items;
        this.tags = new List<ushort>(values.Count);
        this.ReadTags();
    }

    /// <summary>
    /// Adds a value to the end.
    /// </summary>
    /// <param name="value">The value.</param>
    public void Add(IExifValue value)
    {
        this.values.Add(value);
        this.tags.Add((ushort)value.Tag);
    }

    /// <summary>
    /// Returns the first value of the tag.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <returns>The value, or <see langword="null"/> if the tag has none.</returns>
    public IExifValue Find(ExifTag tag)
    {
        int index = tag is null ? -1 : this.tags.IndexOf((ushort)tag);
        return index < 0 ? null : this.values[index];
    }

    /// <summary>
    /// Removes every value of the tag.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <returns>Whether the tag had a value.</returns>
    public bool Remove(ExifTag tag) => tag is not null && this.RemoveFrom(0, (ushort)tag);

    /// <summary>
    /// Removes every value of the tag except the first.
    /// </summary>
    /// <param name="tag">The tag.</param>
    public void RemoveRepeated(ExifTag tag) => this.RemoveFrom(this.tags.IndexOf((ushort)tag) + 1, (ushort)tag);

    /// <summary>
    /// Removes the values whose tag matches.
    /// </summary>
    /// <param name="match">Selects the tags to remove.</param>
    public void RemoveAll(Predicate<ExifTag> match)
    {
        if (this.values.RemoveAll(value => match(value.Tag)) > 0)
        {
            this.tags.Clear();
            this.ReadTags();
        }
    }

    private void ReadTags()
    {
        foreach (IExifValue value in this.values)
        {
            this.tags.Add((ushort)value.Tag);
        }
    }

    private bool RemoveFrom(int start, ushort tag)
    {
        // RemoveAt moves the later values as one block. Up to about this number of values, that is faster than one pass.
        const int MaxSingleRemovals = 16;
        int index = this.tags.IndexOf(tag, start);
        bool found = index >= 0;
        for (int i = 0; i < MaxSingleRemovals && index >= 0; i++)
        {
            this.values.RemoveAt(index);
            this.tags.RemoveAt(index);
            index = this.tags.IndexOf(tag, index);
        }

        if (index >= 0)
        {
            int kept = index;
            for (int i = index; i < this.tags.Count; i++)
            {
                if (this.tags[i] != tag)
                {
                    this.values[kept] = this.values[i];
                    this.tags[kept] = this.tags[i];
                    kept++;
                }
            }

            this.values.RemoveRange(kept, this.values.Count - kept);
            this.tags.RemoveRange(kept, this.tags.Count - kept);
        }

        return found;
    }
}
