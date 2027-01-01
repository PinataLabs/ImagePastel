// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Metadata.Profiles.Exif;

/// <summary>
/// The values of an <see cref="ExifProfile"/>, in their order. A tag can have several values.
/// If several tags are removed one after the other, their values leave the list together when it is next read.
/// Otherwise each removal would go through all the values.
/// </summary>
internal sealed class ExifValueCollection : IReadOnlyList<IExifValue>
{
    private List<IExifValue> values;

    /// <summary>
    /// The tags that are not removed. Null if the list has no values of removed tags.
    /// </summary>
    private volatile HashSet<ExifTag> remainingTags;

    private volatile bool isRemovedSinceRead;

    /// <summary>
    /// Initializes a new instance of the <see cref="ExifValueCollection"/> class.
    /// </summary>
    /// <param name="values">The values. The collection uses this list and does not copy it.</param>
    public ExifValueCollection(List<IExifValue> values) => this.values = values;

    /// <inheritdoc/>
    public int Count => this.GetValues().Count;

    /// <inheritdoc/>
    public IExifValue this[int index] => this.GetValues()[index];

    /// <summary>
    /// Adds a value to the end.
    /// </summary>
    /// <param name="value">The value.</param>
    public void Add(IExifValue value) => this.GetValues().Add(value);

    /// <summary>
    /// Removes every value of the tag.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <returns>Whether the tag had a value.</returns>
    public bool Remove(ExifTag tag)
    {
        if (!this.isRemovedSinceRead)
        {
            this.isRemovedSinceRead = true;
            return this.RemoveFromList(tag);
        }

        if (this.remainingTags is null)
        {
            var tags = new HashSet<ExifTag>();
            foreach (IExifValue value in this.values)
            {
                tags.Add(value.Tag);
            }

            this.remainingTags = tags;
        }

        return this.remainingTags.Remove(tag);
    }

    /// <summary>
    /// Removes the values that match.
    /// </summary>
    /// <param name="match">Selects the values to remove.</param>
    public void RemoveAll(Predicate<IExifValue> match) => this.GetValues().RemoveAll(match);

    /// <inheritdoc/>
    public IEnumerator<IExifValue> GetEnumerator() => this.GetValues().GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    private bool RemoveFromList(ExifTag tag)
    {
        var indexes = new List<int>();
        for (int i = 0; i < this.values.Count; i++)
        {
            if (this.values[i].Tag.Equals(tag))
            {
                indexes.Add(i);
            }
        }

        if (indexes.Count > 4)
        {
            this.values.RemoveAll(value => value.Tag.Equals(tag));
            return true;
        }

        // RemoveAll moves the values one by one, which takes several times as long as the search. RemoveAt moves them as a block.
        for (int i = indexes.Count - 1; i >= 0; i--)
        {
            this.values.RemoveAt(indexes[i]);
        }

        return indexes.Count > 0;
    }

    private List<IExifValue> GetValues()
    {
        if (!this.isRemovedSinceRead)
        {
            return this.values;
        }

        // Several threads can read one profile, for example to save an image in two formats. So the list is replaced
        // and not changed, and the fields are set in this order.
        List<IExifValue> current = this.values;
        HashSet<ExifTag> tags = this.remainingTags;
        if (tags is not null)
        {
            current = current.FindAll(value => tags.Contains(value.Tag));
            this.values = current;
            this.remainingTags = null;
        }

        this.isRemovedSinceRead = false;
        return current;
    }
}
