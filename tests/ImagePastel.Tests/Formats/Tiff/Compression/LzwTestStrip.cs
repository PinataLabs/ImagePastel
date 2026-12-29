// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff.Compression;

/// <summary>
/// Writes LZW strips from the rules of TIFF 6.0, section 13, without the encoder of the library.
/// </summary>
internal static class LzwTestStrip
{
    private const int ClearCode = 256;
    private const int EndMarker = 257;

    /// <summary>
    /// Creates data that LZW stores with one code for each byte, because no two bytes that follow each other occur twice.
    /// </summary>
    public static byte[] CreateData(int length)
    {
        byte[] data = new byte[length];
        for (int i = 1; i < length; i++)
        {
            int step = (2 * ((i - 1) / 256)) + 1;
            data[i] = (byte)(data[i - 1] + step);
        }

        return data;
    }

    /// <summary>
    /// Writes data from <see cref="CreateData"/> as a strip, with an end marker of the given width in bits.
    /// </summary>
    public static byte[] Write(byte[] data, int endMarkerWidth)
    {
        List<byte> bytes = new();
        int buffer = 0;
        int bufferedBits = 0;

        void WriteCode(int code, int width)
        {
            buffer = (buffer << width) | code;
            bufferedBits += width;
            while (bufferedBits >= 8)
            {
                bufferedBits -= 8;
                bytes.Add((byte)(buffer >> bufferedBits));
            }

            buffer &= (1 << bufferedBits) - 1;
        }

        int codeWidth = 9;
        int lastEntry = 256;
        WriteCode(ClearCode, codeWidth);
        foreach (byte value in data)
        {
            WriteCode(value, codeWidth);

            // The first code after a clear code gives no entry, so the first entry is 258.
            lastEntry++;
            if (lastEntry == 4094)
            {
                WriteCode(ClearCode, codeWidth);
                codeWidth = 9;
                lastEntry = 256;
            }
            else if (lastEntry == (1 << codeWidth) - 2)
            {
                codeWidth++;
            }
        }

        WriteCode(EndMarker, endMarkerWidth);
        if (bufferedBits > 0)
        {
            WriteCode(0, 8 - bufferedBits);
        }

        return bytes.ToArray();
    }
}
