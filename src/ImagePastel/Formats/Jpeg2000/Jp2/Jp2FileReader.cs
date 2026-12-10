// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Jp2;

/// <summary>
/// Reads the boxes of a JP2 (ITU-T T.800 Annex I) or JPX (ITU-T T.801 Annex M) file: the header's colour
/// boxes and where the first codestream is.
/// </summary>
/// <remarks>
/// Every box length is checked against the bytes that remain before it is used, and nothing is allocated
/// from a length that the input does not already hold.
/// </remarks>
internal static class Jp2FileReader
{
    private const uint SignatureType = 0x6A502020; // "jP  "
    private const uint SignatureContent = 0x0D0A870A;
    private const uint FileTypeType = 0x66747970; // "ftyp"
    private const uint HeaderType = 0x6A703268; // "jp2h"
    private const uint ImageHeaderType = 0x69686472; // "ihdr"
    private const uint BitsPerComponentType = 0x62706363; // "bpcc"
    private const uint ColorType = 0x636F6C72; // "colr"
    private const uint PaletteType = 0x70636C72; // "pclr"
    private const uint ComponentMappingType = 0x636D6170; // "cmap"
    private const uint ChannelDefinitionType = 0x63646566; // "cdef"
    private const uint CodestreamType = 0x6A703263; // "jp2c"
    private const uint FragmentTableType = 0x6674626C; // "ftbl"

    private const int MaxPaletteDepth = 38;

    public static Jp2File Read(ReadOnlySpan<byte> file)
    {
        int position = 0;
        if (!TryReadBox(file, ref position, out Box signature)
            || signature.Type != SignatureType
            || signature.Length != 4
            || BinaryPrimitives.ReadUInt32BigEndian(file.Slice(signature.Start)) != SignatureContent)
        {
            throw Invalid("The JP2 signature box is missing or malformed.");
        }

        Jpeg2000ColorMetadata colorMetadata = null;
        bool sawFragmentTable = false;
        bool first = true;
        while (position < file.Length)
        {
            if (!TryReadBox(file, ref position, out Box box))
            {
                throw Invalid("A box is truncated or has an invalid length.");
            }

            if (first)
            {
                first = false;
                if (box.Type == FileTypeType && box.Length < 8)
                {
                    throw Invalid("The file type box is truncated.");
                }
            }

            switch (box.Type)
            {
                case HeaderType when colorMetadata is null:
                    colorMetadata = ReadHeader(file.Slice(box.Start, box.Length));
                    break;
                case CodestreamType:
                    if (colorMetadata is null)
                    {
                        throw Invalid("The JP2 header box is missing before the codestream.");
                    }

                    return new Jp2File(colorMetadata, box.Start, box.Length);
                case FragmentTableType:
                    sawFragmentTable = true;
                    break;
            }
        }

        if (sawFragmentTable)
        {
            throw new NotSupportedException("A JPX file whose codestream is held in fragment tables is not supported.");
        }

        throw Invalid(colorMetadata is null ? "The JP2 header box is missing." : "The contiguous codestream box is missing.");
    }

    private static Jpeg2000ColorMetadata ReadHeader(ReadOnlySpan<byte> header)
    {
        List<Jpeg2000ColorSpecification> colors = [];
        Jpeg2000Palette palette = null;
        List<Jpeg2000ComponentMapping> mappings = null;
        List<Jpeg2000ChannelDefinition> definitions = null;
        ReadOnlySpan<byte> cmap = default;
        ReadOnlySpan<byte> cdef = default;
        int componentCount = -1;

        int position = 0;
        while (position < header.Length)
        {
            if (!TryReadBox(header, ref position, out Box box))
            {
                throw Invalid("A box in the JP2 header box is truncated or has an invalid length.");
            }

            ReadOnlySpan<byte> content = header.Slice(box.Start, box.Length);
            switch (box.Type)
            {
                case ImageHeaderType when componentCount < 0:
                    if (content.Length < 14)
                    {
                        throw Invalid("The image header box is truncated.");
                    }

                    componentCount = BinaryPrimitives.ReadUInt16BigEndian(content.Slice(8));
                    if (componentCount == 0)
                    {
                        throw Invalid("The image header box gives no components.");
                    }

                    break;
                case BitsPerComponentType:
                    if (componentCount < 0)
                    {
                        throw Invalid("The bits per component box comes before the image header box.");
                    }

                    if (content.Length < componentCount)
                    {
                        throw Invalid("The bits per component box is truncated.");
                    }

                    break;
                case ColorType:
                    Jpeg2000ColorSpecification color = ReadColor(content);
                    if (color is not null)
                    {
                        colors.Add(color);
                    }

                    break;
                case PaletteType when palette is null:
                    palette = ReadPalette(content);
                    break;
                case ComponentMappingType when mappings is null:
                    cmap = content;
                    mappings = [];
                    break;
                case ChannelDefinitionType when definitions is null:
                    cdef = content;
                    definitions = [];
                    break;
            }
        }

        if (componentCount < 0)
        {
            throw Invalid("The image header box is missing.");
        }

        if (mappings is not null)
        {
            ReadMappings(cmap, componentCount, palette, mappings);
        }

        if (definitions is not null)
        {
            ReadDefinitions(cdef, mappings is { Count: > 0 } ? mappings.Count : componentCount, definitions);
        }

        return new Jpeg2000ColorMetadata(colors, palette, mappings ?? [], definitions ?? []);
    }

    private static Jpeg2000ColorSpecification ReadColor(ReadOnlySpan<byte> content)
    {
        if (content.Length < 3)
        {
            throw Invalid("The colour specification box is truncated.");
        }

        byte method = content[0];
        sbyte precedence = (sbyte)content[1];
        byte approximation = content[2];
        ReadOnlySpan<byte> rest = content.Slice(3);
        switch (method)
        {
            case 1:
                if (rest.Length < 4)
                {
                    throw Invalid("The colour specification box is truncated.");
                }

                return new Jpeg2000ColorSpecification(Jpeg2000ColorMethod.Enumerated, precedence, approximation, BinaryPrimitives.ReadUInt32BigEndian(rest), rest.Slice(4).ToArray());
            case 2:
            case 3:
                if (rest.IsEmpty)
                {
                    throw Invalid("The colour specification box holds no ICC profile.");
                }

                return new Jpeg2000ColorSpecification((Jpeg2000ColorMethod)method, precedence, approximation, 0, rest.ToArray());
            case 4:
                return new Jpeg2000ColorSpecification(Jpeg2000ColorMethod.Vendor, precedence, approximation, 0, rest.ToArray());
            default:
                return null;
        }
    }

    private static Jpeg2000Palette ReadPalette(ReadOnlySpan<byte> content)
    {
        if (content.Length < 3)
        {
            throw Invalid("The palette box is truncated.");
        }

        int entryCount = BinaryPrimitives.ReadUInt16BigEndian(content);
        int columnCount = content[2];
        if (entryCount == 0 || columnCount == 0 || content.Length < 3 + columnCount)
        {
            throw Invalid("The palette box is empty or truncated.");
        }

        int[] depths = new int[columnCount];
        bool[] signed = new bool[columnCount];
        long rowBytes = 0;
        for (int c = 0; c < columnCount; c++)
        {
            byte b = content[3 + c];
            depths[c] = (b & 0x7F) + 1;
            signed[c] = (b & 0x80) != 0;
            if (depths[c] > MaxPaletteDepth)
            {
                throw Invalid("A palette column is deeper than 38 bits.");
            }

            rowBytes += (depths[c] + 7) / 8;
        }

        ReadOnlySpan<byte> data = content.Slice(3 + columnCount);
        if (data.Length < rowBytes * entryCount)
        {
            throw Invalid("The palette box is truncated.");
        }

        int[] entries = new int[entryCount * columnCount];
        int offset = 0;
        int index = 0;
        for (int e = 0; e < entryCount; e++)
        {
            for (int c = 0; c < columnCount; c++)
            {
                int depth = depths[c];
                int bytes = (depth + 7) / 8;
                long value = 0;
                for (int i = 0; i < bytes; i++)
                {
                    value = (value << 8) | data[offset++];
                }

                // The value sits in the low bits, whatever the padding above it holds.
                value &= (1L << depth) - 1;
                if (signed[c] && (value & (1L << (depth - 1))) != 0)
                {
                    value -= 1L << depth;
                }

                if (depth > 31)
                {
                    value >>= depth - 31;
                }

                entries[index++] = (int)value;
            }
        }

        return new Jpeg2000Palette(entryCount, depths, signed, entries);
    }

    private static void ReadMappings(ReadOnlySpan<byte> content, int componentCount, Jpeg2000Palette palette, List<Jpeg2000ComponentMapping> mappings)
    {
        if (content.IsEmpty || content.Length % 4 != 0)
        {
            throw Invalid("The component mapping box is empty or truncated.");
        }

        for (int i = 0; i < content.Length; i += 4)
        {
            int component = BinaryPrimitives.ReadUInt16BigEndian(content.Slice(i));
            byte type = content[i + 2];
            int column = content[i + 3];
            if (component >= componentCount)
            {
                throw Invalid("A component mapping names a component that the image does not have.");
            }

            bool mapped = type == 1;
            if (mapped && (palette is null || column >= palette.ColumnCount))
            {
                throw Invalid("A component mapping names a palette column that does not exist.");
            }

            mappings.Add(new Jpeg2000ComponentMapping(component, mapped, mapped ? column : 0));
        }
    }

    private static void ReadDefinitions(ReadOnlySpan<byte> content, int channelCount, List<Jpeg2000ChannelDefinition> definitions)
    {
        if (content.Length < 2)
        {
            throw Invalid("The channel definition box is truncated.");
        }

        int count = BinaryPrimitives.ReadUInt16BigEndian(content);
        if (content.Length - 2 < count * 6L)
        {
            throw Invalid("The channel definition box is truncated.");
        }

        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> entry = content.Slice(2 + (i * 6), 6);
            int channel = BinaryPrimitives.ReadUInt16BigEndian(entry);
            int type = BinaryPrimitives.ReadUInt16BigEndian(entry.Slice(2));
            int association = BinaryPrimitives.ReadUInt16BigEndian(entry.Slice(4));
            if (channel >= channelCount)
            {
                throw Invalid("A channel definition names a channel that the image does not have.");
            }

            Jpeg2000ChannelType channelType = type is 0 or 1 or 2 ? (Jpeg2000ChannelType)type : Jpeg2000ChannelType.Unspecified;
            definitions.Add(new Jpeg2000ChannelDefinition(channel, channelType, association));
        }
    }

    private static bool TryReadBox(ReadOnlySpan<byte> data, ref int position, out Box box)
    {
        box = default;
        int remaining = data.Length - position;
        if (remaining < 8)
        {
            return false;
        }

        ReadOnlySpan<byte> header = data.Slice(position);
        uint length = BinaryPrimitives.ReadUInt32BigEndian(header);
        uint type = BinaryPrimitives.ReadUInt32BigEndian(header.Slice(4));
        int headerSize = 8;
        ulong total = length;
        if (length == 1)
        {
            if (remaining < 16)
            {
                return false;
            }

            total = BinaryPrimitives.ReadUInt64BigEndian(header.Slice(8));
            headerSize = 16;
        }
        else if (length == 0)
        {
            total = (ulong)remaining;
        }

        if (total < (ulong)headerSize || total > (ulong)remaining)
        {
            return false;
        }

        box = new Box(type, position + headerSize, (int)total - headerSize);
        position += (int)total;
        return true;
    }

    private static InvalidImageContentException Invalid(string message) => new(message);

    private readonly struct Box
    {
        public Box(uint type, int start, int length)
        {
            this.Type = type;
            this.Start = start;
            this.Length = length;
        }

        public uint Type { get; }

        public int Start { get; }

        public int Length { get; }
    }
}
