// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Reads the headers in front of a CRX image, which give the length of each coded part and its quantizer.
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

    // Entry 35. In version 0x200 the headers of a tile and of a subband have two more fields.
    private const int LongHeaderLength = 20;
    private const uint LongTileMarker = 0xFF110010;
    private const uint PlaneMarkerWithMap = 0xFF120008;
    private const uint LongSubbandMarker = 0xFF130010;
    private const uint LongTileFlags = 0x4000;
    private const int LongPaddingShift = 16;

    // Entry 2. A plane has its number in the top four bits, and one flag that every sample sets.
    private const int PlaneNumberShift = 28;
    private const uint PlaneFlags = 0x08000000;

    // Entries 2, 34 and 35. A subband has its number in the top four bits. In version 0x100 the low 19 bits are the
    // padding, and the nine bits above them the quantizer parameter.
    private const int SubbandNumberShift = 28;
    private const int PaddingBits = 19;
    private const uint MaxField = (1U << SubbandNumberShift) - 1;

    // Entry 59. The numbers of the samples are at most 16.
    private const uint MaxStepNumber = ushort.MaxValue;

    // Entry 3.
    private const int Alignment = 8;

    /// <summary>
    /// Gets the length of all the headers of an image.
    /// </summary>
    /// <param name="form">The form of the image.</param>
    /// <param name="tileCount">The number of tiles.</param>
    /// <returns>The length in bytes, padding included.</returns>
    public static int GetLength(CrxForm form, int tileCount)
    {
        int longLength = form == CrxForm.QuantizerMap ? LongHeaderLength : HeaderLength;
        int length = tileCount * (longLength + (PlanesPerTile * (HeaderLength + (GetBandCount(form) * longLength))));
        return (length + Alignment - 1) / Alignment * Alignment;
    }

    /// <summary>
    /// Reads the headers and checks that the lengths they state agree with each other and with the track.
    /// </summary>
    /// <param name="image">The image. <see cref="CrxDecoder"/> has checked that its form is supported.</param>
    /// <param name="headers">The headers, <see cref="GetLength"/> bytes.</param>
    /// <param name="quantizerMap">The coded quantizer map, counted from the end of the headers. It is empty if there is none.</param>
    /// <returns>The planes, in file order.</returns>
    /// <exception cref="InvalidImageContentException">The headers are not valid.</exception>
    /// <exception cref="NotSupportedException">A header has flags that no known file has.</exception>
    public static CrxPlane[] Read(Cr3RawImage image, ReadOnlySpan<byte> headers, out (long Offset, int Length) quantizerMap)
    {
        bool hasMap = image.Form == CrxForm.QuantizerMap;
        quantizerMap = default;
        var planes = new CrxPlane[image.TileColumns * PlanesPerTile];
        var planeSize = new Size(image.TileSize.Width / 2, image.TileSize.Height / 2);
        long offset = 0;
        for (int tile = 0; tile < image.TileColumns; tile++)
        {
            uint tileLength = ReadHeader(ref headers, hasMap ? LongTileMarker : TileMarker, out uint tileField);
            if (tileField != ((uint)tile << 16 | (hasMap ? LongTileFlags : 0)))
            {
                throw UnknownFlags("tile", tileField);
            }

            long tileStart = offset;
            if (hasMap)
            {
                quantizerMap = ReadMapFields(ref headers, offset, out uint padding);
                offset += quantizerMap.Length + padding;
            }

            for (int plane = 0; plane < PlanesPerTile; plane++)
            {
                uint planeLength = ReadHeader(ref headers, hasMap ? PlaneMarkerWithMap : PlaneMarker, out uint planeField);
                if (planeField != ((uint)plane << PlaneNumberShift | PlaneFlags))
                {
                    throw UnknownFlags("plane", planeField);
                }

                long planeStart = offset;
                var subbands = new CrxSubband[GetBandCount(image.Form)];
                for (int band = 0; band < subbands.Length; band++)
                {
                    subbands[band] = ReadSubband(ref headers, image.Form, band, ref offset);
                }

                if (offset - planeStart != planeLength)
                {
                    throw new InvalidImageContentException(
                        $"CR3 raw plane {plane} of tile {tile} has {planeLength} bytes, but its subbands have {offset - planeStart}.");
                }

                // Entry 5: the planes are the four places of the CFA block, row by row. Entry 6: tiles lie side by side.
                var origin = new Point((tile * image.TileSize.Width) + (plane & 1), plane >> 1);
                planes[(tile * PlanesPerTile) + plane] = new CrxPlane(origin, planeSize, subbands, tile > 0, tile < image.TileColumns - 1);
            }

            if (offset - tileStart != tileLength)
            {
                throw new InvalidImageContentException($"CR3 raw tile {tile} has {tileLength} bytes, but its parts have {offset - tileStart}.");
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

    private static int GetBandCount(CrxForm form) => form == CrxForm.Lossless ? 1 : CrxWaveletPlaneDecoder.BandCount;

    // Entry 35. The length of the map does not include its padding, unlike that of a subband.
    private static (long Offset, int Length) ReadMapFields(ref ReadOnlySpan<byte> headers, long offset, out uint padding)
    {
        uint length = ReadField(ref headers);
        padding = ReadLongPadding(ref headers, "tile");
        if (length > int.MaxValue)
        {
            throw new InvalidImageContentException($"CR3 quantizer map has {length} bytes.");
        }

        return (offset, (int)length);
    }

    private static CrxSubband ReadSubband(ref ReadOnlySpan<byte> headers, CrxForm form, int band, ref long offset)
    {
        bool hasMap = form == CrxForm.QuantizerMap;
        uint length = ReadHeader(ref headers, hasMap ? LongSubbandMarker : SubbandMarker, out uint field);
        if (field >> SubbandNumberShift != (uint)band)
        {
            throw UnknownFlags("subband", field);
        }

        uint stepScale = 0;
        uint stepOffset;
        uint padding;
        if (hasMap)
        {
            stepScale = field & MaxField;
            stepOffset = ReadField(ref headers);
            if (stepScale > MaxStepNumber || stepOffset > MaxStepNumber)
            {
                throw new NotSupportedException($"This CR3 raw image has a subband with the step scale {stepScale} and the step offset {stepOffset}, which is not supported.");
            }

            padding = ReadLongPadding(ref headers, "subband");
        }
        else
        {
            uint parameter = (field & MaxField) >> PaddingBits;
            bool isKnown = form == CrxForm.Lossless
                ? parameter == CrxQuantizer.MinParameter
                : parameter is >= CrxQuantizer.MinParameter and <= CrxQuantizer.MaxParameter;
            if (!isKnown)
            {
                throw new NotSupportedException($"This CR3 raw image has a subband with the quantizer parameter {parameter}, which is not supported.");
            }

            stepOffset = (uint)CrxQuantizer.GetStep((int)parameter);
            padding = field & ((1 << PaddingBits) - 1);
        }

        if (length > int.MaxValue || padding >= length)
        {
            throw new InvalidImageContentException($"CR3 raw subband has {length} bytes with {padding} of padding.");
        }

        var subband = new CrxSubband(offset, (int)(length - padding), (int)stepScale, (int)stepOffset);
        offset += length;
        return subband;
    }

    private static uint ReadHeader(ref ReadOnlySpan<byte> headers, uint marker, out uint field)
    {
        uint found = ReadField(ref headers);
        if (found != marker)
        {
            throw new InvalidImageContentException($"CR3 raw image has the header 0x{found:X8} where 0x{marker:X8} belongs.");
        }

        uint length = ReadField(ref headers);
        field = ReadField(ref headers);
        return length;
    }

    private static uint ReadLongPadding(ref ReadOnlySpan<byte> headers, string header)
    {
        uint field = ReadField(ref headers);
        if ((ushort)field != 0)
        {
            throw UnknownFlags(header, field);
        }

        return field >> LongPaddingShift;
    }

    private static uint ReadField(ref ReadOnlySpan<byte> headers)
    {
        uint field = BinaryPrimitives.ReadUInt32BigEndian(headers);
        headers = headers.Slice(sizeof(uint));
        return field;
    }

    private static NotSupportedException UnknownFlags(string header, uint field)
        => new($"This CR3 raw image has a {header} header with the unknown field 0x{field:X8}, which is not supported.");
}
