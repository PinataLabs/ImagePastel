// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// The box types a CR3 file is read by. The generic ones are those of ISO/IEC 14496-12. Canon's own are
/// described in the prose of Laurent Clévy's canon_cr3 readme and in ExifTool's Canon tag names.
/// </summary>
internal static class Cr3BoxType
{
    public const uint Ftyp = 0x66747970;
    public const uint Moov = 0x6D6F6F76;
    public const uint Uuid = 0x75756964;
    public const uint Trak = 0x7472616B;
    public const uint Mdia = 0x6D646961;
    public const uint Minf = 0x6D696E66;
    public const uint Stbl = 0x7374626C;
    public const uint Stsd = 0x73747364;
    public const uint Stsz = 0x7374737A;
    public const uint Co64 = 0x636F3634;
    public const uint Craw = 0x43524157;
    public const uint Ctmd = 0x43544D44;
    public const uint Jpeg = 0x4A504547;
    public const uint Hevc = 0x48455643;
    public const uint Cmp1 = 0x434D5031;
    public const uint Cdi1 = 0x43444931;
    public const uint Iad1 = 0x49414431;
    public const uint Cncv = 0x434E4356;
    public const uint Cmt1 = 0x434D5431;
    public const uint Cmt2 = 0x434D5432;
    public const uint Cmt3 = 0x434D5433;
    public const uint Cmt4 = 0x434D5434;
    public const uint Thmb = 0x54484D42;
    public const uint Prvw = 0x50525657;

    /// <summary>
    /// Gets the four characters of a type, for messages.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The characters, with a question mark for each one that does not print.</returns>
    public static string NameOf(uint type)
    {
        char[] name = new char[4];
        for (int i = 0; i < name.Length; i++)
        {
            char c = (char)((type >> (24 - (i * 8))) & 0xFF);
            name[i] = c is >= ' ' and <= '~' ? c : '?';
        }

        return new string(name);
    }
}
