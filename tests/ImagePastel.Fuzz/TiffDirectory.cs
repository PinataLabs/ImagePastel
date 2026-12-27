// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace PinataLabs.ImagePastel.Fuzz;

/// <summary>
/// A directory of a CR2 sample with its values, which can be written back as a small file. It trusts the file.
/// </summary>
internal sealed class TiffDirectory
{
    public const ushort Model = 0x0110;
    public const ushort StripOffsets = 0x0111;
    public const ushort StripByteCounts = 0x0117;
    public const ushort Exif = 0x8769;
    public const ushort MakerNote = 0x927C;
    public const ushort SensorInfo = 0x00E0;
    public const ushort Slices = 0xC640;

    private const ushort Gps = 0x8825;
    private const ushort ColorData = 0x4001;
    private const ushort ThumbnailOffset = 0x0201;
    private const ushort ThumbnailLength = 0x0202;

    private const int HeaderSize = 16;
    private const int EntrySize = 12;
    private const int RawIndex = 3;

    // The decoder does not read the MakerNote's long values, except for ColorData. Every other byte of a seed makes a
    // mutation less likely to hit a field that matters.
    private const int MaxValueLength = 100;

    private readonly List<Entry> entries = [];

    public static TiffDirectory[] ReadChain(byte[] file)
    {
        if (file.Length < HeaderSize || !file.AsSpan(0, 4).SequenceEqual("II*\0"u8))
        {
            throw new InvalidDataException("The sample is not a CR2 file. If it is a Git LFS pointer, run 'git lfs pull'.");
        }

        List<TiffDirectory> chain = [];
        int offset = (int)ReadUInt32(file, 4);
        while (offset != 0)
        {
            chain.Add(Read(file, offset));
            offset = (int)ReadUInt32(file, offset + 2 + (ReadUInt16(file, offset) * EntrySize));
        }

        return chain.ToArray();
    }

    public static byte[] WriteChain(TiffDirectory[] chain, byte[] preview, byte[] rawStrip)
    {
        // The image data follows the directories, whose length does not depend on the offsets they hold.
        int length = WriteDirectories(chain, default, default).Length;
        byte[] directories = WriteDirectories(chain, new Extent(length, preview.Length), new Extent(length + preview.Length, rawStrip.Length));
        return [.. directories, .. preview, .. rawStrip];
    }

    public TiffDirectory Child(ushort tag) => this.Find(tag).Child;

    public ushort[] GetShorts(ushort tag) => MemoryMarshal.Cast<byte, ushort>(this.Find(tag).Value).ToArray();

    public byte[] GetBytes(ushort offsetTag, ushort lengthTag, byte[] file)
        => file.AsSpan((int)ReadUInt32(this.Find(offsetTag).Value, 0), (int)ReadUInt32(this.Find(lengthTag).Value, 0)).ToArray();

    public void Set(ushort tag, ushort[] values) => this.Set(tag, MemoryMarshal.AsBytes(values.AsSpan()).ToArray());

    public void Set(ushort tag, byte[] value)
    {
        Entry entry = this.Find(tag);
        entry.Value = value;
        entry.Count = value.Length / TypeSize(entry.Type);
    }

    private static TiffDirectory Read(byte[] file, int offset)
    {
        TiffDirectory directory = new();
        int count = ReadUInt16(file, offset);
        for (int i = 0; i < count; i++)
        {
            int position = offset + 2 + (i * EntrySize);
            Entry entry = new() { Tag = ReadUInt16(file, position), Type = ReadUInt16(file, position + 2), Count = (int)ReadUInt32(file, position + 4) };
            int length = entry.Count * TypeSize(entry.Type);
            int valueOffset = length <= 4 ? position + 8 : (int)ReadUInt32(file, position + 8);
            if (entry.Tag is Exif or Gps)
            {
                entry.Child = Read(file, (int)ReadUInt32(file, position + 8));
            }
            else if (entry.Tag == MakerNote)
            {
                entry.Child = Read(file, valueOffset);
            }
            else if (length > MaxValueLength && entry.Tag != ColorData)
            {
                continue;
            }

            entry.Value = entry.Child is null ? file.AsSpan(valueOffset, length).ToArray() : new byte[4];
            directory.entries.Add(entry);
        }

        return directory;
    }

    private static byte[] WriteDirectories(TiffDirectory[] chain, Extent preview, Extent raw)
    {
        List<byte> file = [.. "II*\0"u8, HeaderSize, 0, 0, 0, .. "CR"u8, 2, 0, 0, 0, 0, 0];
        int nextField = 4;
        for (int i = 0; i < chain.Length; i++)
        {
            int offset = chain[i].Write(file, i == RawIndex ? raw : preview);
            WriteUInt32(file, nextField, (uint)offset);
            nextField = offset + 2 + (chain[i].entries.Count * EntrySize);
            if (i == RawIndex)
            {
                WriteUInt32(file, HeaderSize - 4, (uint)offset);
            }
        }

        return file.ToArray();
    }

    private static int TypeSize(ushort type) => type switch
    {
        3 or 8 => 2,
        4 or 9 or 11 => 4,
        5 or 10 or 12 => 8,
        _ => 1,
    };

    private static ushort ReadUInt16(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset));

    private static uint ReadUInt32(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));

    private static void WriteUInt16(List<byte> file, int offset, ushort value)
        => BinaryPrimitives.WriteUInt16LittleEndian(CollectionsMarshal.AsSpan(file).Slice(offset), value);

    private static void WriteUInt32(List<byte> file, int offset, uint value)
        => BinaryPrimitives.WriteUInt32LittleEndian(CollectionsMarshal.AsSpan(file).Slice(offset), value);

    private Entry Find(ushort tag) => this.entries.First(e => e.Tag == tag);

    private int Write(List<byte> file, Extent imageData)
    {
        int start = file.Count;
        file.AddRange(new byte[2 + (this.entries.Count * EntrySize) + 4]);
        WriteUInt16(file, start, (ushort)this.entries.Count);
        for (int i = 0; i < this.entries.Count; i++)
        {
            Entry entry = this.entries[i];
            int position = start + 2 + (i * EntrySize);
            int count = entry.Count;
            byte[] value = entry.Value;
            if (entry.Child is not null)
            {
                int childOffset = entry.Child.Write(file, imageData);
                count = entry.Tag == MakerNote ? file.Count - childOffset : 1;
                value = BitConverter.GetBytes(childOffset);
            }
            else if (entry.Tag is StripOffsets or ThumbnailOffset)
            {
                value = BitConverter.GetBytes(imageData.Offset);
            }
            else if (entry.Tag is StripByteCounts or ThumbnailLength)
            {
                value = BitConverter.GetBytes(imageData.Length);
            }

            WriteUInt16(file, position, entry.Tag);
            WriteUInt16(file, position + 2, entry.Type);
            WriteUInt32(file, position + 4, (uint)count);
            if (value.Length > 4)
            {
                WriteUInt32(file, position + 8, (uint)file.Count);
                file.AddRange(value);
            }
            else
            {
                value.CopyTo(CollectionsMarshal.AsSpan(file).Slice(position + 8));
            }
        }

        return start;
    }

    private readonly record struct Extent(int Offset, int Length);

    private sealed class Entry
    {
        public ushort Tag { get; init; }

        public ushort Type { get; init; }

        public int Count { get; set; }

        public byte[] Value { get; set; }

        public TiffDirectory Child { get; set; }
    }
}
