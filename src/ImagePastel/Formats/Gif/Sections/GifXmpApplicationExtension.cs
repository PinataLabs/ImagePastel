// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;

namespace PinataLabs.ImagePastel.Formats.Gif;

internal readonly struct GifXmpApplicationExtension : IGifExtension
{
    public GifXmpApplicationExtension(byte[] data) => this.Data = data;

    public byte Label => GifConstants.ApplicationExtensionLabel;

    // size          : 1
    // identifier    : 11
    // magic trailer : 257
    public int ContentLength => (this.Data.Length > 0) ? this.Data.Length + 269 : 0;

    /// <summary>
    /// Gets the raw Data.
    /// </summary>
    public byte[] Data { get; }

    /// <summary>
    /// Creates the extension for a profile. The packet must be UTF-8 without zero bytes, see XMP Specification Part 3, 1.1.2 GIF.
    /// A profile with zero bytes is converted: zero characters at the end are removed, and others become spaces.
    /// </summary>
    /// <param name="profile">The XMP profile, which does not change.</param>
    /// <returns>The extension. It has no data if the profile has no text.</returns>
    public static GifXmpApplicationExtension FromProfile(XmpProfile profile)
    {
        byte[] data = profile.Data ?? Array.Empty<byte>();

        // XML in UTF-16 or UTF-32 always has zero bytes, because '<' has.
        return new GifXmpApplicationExtension(Array.IndexOf(data, (byte)0) < 0 ? data : ConvertToUtf8(data));
    }

    /// <summary>
    /// Reads the XMP metadata from the specified stream.
    /// </summary>
    /// <param name="stream">The stream to read from.</param>
    /// <param name="allocator">The memory allocator.</param>
    /// <returns>The XMP metadata</returns>
    /// <exception cref="ImageFormatException">Thrown if the XMP block is not properly terminated.</exception>
    public static GifXmpApplicationExtension Read(Stream stream, MemoryAllocator allocator)
    {
        byte[] xmpBytes = ReadXmpData(stream, allocator);

        // Exclude the "magic trailer", see XMP Specification Part 3, 1.1.2 GIF
        int xmpLength = xmpBytes.Length - 256; // 257 - unread 0x0
        byte[] buffer = Array.Empty<byte>();
        if (xmpLength > 0)
        {
            buffer = new byte[xmpLength];
            xmpBytes.AsSpan(0, xmpLength).CopyTo(buffer);
            stream.Skip(1); // Skip the terminator.
        }

        return new GifXmpApplicationExtension(buffer);
    }

    public int WriteTo(Span<byte> buffer)
    {
        int bytesWritten = 0;
        buffer[bytesWritten++] = GifConstants.ApplicationBlockSize;

        // Write "XMP DataXMP"
        ReadOnlySpan<byte> idBytes = GifConstants.XmpApplicationIdentificationBytes;
        idBytes.CopyTo(buffer.Slice(bytesWritten));
        bytesWritten += idBytes.Length;

        // XMP Data itself
        this.Data.CopyTo(buffer.Slice(bytesWritten));
        bytesWritten += this.Data.Length;

        // Write the Magic Trailer
        buffer[bytesWritten++] = 0x01;
        for (byte i = 255; i > 0; i--)
        {
            buffer[bytesWritten++] = i;
        }

        buffer[bytesWritten++] = 0x00;

        return this.ContentLength;
    }

    private static byte[] ConvertToUtf8(byte[] data)
    {
        // Without a byte order mark, the zero bytes of the first character, which is ASCII in XML, give the encoding.
        Encoding encoding = data switch
        {
            [0xFF, 0xFE, 0, 0, ..] or [not 0, 0, 0, 0, ..] => Encoding.UTF32,
            [0, 0, 0xFE, 0xFF, ..] or [0, 0, 0, not 0, ..] => new UTF32Encoding(bigEndian: true, byteOrderMark: true),
            [0xFF, 0xFE, ..] or [not 0, 0, ..] => Encoding.Unicode,
            [0xFE, 0xFF, ..] or [0, not 0, ..] => Encoding.BigEndianUnicode,
            _ => Encoding.UTF8
        };

        // Some files have a padding byte after the packet, which is not a whole character.
        int count = data.Length - (data.Length % encoding.GetByteCount("<"));
        string text = encoding.GetString(data, 0, count).TrimEnd('\0', '\u000F').Replace('\0', ' ');

        int start = text.StartsWith('\uFEFF') ? 1 : 0;
        int end = text.IndexOf('>');

        // Remove the XML declaration, because it can name the old encoding. UTF-8 does not need one.
        if (end > 0 && text[end - 1] == '?' && text.AsSpan(start).StartsWith("<?xml") && char.IsWhiteSpace(text[start + 5]))
        {
            start = end + 1;
        }

        return Encoding.UTF8.GetBytes(text.Substring(start));
    }

    private static byte[] ReadXmpData(Stream stream, MemoryAllocator allocator)
    {
        using ChunkedMemoryStream bytes = new(allocator);

        // XMP data doesn't have a fixed length nor is there an indicator of the length.
        // So we simply read one byte at a time until we hit the 0x0 value at the end
        // of the magic trailer or the end of the stream.
        // Using ChunkedMemoryStream reduces the array resize allocation normally associated
        // with writing from a non fixed-size buffer.
        while (true)
        {
            int b = stream.ReadByte();
            if (b <= 0)
            {
                return bytes.ToArray();
            }

            bytes.WriteByte((byte)b);
        }
    }
}
