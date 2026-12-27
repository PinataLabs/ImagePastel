// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// The frame header (SOF3) of the lossless JPEG in the raw strip. Reading it decodes no samples.
/// </summary>
internal readonly struct Cr2FrameHeader
{
    private const byte MarkerPrefix = 0xFF;
    private const byte Soi = 0xD8;
    private const byte Eoi = 0xD9;
    private const byte Sof3 = 0xC3;
    private const byte Sos = 0xDA;

    // ITU T.81 B.2.2: the length, precision, lines, samples per line and component count, then three bytes
    // for each component.
    private const int FixedBodyLength = 8;
    private const int MaxComponents = 4;

    private Cr2FrameHeader(int precision, int componentCount, Cr2RawKind kind)
    {
        this.Precision = precision;
        this.ComponentCount = componentCount;
        this.Kind = kind;
    }

    /// <summary>
    /// Gets the bits per sample.
    /// </summary>
    public int Precision { get; }

    /// <summary>
    /// Gets the number of components.
    /// </summary>
    public int ComponentCount { get; }

    /// <summary>
    /// Gets what the components say about the file: a raw mosaic has two or four components of the same
    /// size, and an sRAW or mRAW file has three YCbCr components: luma sampled 2x1 (sRAW) or 2x2 (mRAW), and
    /// two colour differences sampled 1x1 (tests/Images/Input/Cr2/README.md, the samples table).
    /// </summary>
    public Cr2RawKind Kind { get; }

    /// <summary>
    /// Reads the frame header of the lossless JPEG in the raw strip.
    /// </summary>
    /// <param name="stream">The stream of the file.</param>
    /// <param name="offset">The offset of the raw strip.</param>
    /// <param name="length">The length of the raw strip.</param>
    /// <returns>The frame header.</returns>
    /// <exception cref="InvalidImageContentException">The strip does not start with a lossless JPEG frame header.</exception>
    public static Cr2FrameHeader Read(Stream stream, long offset, long length)
    {
        long end = offset + length;
        stream.Position = offset;
        Span<byte> bytes = stackalloc byte[FixedBodyLength + (3 * MaxComponents)];
        if (stream.Read(bytes.Slice(0, 2)) != 2 || bytes[0] != MarkerPrefix || bytes[1] != Soi)
        {
            throw new InvalidImageContentException("CR2 raw strip does not start with a JPEG.");
        }

        while (true)
        {
            byte marker = ReadMarker(stream, end);
            if (marker == Sof3)
            {
                return ReadSof3(stream, end, bytes);
            }

            if (marker is Sos or Eoi)
            {
                throw new InvalidImageContentException("CR2 raw strip's JPEG has no lossless frame header (SOF3).");
            }

            // The markers without a length are SOI, TEM (0x01) and RST0 to RST7 (T.81 B.1.1.3).
            if (marker is Soi or 0x01 or (>= 0xD0 and <= 0xD7))
            {
                continue;
            }

            if (stream.Read(bytes.Slice(0, 2)) != 2)
            {
                throw new InvalidImageContentException("CR2 raw strip ends inside a JPEG marker.");
            }

            int segmentLength = (bytes[0] << 8) | bytes[1];
            if (segmentLength < 2 || stream.Position + segmentLength - 2 > end)
            {
                throw new InvalidImageContentException($"CR2 raw strip's JPEG marker {marker:X2} has a bad length.");
            }

            stream.Position += segmentLength - 2;
        }
    }

    private static byte ReadMarker(Stream stream, long end)
    {
        int value;
        do
        {
            value = stream.Position < end ? stream.ReadByte() : -1;
        }
        while (value >= 0 && value != MarkerPrefix);

        // Any number of 0xFF fill bytes may come before the marker code (T.81 B.1.1.2).
        while (value == MarkerPrefix)
        {
            value = stream.Position < end ? stream.ReadByte() : -1;
        }

        if (value <= 0)
        {
            throw new InvalidImageContentException("CR2 raw strip ends before its JPEG frame header.");
        }

        return (byte)value;
    }

    private static Cr2FrameHeader ReadSof3(Stream stream, long end, Span<byte> bytes)
    {
        if (stream.Read(bytes.Slice(0, FixedBodyLength)) != FixedBodyLength)
        {
            throw new InvalidImageContentException("CR2 raw strip ends inside its JPEG frame header.");
        }

        int segmentLength = (bytes[0] << 8) | bytes[1];
        int precision = bytes[2];
        int height = (bytes[3] << 8) | bytes[4];
        int width = (bytes[5] << 8) | bytes[6];
        int componentCount = bytes[7];

        // ITU T.81 B.2.2 and H.1.2.1: a lossless frame has a precision of 2 to 16 bits.
        if (precision is < 2 or > 16 || height == 0 || width == 0 || componentCount is < 1 or > MaxComponents
            || segmentLength != FixedBodyLength + (3 * componentCount) || stream.Position + (3 * componentCount) > end)
        {
            throw new InvalidImageContentException("CR2 raw strip has an invalid lossless JPEG frame header.");
        }

        Span<byte> components = bytes.Slice(0, 3 * componentCount);
        if (stream.Read(components) != components.Length)
        {
            throw new InvalidImageContentException("CR2 raw strip ends inside its JPEG frame header.");
        }

        // Each component's second byte holds its sampling factors, horizontal in the high half (T.81 B.2.2).
        Cr2RawKind kind = Cr2RawKind.Raw;
        if (componentCount == 3)
        {
            kind = components[1] switch
            {
                0x21 => Cr2RawKind.SRaw,
                0x22 => Cr2RawKind.MRaw,
                _ => throw new InvalidImageContentException("CR2 raw strip has three components whose first is sampled neither 2x1 (sRAW) nor 2x2 (mRAW)."),
            };

            if (components[4] != 0x11 || components[7] != 0x11)
            {
                throw new InvalidImageContentException("CR2 sRAW or mRAW image has a colour component that is not sampled 1x1.");
            }
        }

        return new Cr2FrameHeader(precision, componentCount, kind);
    }
}
