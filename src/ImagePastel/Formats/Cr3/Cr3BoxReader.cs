// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Reads the boxes of a CR3 file from a seekable stream whose start is the start of the file. It makes every
/// bounds check: a box lies inside its parent, a read lies inside its box and a file range lies inside the file.
/// Box payloads are read only when asked for.
/// </summary>
internal sealed class Cr3BoxReader
{
    /// <summary>
    /// The most boxes one file may have. The samples have fewer than 130.
    /// </summary>
    public const int MaxBoxCount = 1024;

    /// <summary>
    /// The deepest a box may lie. The deepest box read here, IAD1, lies at depth 9.
    /// </summary>
    public const int MaxDepth = 16;

    private const int HeaderSize = 8;

    private const int LargeHeaderSize = 16;

    private readonly Stream stream;

    private readonly CancellationToken cancellationToken;

    private int boxCount;

    public Cr3BoxReader(Stream stream, CancellationToken cancellationToken)
    {
        this.stream = stream;
        this.cancellationToken = cancellationToken;
    }

    /// <summary>
    /// Gets the whole file as the parent of the top-level boxes.
    /// </summary>
    public Cr3Box File => new(0, new Cr3Range(0, this.stream.Length), 0);

    /// <summary>
    /// Gets the one box of a type, which the file must have.
    /// </summary>
    /// <param name="boxes">The boxes of one parent.</param>
    /// <param name="type">The type.</param>
    /// <returns>The box.</returns>
    /// <exception cref="InvalidImageContentException">There is no such box, or more than one.</exception>
    public static Cr3Box Single(List<Cr3Box> boxes, uint type)
        => SingleOrNone(boxes, type)
        ?? throw new InvalidImageContentException($"CR3 file has no '{Cr3BoxType.NameOf(type)}' box where one belongs.");

    /// <summary>
    /// Gets the one box of a type, if there is one.
    /// </summary>
    /// <param name="boxes">The boxes of one parent.</param>
    /// <param name="type">The type.</param>
    /// <returns>The box, or null.</returns>
    /// <exception cref="InvalidImageContentException">There is more than one such box.</exception>
    public static Cr3Box? SingleOrNone(List<Cr3Box> boxes, uint type)
    {
        Cr3Box? found = null;
        foreach (Cr3Box box in boxes)
        {
            if (box.Type != type)
            {
                continue;
            }

            if (found is not null)
            {
                throw new InvalidImageContentException($"CR3 file has two '{Cr3BoxType.NameOf(type)}' boxes where one belongs.");
            }

            found = box;
        }

        return found;
    }

    /// <summary>
    /// Reads the headers of the boxes inside a box.
    /// </summary>
    /// <param name="parent">The box, or <see cref="File"/>.</param>
    /// <param name="fieldsLength">The length of the parent's own fields, which come before its first child.</param>
    /// <returns>The children in file order.</returns>
    /// <exception cref="InvalidImageContentException">
    /// The children do not fill the parent, or the file has too many boxes or nests them too deeply.
    /// </exception>
    public List<Cr3Box> ReadChildren(Cr3Box parent, int fieldsLength = 0)
    {
        this.cancellationToken.ThrowIfCancellationRequested();

        int depth = parent.Depth + 1;
        if (depth > MaxDepth)
        {
            throw new InvalidImageContentException($"CR3 boxes nest more than {MaxDepth} deep.");
        }

        if (fieldsLength > parent.Payload.Length)
        {
            throw TooShort(parent);
        }

        var children = new List<Cr3Box>();
        long position = parent.Payload.Offset + fieldsLength;
        long end = parent.Payload.Offset + parent.Payload.Length;
        Span<byte> header = stackalloc byte[HeaderSize];
        Span<byte> largeSize = stackalloc byte[sizeof(ulong)];
        while (position < end)
        {
            long available = end - position;
            if (available < HeaderSize)
            {
                throw new InvalidImageContentException($"CR3 box at offset {position} is cut short.");
            }

            Fill(this.stream, position, header);
            ulong size = BinaryPrimitives.ReadUInt32BigEndian(header);
            uint type = BinaryPrimitives.ReadUInt32BigEndian(header.Slice(4));
            int headerSize = HeaderSize;

            // ISO/IEC 14496-12: size 1 means a 64-bit size follows the type, and size 0 means the box runs to
            // the end of the file, so only a top-level box may say it.
            if (size == 1)
            {
                if (available < LargeHeaderSize)
                {
                    throw new InvalidImageContentException($"CR3 box at offset {position} is cut short.");
                }

                Fill(this.stream, position + HeaderSize, largeSize);
                size = BinaryPrimitives.ReadUInt64BigEndian(largeSize);
                headerSize = LargeHeaderSize;
            }
            else if (size == 0 && parent.Depth == 0)
            {
                size = (ulong)available;
            }

            if (size < (ulong)headerSize || size > (ulong)available)
            {
                throw new InvalidImageContentException(
                    $"CR3 box '{Cr3BoxType.NameOf(type)}' of {size} bytes at offset {position} does not lie inside its parent.");
            }

            if (++this.boxCount > MaxBoxCount)
            {
                throw new InvalidImageContentException($"CR3 file has more than {MaxBoxCount} boxes.");
            }

            children.Add(new Cr3Box(type, new Cr3Range(position + headerSize, (long)size - headerSize), depth));
            position += (long)size;
        }

        return children;
    }

    /// <summary>
    /// Reads bytes of a box's payload.
    /// </summary>
    /// <param name="box">The box.</param>
    /// <param name="offset">The offset in the payload, which is not negative.</param>
    /// <param name="destination">Takes the bytes, and is filled.</param>
    /// <exception cref="InvalidImageContentException">The payload ends first.</exception>
    public void Read(Cr3Box box, int offset, Span<byte> destination)
    {
        if (destination.Length > box.Payload.Length - offset)
        {
            throw TooShort(box);
        }

        Fill(this.stream, box.Payload.Offset + offset, destination);
    }

    /// <summary>
    /// Reads the whole payload of a box.
    /// </summary>
    /// <param name="box">The box.</param>
    /// <param name="maxLength">The most bytes the payload may have.</param>
    /// <returns>The bytes.</returns>
    /// <exception cref="InvalidImageContentException">The payload is longer than that.</exception>
    public byte[] ReadPayload(Cr3Box box, int maxLength)
    {
        if (box.Payload.Length > maxLength)
        {
            throw new InvalidImageContentException($"CR3 '{Cr3BoxType.NameOf(box.Type)}' box is longer than {maxLength} bytes.");
        }

        byte[] bytes = new byte[(int)box.Payload.Length];
        Fill(this.stream, box.Payload.Offset, bytes);
        return bytes;
    }

    /// <summary>
    /// Makes a range from an offset and a length that the file states.
    /// </summary>
    /// <param name="offset">The offset from the start of the file.</param>
    /// <param name="length">The length.</param>
    /// <returns>The range.</returns>
    /// <exception cref="InvalidImageContentException">The range is empty or does not lie inside the file.</exception>
    public Cr3Range GetSampleRange(ulong offset, uint length)
    {
        ulong fileLength = (ulong)this.stream.Length;
        if (length == 0 || offset > fileLength || length > fileLength - offset)
        {
            throw new InvalidImageContentException(
                $"CR3 sample of {length} bytes at offset {offset} does not lie inside the {fileLength} byte file.");
        }

        return new Cr3Range((long)offset, length);
    }

    private static InvalidImageContentException TooShort(Cr3Box box)
        => new($"CR3 '{Cr3BoxType.NameOf(box.Type)}' box is too short for its fields.");

    /// <summary>
    /// Fills a buffer from a position in the stream.
    /// </summary>
    /// <exception cref="InvalidImageContentException">The stream ends first.</exception>
    public static void Fill(Stream stream, long position, Span<byte> destination)
    {
        stream.Position = position;
        while (!destination.IsEmpty)
        {
            int count = stream.Read(destination);
            if (count == 0)
            {
                throw new InvalidImageContentException("CR3 file ends before its boxes do.");
            }

            destination = destination.Slice(count);
        }
    }
}
