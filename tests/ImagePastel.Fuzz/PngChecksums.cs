// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;

namespace PinataLabs.ImagePastel.Fuzz;

/// <summary>
/// Corrects the checksums of PNG images inside an input. Without this, the decoder rejects nearly every changed PNG
/// for its checksum, and the code behind that check is not fuzzed.
/// </summary>
internal static class PngChecksums
{
    private static readonly uint[] Table = CreateTable();

    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static void Repair(Span<byte> data)
    {
        for (int start = data.IndexOf(Signature); start >= 0; start = data.IndexOf(Signature))
        {
            data = data[(start + Signature.Length)..];
            Span<byte> chunks = data;

            // A chunk is its length, its type, its data and the checksum of the type and data.
            while (chunks.Length >= 12)
            {
                uint length = BinaryPrimitives.ReadUInt32BigEndian(chunks);
                if (length > chunks.Length - 12)
                {
                    break;
                }

                int end = (int)length + 8;
                BinaryPrimitives.WriteUInt32BigEndian(chunks[end..], Calculate(chunks[4..end]));
                chunks = chunks[(end + 4)..];
            }
        }
    }

    private static uint Calculate(ReadOnlySpan<byte> data)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in data)
        {
            crc = Table[(byte)(crc ^ value)] ^ (crc >> 8);
        }

        return ~crc;
    }

    private static uint[] CreateTable()
    {
        uint[] table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint value = i;
            for (int bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
            }

            table[i] = value;
        }

        return table;
    }
}
