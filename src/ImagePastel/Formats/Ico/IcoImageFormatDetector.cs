// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// Detects Windows icons and cursors from their first bytes.
/// </summary>
public sealed class IcoImageFormatDetector : IImageFormatDetector
{
    /// <inheritdoc/>
    public int HeaderSize => IcoConstants.FileHeaderSize + IcoConstants.DirectoryRecordSize;

    /// <inheritdoc/>
    public IImageFormat DetectFormat(ReadOnlySpan<byte> header)
    {
        if (header.Length < this.HeaderSize || BinaryPrimitives.ReadUInt16LittleEndian(header) != 0)
        {
            return null;
        }

        // The file header alone is a weak signature, so the first entry must also have data after the directory.
        int count = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(4));
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(14));
        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(18));
        if (count == 0 || length == 0 || offset < IcoConstants.FileHeaderSize + (count * IcoConstants.DirectoryRecordSize))
        {
            return null;
        }

        return BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(2)) switch
        {
            IcoConstants.IconFileType => IcoFormat.Instance,
            IcoConstants.CursorFileType => CurFormat.Instance,
            _ => null
        };
    }
}
