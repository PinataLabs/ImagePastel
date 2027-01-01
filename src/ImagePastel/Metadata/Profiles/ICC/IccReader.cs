// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Metadata.Profiles.Icc;

/// <summary>
/// Reads and parses ICC data from a byte array
/// </summary>
internal sealed class IccReader
{
    // A tag that cannot be read costs an exception, whatever its size.
    private const long TagCost = 128;

    private const int HeaderLength = 128;

    private const int TagTableEntryLength = 12;

    /// <summary>
    /// The length of a header and the tag count, in bytes. A shorter profile has no tags.
    /// </summary>
    public const int MinLengthWithTagCount = HeaderLength + 4;

    /// <summary>
    /// Reads an ICC profile
    /// </summary>
    /// <param name="data">The raw ICC data</param>
    /// <returns>The read ICC profile</returns>
    public IccProfile Read(byte[] data)
    {
        Guard.NotNull(data, nameof(data));
        Guard.IsTrue(data.Length >= 128, nameof(data), "Data length must be at least 128 to be a valid ICC profile");

        var reader = new IccDataReader(data);
        IccProfileHeader header = this.ReadHeader(reader);
        IccTagDataEntry[] tagData = this.ReadTagData(reader, this.ReadTagTable(reader));

        return new IccProfile(header, tagData);
    }

    /// <summary>
    /// Reads an ICC profile header
    /// </summary>
    /// <param name="data">The raw ICC data</param>
    /// <returns>The read ICC profile header</returns>
    public IccProfileHeader ReadHeader(byte[] data)
    {
        Guard.NotNull(data, nameof(data));
        Guard.IsTrue(data.Length >= 128, nameof(data), "Data length must be at least 128 to be a valid profile header");

        var reader = new IccDataReader(data);
        return this.ReadHeader(reader);
    }

    /// <summary>
    /// Reads the ICC profile tag data
    /// </summary>
    /// <param name="data">The raw ICC data</param>
    /// <param name="cost">What the profile counts against an <see cref="IccReadBudget"/></param>
    /// <returns>The read ICC profile tag data</returns>
    public IccTagDataEntry[] ReadTagData(byte[] data, out long cost)
    {
        Guard.NotNull(data, nameof(data));
        Guard.IsTrue(data.Length >= 128, nameof(data), "Data length must be at least 128 to be a valid ICC profile");

        var reader = new IccDataReader(data);
        IccTagTableEntry[] tagTable = this.ReadTagTable(reader);
        IccTagDataEntry[] entries = this.ReadTagData(reader, tagTable);
        cost = reader.BytesRead + (tagTable.Length * TagCost);
        return entries;
    }

    /// <summary>
    /// Gets whether a profile has tags, and all of its tag table and tag data. A profile that is cut short does not.
    /// </summary>
    /// <param name="data">The raw ICC data</param>
    /// <returns><see langword="true"/> if nothing is missing.</returns>
    public static bool HasAllTagData(ReadOnlySpan<byte> data)
    {
        if (data.Length < MinLengthWithTagCount)
        {
            return false;
        }

        uint tagCount = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(HeaderLength));
        if (tagCount == 0 || !IsTagTableInData(tagCount, data.Length))
        {
            return false;
        }

        ReadOnlySpan<byte> table = data.Slice(MinLengthWithTagCount, (int)tagCount * TagTableEntryLength);
        for (; table.Length > 0; table = table.Slice(TagTableEntryLength))
        {
            ulong offset = BinaryPrimitives.ReadUInt32BigEndian(table.Slice(4));
            ulong size = BinaryPrimitives.ReadUInt32BigEndian(table.Slice(8));
            if (offset + size > (ulong)data.Length)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsTagTableInData(uint tagCount, int dataLength)
        => tagCount <= (dataLength - MinLengthWithTagCount) / TagTableEntryLength;

    private IccProfileHeader ReadHeader(IccDataReader reader)
    {
        reader.SetIndex(0);

        return new IccProfileHeader
        {
            Size = reader.ReadUInt32(),
            CmmType = reader.ReadAsciiString(4),
            Version = reader.ReadVersionNumber(),
            Class = (IccProfileClass)reader.ReadUInt32(),
            DataColorSpace = (IccColorSpaceType)reader.ReadUInt32(),
            ProfileConnectionSpace = (IccColorSpaceType)reader.ReadUInt32(),
            CreationDate = reader.ReadDateTime(),
            FileSignature = reader.ReadAsciiString(4),
            PrimaryPlatformSignature = (IccPrimaryPlatformType)reader.ReadUInt32(),
            Flags = (IccProfileFlag)reader.ReadInt32(),
            DeviceManufacturer = reader.ReadUInt32(),
            DeviceModel = reader.ReadUInt32(),
            DeviceAttributes = (IccDeviceAttribute)reader.ReadInt64(),
            RenderingIntent = (IccRenderingIntent)reader.ReadUInt32(),
            PcsIlluminant = reader.ReadXyzNumber(),
            CreatorSignature = reader.ReadAsciiString(4),
            Id = reader.ReadProfileId(),
        };
    }

    private IccTagDataEntry[] ReadTagData(IccDataReader reader, IccTagTableEntry[] tagTable)
    {
        var entries = new List<IccTagDataEntry>(tagTable.Length);
        var store = new Dictionary<uint, IccTagDataEntry>();

        foreach (IccTagTableEntry tag in tagTable)
        {
            IccTagDataEntry entry;
            if (store.TryGetValue(tag.Offset, out IccTagDataEntry shared))
            {
                // Tags may share their data. Give each tag its own entry so that it keeps its own signature.
                entry = shared.CloneWithTagSignature(tag.Signature);
            }
            else
            {
                try
                {
                    entry = reader.ReadTagDataEntry(tag);
                }
                catch
                {
                    // Ignore tags that could not be read
                    continue;
                }

                entry.TagSignature = tag.Signature;
                store.Add(tag.Offset, entry);
            }

            entries.Add(entry);
        }

        return entries.ToArray();
    }

    private IccTagTableEntry[] ReadTagTable(IccDataReader reader)
    {
        if (reader.DataLength < MinLengthWithTagCount)
        {
            return Array.Empty<IccTagTableEntry>();
        }

        reader.SetIndex(HeaderLength);

        uint tagCount = reader.ReadUInt32();

        // Prevent creating huge arrays because of corrupt profiles.
        // A normal profile usually has 5-15 entries
        if (tagCount > 100 || !IsTagTableInData(tagCount, reader.DataLength))
        {
            return Array.Empty<IccTagTableEntry>();
        }

        var table = new List<IccTagTableEntry>((int)tagCount);
        for (int i = 0; i < tagCount; i++)
        {
            uint tagSignature = reader.ReadUInt32();
            uint tagOffset = reader.ReadUInt32();
            uint tagSize = reader.ReadUInt32();

            // Exclude entries that have nonsense values and could cause exceptions further on.
            // Every tag starts with an 8 byte type header; tag readers derive their data length from the size.
            if (tagOffset < reader.DataLength && tagSize >= 8 && tagSize < reader.DataLength - 128)
            {
                table.Add(new IccTagTableEntry((IccProfileTag)tagSignature, tagOffset, tagSize));
            }
        }

        return table.ToArray();
    }
}
