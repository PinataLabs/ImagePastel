// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Reads the headers in front of a lossless CRX image, which give the length of each coded plane.
/// </summary>
/// <remarks>
/// The numbers in the comments are the entries of docs/cr3/crx.md, which give the source of each value.
/// </remarks>
internal static class CrxHeaders
{
    public const int PlanesPerTile = 4;

    // Entry 1. A header is a marker, the length of its fields, the length of the data and one more 32-bit field.
    private const int HeaderLength = 12;
    private const uint TileMarker = 0xFF010008;
    private const uint PlaneMarker = 0xFF020008;
    private const uint SubbandMarker = 0xFF030008;

    // Entry 2. A plane has its number in the top four bits, and one flag that every lossless sample sets.
    private const int PlaneNumberShift = 28;
    private const uint PlaneFlags = 0x08000000;

    // Entry 2. The low 19 bits of a subband's field are the padding. The rest is the same in every lossless sample.
    private const int PaddingBits = 19;
    private const uint SubbandFlags = 4;

    // Entry 3.
    private const int Alignment = 8;

    /// <summary>
    /// Gets the length of all the headers of an image.
    /// </summary>
    /// <param name="tileCount">The number of tiles.</param>
    /// <returns>The length in bytes, padding included.</returns>
    public static int GetLength(int tileCount)
    {
        int length = tileCount * HeaderLength * (1 + (2 * PlanesPerTile));
        return (length + Alignment - 1) / Alignment * Alignment;
    }

    /// <summary>
    /// Reads the headers and checks that the lengths they state agree with each other and with the track.
    /// </summary>
    /// <param name="image">The image. <see cref="CrxDecoder"/> has checked that its form is supported.</param>
    /// <param name="headers">The headers, <see cref="GetLength"/> bytes.</param>
    /// <returns>The planes, in file order.</returns>
    /// <exception cref="InvalidImageContentException">The headers are not valid.</exception>
    /// <exception cref="NotSupportedException">A header has flags that no known lossless file has.</exception>
    public static CrxPlane[] Read(Cr3RawImage image, ReadOnlySpan<byte> headers)
    {
        var planes = new CrxPlane[image.TileColumns * PlanesPerTile];
        var planeSize = new Size(image.TileSize.Width / 2, image.TileSize.Height / 2);
        long offset = 0;
        for (int tile = 0; tile < image.TileColumns; tile++)
        {
            uint tileLength = ReadHeader(ref headers, TileMarker, out uint tileField);
            if (tileField != (uint)tile << 16)
            {
                throw UnknownFlags("tile", tileField);
            }

            long tileStart = offset;
            for (int plane = 0; plane < PlanesPerTile; plane++)
            {
                uint planeLength = ReadHeader(ref headers, PlaneMarker, out uint planeField);
                if (planeField != ((uint)plane << PlaneNumberShift | PlaneFlags))
                {
                    throw UnknownFlags("plane", planeField);
                }

                uint length = ReadHeader(ref headers, SubbandMarker, out uint subbandField);
                if (subbandField >> PaddingBits != SubbandFlags)
                {
                    throw UnknownFlags("subband", subbandField);
                }

                uint padding = subbandField & ((1 << PaddingBits) - 1);
                if (length != planeLength || length > int.MaxValue || padding >= length)
                {
                    throw new InvalidImageContentException(
                        $"CR3 raw plane {plane} of tile {tile} has {planeLength} bytes, but its subband has {length} with {padding} of padding.");
                }

                // Entry 5: the planes are the four places of the CFA block, row by row. Entry 6: tiles lie side by side.
                var origin = new Point((tile * image.TileSize.Width) + (plane & 1), plane >> 1);
                planes[(tile * PlanesPerTile) + plane] = new CrxPlane(origin, planeSize, offset, (int)(length - padding));
                offset += length;
            }

            if (offset - tileStart != tileLength)
            {
                throw new InvalidImageContentException($"CR3 raw tile {tile} has {tileLength} bytes, but its planes have {offset - tileStart}.");
            }
        }

        foreach (byte padding in headers)
        {
            if (padding != 0)
            {
                throw new InvalidImageContentException("CR3 raw image has data between its headers and its planes.");
            }
        }

        long expected = image.Data.Length - image.HeadersLength;
        if (offset != expected)
        {
            throw new InvalidImageContentException($"CR3 raw planes have {offset} bytes, but the track has {expected}.");
        }

        return planes;
    }

    private static uint ReadHeader(ref ReadOnlySpan<byte> headers, uint marker, out uint field)
    {
        uint found = BinaryPrimitives.ReadUInt32BigEndian(headers);
        if (found != marker)
        {
            throw new InvalidImageContentException($"CR3 raw image has the header 0x{found:X8} where 0x{marker:X8} belongs.");
        }

        uint length = BinaryPrimitives.ReadUInt32BigEndian(headers.Slice(4));
        field = BinaryPrimitives.ReadUInt32BigEndian(headers.Slice(8));
        headers = headers.Slice(HeaderLength);
        return length;
    }

    private static NotSupportedException UnknownFlags(string header, uint field)
        => new($"This CR3 raw image has a {header} header with the unknown field 0x{field:X8}, which is not supported.");
}
