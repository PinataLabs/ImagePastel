// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Metadata.Profiles.Exif;

/// <summary>
/// Represents an EXIF profile providing access to the collection of values.
/// </summary>
public sealed class ExifProfile : IDeepCloneable<ExifProfile>
{
    /// <summary>
    /// The byte array to read the EXIF profile from.
    /// </summary>
    private readonly byte[] data;

    /// <summary>
    /// The collection of EXIF values
    /// </summary>
    private ExifValueCollection values;

    /// <summary>
    /// The thumbnail offset position in the byte stream
    /// </summary>
    private int thumbnailOffset;

    /// <summary>
    /// The thumbnail length in the byte stream
    /// </summary>
    private int thumbnailLength;

    /// <summary>
    /// Initializes a new instance of the <see cref="ExifProfile"/> class.
    /// </summary>
    public ExifProfile()
        : this((byte[])null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ExifProfile"/> class.
    /// </summary>
    /// <param name="data">The byte array to read the EXIF profile from.</param>
    public ExifProfile(byte[] data)
    {
        this.Parts = ExifParts.All;
        this.data = data;
        this.InvalidTags = Array.Empty<ExifTag>();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ExifProfile" /> class.
    /// </summary>
    /// <param name="values">The values.</param>
    /// <param name="invalidTags">The invalid tags.</param>
    internal ExifProfile(List<IExifValue> values, IReadOnlyList<ExifTag> invalidTags)
    {
        this.Parts = ExifParts.All;
        this.values = new ExifValueCollection(values);
        this.InvalidTags = invalidTags;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ExifProfile"/> class
    /// by making a copy from another EXIF profile.
    /// </summary>
    /// <param name="other">The other EXIF profile, where the clone should be made from.</param>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>>
    private ExifProfile(ExifProfile other)
    {
        Guard.NotNull(other, nameof(other));

        this.Parts = other.Parts;
        this.thumbnailLength = other.thumbnailLength;
        this.thumbnailOffset = other.thumbnailOffset;

        this.InvalidTags = other.InvalidTags.Count > 0
            ? new List<ExifTag>(other.InvalidTags)
            : (IReadOnlyList<ExifTag>)Array.Empty<ExifTag>();

        if (other.values != null)
        {
            var clones = new List<IExifValue>(other.Values.Count);

            foreach (IExifValue value in other.Values)
            {
                clones.Add(value.DeepClone());
            }

            this.values = new ExifValueCollection(clones);
        }

        if (other.data != null)
        {
            this.data = new byte[other.data.Length];
            other.data.AsSpan().CopyTo(this.data);
        }
    }

    /// <summary>
    /// Gets or sets which parts will be written when the profile is added to an image.
    /// </summary>
    public ExifParts Parts { get; set; }

    /// <summary>
    /// Gets the tags that where found but contained an invalid value.
    /// </summary>
    public IReadOnlyList<ExifTag> InvalidTags { get; private set; }

    /// <summary>
    /// Gets or sets the tags of the TIFF directory itself, without its sub-directories, that <see cref="Values"/> can lack
    /// because their entry cannot be read. Only the TIFF reader sets them.
    /// </summary>
    internal IReadOnlyCollection<ExifTag> UnresolvedTags { get; set; } = Array.Empty<ExifTag>();

    /// <summary>
    /// Gets or sets the invalid tags whose value lies past the end of the file. Only the TIFF reader sets them.
    /// </summary>
    internal IReadOnlyList<ExifTag> TagsPastEndOfFile { get; set; } = Array.Empty<ExifTag>();

    /// <summary>
    /// Gets the values of this EXIF profile.
    /// </summary>
    public IReadOnlyList<IExifValue> Values
    {
        get
        {
            this.InitializeValues();
            return this.values;
        }
    }

    /// <summary>
    /// Returns the thumbnail in the EXIF profile when available.
    /// </summary>
    /// <returns>
    /// The <see cref="Image"/>.
    /// </returns>
    public Image CreateThumbnail() => this.CreateThumbnail<Rgba32>();

    /// <summary>
    /// Returns the thumbnail in the EXIF profile when available.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <returns>
    /// The <see cref="Image{TPixel}"/>.
    /// </returns>
    public Image<TPixel> CreateThumbnail<TPixel>()
        where TPixel : unmanaged, IPixel<TPixel>
    {
        this.InitializeValues();

        if (this.thumbnailOffset == 0 || this.thumbnailLength == 0)
        {
            return null;
        }

        if (this.data is null || this.data.Length < (this.thumbnailOffset + this.thumbnailLength))
        {
            return null;
        }

        using (var memStream = new MemoryStream(this.data, this.thumbnailOffset, this.thumbnailLength))
        {
            return Image.Load<TPixel>(memStream);
        }
    }

    /// <summary>
    /// Returns the value with the specified tag.
    /// </summary>
    /// <param name="tag">The tag of the exif value.</param>
    /// <returns>The value with the specified tag.</returns>
    /// <typeparam name="TValueType">The data type of the tag.</typeparam>
    public IExifValue<TValueType> GetValue<TValueType>(ExifTag<TValueType> tag)
    {
        IExifValue value = this.GetValueInternal(tag);
        return value is null ? null : (IExifValue<TValueType>)value;
    }

    /// <summary>
    /// Removes every value with the specified tag. A file can have the same tag several times.
    /// </summary>
    /// <param name="tag">The tag of the EXIF value.</param>
    /// <returns>
    /// True, if a value was removed, otherwise false.
    /// </returns>
    public bool RemoveValue(ExifTag tag)
    {
        this.InitializeValues();
        return this.values.Remove(tag);
    }

    /// <summary>
    /// Removes every value whose tag matches, also when the profile holds a tag more than once.
    /// </summary>
    /// <param name="match">Selects the tags to remove.</param>
    internal void RemoveValues(Predicate<ExifTag> match)
    {
        this.InitializeValues();
        this.values.RemoveAll(value => match(value.Tag));
    }

    /// <summary>
    /// Sets the value of the specified tag. If the profile has the tag several times, the other values are removed.
    /// </summary>
    /// <param name="tag">The tag of the exif value.</param>
    /// <param name="value">The value.</param>
    /// <typeparam name="TValueType">The data type of the tag.</typeparam>
    public void SetValue<TValueType>(ExifTag<TValueType> tag, TValueType value)
        => this.SetValueInternal(tag, value);

    /// <summary>
    /// Converts this instance to a byte array.
    /// </summary>
    /// <returns>The <see cref="T:byte[]"/></returns>
    public byte[] ToByteArray()
    {
        if (this.values is null)
        {
            return this.data;
        }

        if (this.values.Count == 0)
        {
            return Array.Empty<byte>();
        }

        var writer = new ExifWriter(this.values, this.Parts);
        return writer.GetData();
    }

    /// <inheritdoc/>
    public ExifProfile DeepClone() => new ExifProfile(this);

    /// <summary>
    /// Returns a profile with the same values, for an encoder that only reads them. Reading the values of this profile
    /// for the first time would change what <see cref="InvalidTags"/> and <see cref="ToByteArray"/> return to the caller.
    /// </summary>
    /// <returns>This profile if its values were read already, or a profile on the same data.</returns>
    internal ExifProfile ForEncoding() => this.values is null ? new ExifProfile(this.data) { Parts = this.Parts } : this;

    /// <summary>
    /// Returns the first XMP packet in tag 0x02BC. A profile whose values were not read yet stays that way,
    /// because reading them changes what <see cref="ToByteArray"/> returns.
    /// </summary>
    /// <returns>The packet, or <see langword="null"/> if there is none.</returns>
    internal byte[] GetXmp()
    {
        if (this.values is null)
        {
            return this.data is null ? null : new ExifReader(this.data).ReadXmp();
        }

        foreach (IExifValue value in this.values)
        {
            // A value of 4 bytes or fewer is an empty entry, see ExifReader.
            if (value.Tag == ExifTag.XMP && value.GetValue() is byte[] { Length: > 4 } xmp)
            {
                return xmp;
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the value with the specified tag.
    /// </summary>
    /// <param name="tag">The tag of the exif value.</param>
    /// <returns>The value with the specified tag.</returns>
    internal IExifValue GetValueInternal(ExifTag tag)
    {
        foreach (IExifValue exifValue in this.Values)
        {
            if (exifValue.Tag == tag)
            {
                return exifValue;
            }
        }

        return null;
    }

    /// <summary>
    /// Sets the value of the specified tag.
    /// </summary>
    /// <param name="tag">The tag of the exif value.</param>
    /// <param name="value">The value.</param>
    internal void SetValueInternal(ExifTag tag, object value)
    {
        IExifValue exifValue = this.GetValueInternal(tag);
        if (exifValue is not null)
        {
            if (exifValue.TrySetValue(value))
            {
                this.values.RemoveAll(other => other.Tag == tag && !ReferenceEquals(other, exifValue));
            }

            return;
        }

        ExifValue newExifValue = ExifValues.Create(tag);
        if (newExifValue is null)
        {
            throw new NotSupportedException();
        }

        newExifValue.TrySetValue(value);
        this.values.Add(newExifValue);
    }

    /// <summary>
    /// Returns the first value of each tag, for <see cref="MergeValues"/>.
    /// </summary>
    /// <returns>The values by tag.</returns>
    internal Dictionary<ExifTag, IExifValue> IndexValues()
    {
        this.InitializeValues();
        var valuesByTag = new Dictionary<ExifTag, IExifValue>(this.values.Count);
        foreach (IExifValue value in this.values)
        {
            valuesByTag.TryAdd(value.Tag, value);
        }

        return valuesByTag;
    }

    /// <summary>
    /// Copies the values of <paramref name="other"/> into this profile, in their order. A tag this profile
    /// already holds keeps its first value, which takes the new value when <paramref name="replaceExisting"/>
    /// is set. A tag the library has no type for keeps the value the reader made for it.
    /// </summary>
    /// <param name="other">The profile to copy values from.</param>
    /// <param name="replaceExisting">Whether a value from <paramref name="other"/> replaces one this profile holds.</param>
    /// <param name="valuesByTag">
    /// The first value of each tag of this profile, from <see cref="IndexValues"/>. The values added are added
    /// to it, so one index serves every merge into the profile as long as nothing else changes the profile.
    /// </param>
    internal void MergeValues(ExifProfile other, bool replaceExisting, Dictionary<ExifTag, IExifValue> valuesByTag)
    {
        this.InitializeValues();
        foreach (IExifValue newValue in other.Values)
        {
            if (valuesByTag.TryGetValue(newValue.Tag, out IExifValue existing))
            {
                if (replaceExisting)
                {
                    existing.TrySetValue(newValue.GetValue());
                }

                continue;
            }

            IExifValue added = ExifValues.Create(newValue.Tag);
            if (added is null)
            {
                added = newValue;
            }
            else
            {
                added.TrySetValue(newValue.GetValue());
            }

            this.values.Add(added);
            valuesByTag.Add(added.Tag, added);
        }
    }

    /// <summary>
    /// Synchronizes the profiles with the specified metadata.
    /// </summary>
    /// <param name="metadata">The metadata.</param>
    internal void Sync(ImageMetadata metadata)
    {
        this.SyncResolution(ExifTag.XResolution, metadata.HorizontalResolution);
        this.SyncResolution(ExifTag.YResolution, metadata.VerticalResolution);
    }

    private void SyncResolution(ExifTag<Rational> tag, double resolution)
    {
        IExifValue<Rational> value = this.GetValue(tag);

        if (value is null)
        {
            return;
        }

        if (value.IsArray || value.DataType != ExifDataType.Rational)
        {
            this.RemoveValue(value.Tag);
        }

        var newResolution = new Rational(resolution, false);
        this.SetValue(tag, newResolution);
    }

    private void InitializeValues()
    {
        if (this.values != null)
        {
            return;
        }

        if (this.data is null)
        {
            this.values = new ExifValueCollection(new List<IExifValue>());
            return;
        }

        var reader = new ExifReader(this.data);

        this.values = new ExifValueCollection(reader.ReadValues());

        this.InvalidTags = reader.InvalidTags.Count > 0
            ? new List<ExifTag>(reader.InvalidTags)
            : (IReadOnlyList<ExifTag>)Array.Empty<ExifTag>();

        this.thumbnailOffset = (int)reader.ThumbnailOffset;
        this.thumbnailLength = (int)reader.ThumbnailLength;
    }
}
