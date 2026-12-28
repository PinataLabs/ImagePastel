// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Canon;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Reads the CTMD sample: little-endian records, each a 32-bit length that counts the whole record, a 16-bit
/// type, 6 more header bytes and a payload. The payload of record types 7, 8 and 9 is a run of blocks, each a
/// 32-bit length that counts the whole block, a 32-bit tag and a TIFF structure (canon_cr3 readme, "CTMD";
/// ExifTool Canon CTMD tags; the CR3 samples).
/// </summary>
internal static class Cr3TimedMetadata
{
    // The samples have at most 8 records and 2 blocks in a record.
    private const int MaxEntryCount = 256;

    private const int RecordHeaderSize = 12;

    private const int BlockHeaderSize = 8;

    // In every CR3 sample, ColorData is in the MakerNote of the type 8 record. CMT3 does not have it.
    private const ushort ColorRecordType = 8;

    private const uint MakerNoteTag = 0x927C;

    /// <summary>
    /// Reads the MakerNote that holds the ColorData. Records of other types are skipped by their length.
    /// </summary>
    /// <param name="stream">The stream of the file.</param>
    /// <param name="sample">The CTMD sample, which lies inside the file.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The MakerNote, or null when the sample has none.</returns>
    /// <exception cref="InvalidImageContentException">
    /// A record or a block does not fit, there are two such MakerNotes, or the MakerNote is broken.
    /// </exception>
    public static CanonMakerNote ReadColorMakerNote(Stream stream, Cr3Range sample, CancellationToken cancellationToken)
    {
        CanonMakerNote makerNote = null;
        Span<byte> header = stackalloc byte[RecordHeaderSize];
        long position = sample.Offset;
        long end = sample.Offset + sample.Length;
        for (int count = 0; position < end; count++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count == MaxEntryCount || end - position < RecordHeaderSize)
            {
                throw new InvalidImageContentException("CR3 timed metadata has too many records or ends inside one.");
            }

            Cr3BoxReader.Fill(stream, position, header);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(header);
            if (length < RecordHeaderSize || length > end - position)
            {
                throw new InvalidImageContentException($"CR3 timed metadata record of {length} bytes does not fit its sample.");
            }

            if (BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(4)) == ColorRecordType)
            {
                var payload = new Cr3Range(position + RecordHeaderSize, length - RecordHeaderSize);
                CanonMakerNote found = ReadMakerNoteBlock(stream, payload);
                if (makerNote is not null && found is not null)
                {
                    throw new InvalidImageContentException("CR3 timed metadata has two ColorData MakerNotes.");
                }

                makerNote ??= found;
            }

            position += length;
        }

        return makerNote;
    }

    private static CanonMakerNote ReadMakerNoteBlock(Stream stream, Cr3Range payload)
    {
        CanonMakerNote makerNote = null;
        Span<byte> header = stackalloc byte[BlockHeaderSize];
        long position = payload.Offset;
        long end = payload.Offset + payload.Length;
        for (int count = 0; position < end; count++)
        {
            if (count == MaxEntryCount || end - position < BlockHeaderSize)
            {
                throw new InvalidImageContentException("CR3 timed metadata record has too many blocks or ends inside one.");
            }

            Cr3BoxReader.Fill(stream, position, header);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(header);
            if (length < BlockHeaderSize || length > end - position)
            {
                throw new InvalidImageContentException($"CR3 timed metadata block of {length} bytes does not fit its record.");
            }

            if (BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(4)) == MakerNoteTag)
            {
                if (makerNote is not null)
                {
                    throw new InvalidImageContentException("CR3 timed metadata has two ColorData MakerNotes.");
                }

                var tiff = new Cr3Range(position + BlockHeaderSize, length - BlockHeaderSize);
                makerNote = CanonMakerNote.ReadTiffBlock(tiff.ReadBytes(stream, CanonTiffBlock.MaxLength));
            }

            position += length;
        }

        return makerNote;
    }
}
