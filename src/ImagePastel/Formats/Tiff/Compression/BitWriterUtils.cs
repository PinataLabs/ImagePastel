// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Tiff.Compression;

internal static class BitWriterUtils
{
    public static void WriteBits(Span<byte> buffer, int pos, uint count, byte value)
    {
        int bitPos = pos % 8;
        int bufferPos = pos / 8;
        int remaining = (int)count;

        while (remaining > 0 && bitPos != 0)
        {
            WriteBit(buffer, bufferPos, bitPos, value);
            remaining--;
            bitPos++;
            if (bitPos == 8)
            {
                bitPos = 0;
                bufferPos++;
            }
        }

        int wholeBytes = remaining / 8;
        buffer.Slice(bufferPos, wholeBytes).Fill(value == 1 ? (byte)0xFF : (byte)0);
        bufferPos += wholeBytes;
        remaining -= wholeBytes * 8;

        for (int i = 0; i < remaining; i++)
        {
            WriteBit(buffer, bufferPos, i, value);
        }
    }

    private static void WriteBit(Span<byte> buffer, int bufferPos, int bitPos, byte value)
    {
        if (value == 1)
        {
            WriteBit(buffer, bufferPos, bitPos);
        }
        else
        {
            WriteZeroBit(buffer, bufferPos, bitPos);
        }
    }

    public static void WriteBit(Span<byte> buffer, int bufferPos, int bitPos) => buffer[bufferPos] |= (byte)(1 << (7 - bitPos));

    public static void WriteZeroBit(Span<byte> buffer, int bufferPos, int bitPos) => buffer[bufferPos] = (byte)(buffer[bufferPos] & ~(1 << (7 - bitPos)));
}
