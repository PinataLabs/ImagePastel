// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// Finds the fields of a CR2 file that the broken-file tests overwrite. It trusts the file, so it is only
/// for the committed samples.
/// </summary>
internal sealed class Cr2FileEditor
{
    private const int EntrySize = 12;

    private Cr2FileEditor(byte[] bytes) => this.Bytes = bytes;

    public byte[] Bytes { get; private set; }

    public int RawDirectory => this.DirectoryOffset(3);

    public int RawStripOffset => (int)this.ReadUInt32(this.ValueOffset(this.RawDirectory, 0x0111));

    public int RawStripLengthField => this.ValueOffset(this.RawDirectory, 0x0117);

    public int RawStripLength => (int)this.ReadUInt32(this.RawStripLengthField);

    public int Slices => this.ValueOffset(this.RawDirectory, 0xC640);

    public int CfaPattern => this.ValueOffset(this.RawDirectory, 0xC5E0);

    /// <summary>
    /// Gets the offset of the SensorInfo values: 16-bit, with the sensor width at index 1.
    /// </summary>
    public int SensorInfo
    {
        get
        {
            int exifDirectory = (int)this.ReadUInt32(this.ValueOffset(this.DirectoryOffset(0), 0x8769));
            int makerNote = (int)this.ReadUInt32(this.EntryOffset(exifDirectory, 0x927C) + 8);
            return this.ValueOffset(makerNote, 0x00E0);
        }
    }

    public int MakerNote
    {
        get
        {
            int exifDirectory = (int)this.ReadUInt32(this.ValueOffset(this.DirectoryOffset(0), 0x8769));
            return (int)this.ReadUInt32(this.EntryOffset(exifDirectory, 0x927C) + 8);
        }
    }

    /// <summary>
    /// Gets the offset of the MakerNote's ColorData entry (tag 0x4001): tag, type, count, then the offset of the values.
    /// </summary>
    public int ColorDataEntry => this.EntryOffset(this.MakerNote, 0x4001);

    /// <summary>
    /// Gets the offset of the ColorData values: 16-bit, with the version first.
    /// </summary>
    public int ColorData => (int)this.ReadUInt32(this.ColorDataEntry + 8);

    public int PreviewOffsetField => this.ValueOffset(this.DirectoryOffset(0), 0x0111);

    public int PreviewLengthField => this.ValueOffset(this.DirectoryOffset(0), 0x0117);

    public int PreviewOffset => (int)this.ReadUInt32(this.PreviewOffsetField);

    public int PreviewLength => (int)this.ReadUInt32(this.PreviewLengthField);

    /// <summary>
    /// Gets the offset of the lossless JPEG's frame header marker (FF C3) in the raw strip.
    /// </summary>
    public int FrameHeader
    {
        get
        {
            int offset = this.RawStripOffset;
            while (this.Bytes[offset] != 0xFF || this.Bytes[offset + 1] != 0xC3)
            {
                offset++;
            }

            return offset;
        }
    }

    public static Cr2FileEditor Load(string id) => new(File.ReadAllBytes(Cr2Corpus.GetCommittedPath(Cr2Corpus.Get(id))));

    public int DirectoryOffset(int index)
    {
        int offset = (int)this.ReadUInt32(4);
        for (int i = 0; i < index; i++)
        {
            offset = (int)this.ReadUInt32(this.NextDirectoryField(offset));
        }

        return offset;
    }

    public int NextDirectoryField(int directory) => directory + 2 + (this.ReadUInt16(directory) * EntrySize);

    public int EntryOffset(int directory, ushort tag)
    {
        int count = this.ReadUInt16(directory);
        for (int i = 0; i < count; i++)
        {
            int entry = directory + 2 + (i * EntrySize);
            if (this.ReadUInt16(entry) == tag)
            {
                return entry;
            }
        }

        throw new InvalidOperationException($"The directory at {directory} has no tag {tag:X4}.");
    }

    public ushort ReadUInt16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(this.Bytes.AsSpan(offset));

    public uint ReadUInt32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(this.Bytes.AsSpan(offset));

    public Cr2FileEditor SetByte(int offset, byte value)
    {
        this.Bytes[offset] = value;
        return this;
    }

    public Cr2FileEditor SetUInt16(int offset, ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(this.Bytes.AsSpan(offset), value);
        return this;
    }

    public Cr2FileEditor SetUInt32(int offset, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(this.Bytes.AsSpan(offset), value);
        return this;
    }

    /// <summary>
    /// Moves the first directory to the end of the file and gives it extra entries that each hold the whole
    /// file as an XMP value (tag 0x02BC, bytes). Every other offset in the file stays valid.
    /// </summary>
    /// <param name="count">The number of extra entries.</param>
    /// <returns>This editor.</returns>
    public Cr2FileEditor AddWholeFileEntries(int count)
    {
        var entries = new List<(ushort Tag, ushort Type, uint Count, uint Offset)>();
        for (int i = 0; i < count; i++)
        {
            entries.Add((0x02BC, 1, (uint)this.Bytes.Length, 0));
        }

        return this.AddEntries(entries, 0, 0);
    }

    /// <summary>
    /// Appends bytes to the file and gives the first directory an ImageDescription (tag 0x010E) that holds them.
    /// </summary>
    /// <param name="length">The number of bytes.</param>
    /// <param name="fill">The value of every byte.</param>
    /// <returns>This editor.</returns>
    public Cr2FileEditor AddImageDescription(int length, byte fill)
        => this.AddEntries(new[] { ((ushort)0x010E, (ushort)2, (uint)length, (uint)this.Bytes.Length) }, length, fill);

    /// <summary>
    /// Appends a block of overlapping directories and gives the first directory a GPS IFD pointer to it.
    /// </summary>
    /// <param name="directoryCount">The number of directories.</param>
    /// <param name="entriesPerDirectory">The number of entries each directory declares.</param>
    /// <returns>This editor.</returns>
    public Cr2FileEditor AddOverlappingDirectories(int directoryCount, ushort entriesPerDirectory)
    {
        int offset = this.Bytes.Length;
        byte[] block = OverlappingDirectories.Build((uint)offset, directoryCount, entriesPerDirectory);
        this.AddEntries(new[] { ((ushort)0x8825, (ushort)4, 1u, (uint)offset) }, block.Length, 0);
        block.CopyTo(this.Bytes, offset);
        return this;
    }

    /// <summary>
    /// Replaces the embedded preview with a JPEG, appended to the file, and points the first directory at it.
    /// </summary>
    /// <param name="jpeg">The preview JPEG.</param>
    /// <returns>This editor.</returns>
    public Cr2FileEditor ReplacePreview(byte[] jpeg)
    {
        int offsetField = this.PreviewOffsetField;
        int lengthField = this.PreviewLengthField;
        int offset = this.Bytes.Length;
        byte[] grown = new byte[offset + jpeg.Length];
        this.Bytes.CopyTo(grown, 0);
        jpeg.CopyTo(grown, offset);
        this.Bytes = grown;
        this.SetUInt32(offsetField, (uint)offset);
        this.SetUInt32(lengthField, (uint)jpeg.Length);
        return this;
    }

    // Appends tailLength bytes of the fill value, then the first directory with the extra entries after its own.
    private Cr2FileEditor AddEntries(IReadOnlyList<(ushort Tag, ushort Type, uint Count, uint Offset)> entries, int tailLength, byte fill)
    {
        int original = this.DirectoryOffset(0);
        int originalCount = this.ReadUInt16(original);
        int originalLength = this.Bytes.Length;
        int originalEntriesLength = originalCount * EntrySize;
        int directory = originalLength + tailLength;

        byte[] grown = new byte[directory + 2 + originalEntriesLength + (entries.Count * EntrySize) + 4];
        this.Bytes.CopyTo(grown, 0);
        grown.AsSpan(originalLength, tailLength).Fill(fill);
        BinaryPrimitives.WriteUInt16LittleEndian(grown.AsSpan(directory), (ushort)(originalCount + entries.Count));
        Array.Copy(this.Bytes, original + 2, grown, directory + 2, originalEntriesLength);
        for (int i = 0; i < entries.Count; i++)
        {
            Span<byte> entry = grown.AsSpan(directory + 2 + originalEntriesLength + (i * EntrySize), EntrySize);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, entries[i].Tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(2), entries[i].Type);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(4), entries[i].Count);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(8), entries[i].Offset);
        }

        Array.Copy(this.Bytes, this.NextDirectoryField(original), grown, directory + 2 + originalEntriesLength + (entries.Count * EntrySize), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(grown.AsSpan(4), (uint)directory);
        this.Bytes = grown;
        return this;
    }

    public Cr2FileEditor Truncate(int length)
    {
        this.Bytes = this.Bytes.AsSpan(0, length).ToArray();
        return this;
    }

    /// <summary>
    /// Gets the offset of a tag's value: in the entry when it fits in four bytes, or else where the entry points.
    /// </summary>
    private int ValueOffset(int directory, ushort tag)
    {
        int entry = this.EntryOffset(directory, tag);
        int size = this.ReadUInt16(entry + 2) switch
        {
            3 => 2,
            4 => 4,
            _ => 1,
        };

        return size * this.ReadUInt32(entry + 4) <= 4 ? entry + 8 : (int)this.ReadUInt32(entry + 8);
    }
}
