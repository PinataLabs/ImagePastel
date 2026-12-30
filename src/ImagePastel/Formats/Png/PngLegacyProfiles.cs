// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Common.Helpers;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.Metadata.Profiles.Iptc;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;

namespace PinataLabs.ImagePastel.Formats.Png;

/// <summary>
/// Collects the profiles that a PNG file holds in text chunks instead of in the standard chunks: XMP in a
/// <c>tEXt</c> or <c>zTXt</c> chunk, and the hexadecimal "Raw profile type" chunks of ImageMagick and ExifTool.
/// The decoder uses them for what the standard chunks leave out, so it reads them after the last chunk.
/// </summary>
internal sealed class PngLegacyProfiles
{
    /// <summary>
    /// The start of the keyword of a text chunk that holds a profile as hexadecimal digits. The name of the profile
    /// follows it.
    /// </summary>
    public const string RawProfileKeyword = "Raw profile type ";

    private static readonly string XmpKeyword = PngConstants.Encoding.GetString(PngConstants.XmpKeyword);

    private readonly List<byte[]> exif = new();

    private XmpProfile completeXmp;

    private XmpProfile cutShortXmp;

    /// <summary>
    /// Gets the Exif profiles, in the order of the file.
    /// </summary>
    public IEnumerable<ExifProfile> Exif
    {
        get
        {
            foreach (byte[] data in this.exif)
            {
                yield return new ExifProfile(data);
            }
        }
    }

    /// <summary>
    /// Gets the first XMP packet that is not cut short, or else the first one.
    /// </summary>
    public XmpProfile Xmp => this.completeXmp ?? this.cutShortXmp;

    /// <summary>
    /// Gets the first IPTC profile.
    /// </summary>
    public IptcProfile Iptc { get; private set; }

    /// <summary>
    /// Gets the first valid ICC profile.
    /// </summary>
    public IccProfile Icc { get; private set; }

    /// <summary>
    /// Reads the profile in a text chunk.
    /// </summary>
    /// <param name="keyword">The keyword of the chunk.</param>
    /// <param name="text">The text of the chunk, inflated.</param>
    /// <param name="isCutShort">Whether the compressed text ends early.</param>
    /// <returns>
    /// True if the keyword is one for a profile, also if the text holds no readable profile. The chunk must then
    /// not be kept as text, or the encoder would write metadata that the caller cannot see in a profile.
    /// </returns>
    public bool TryRead(string keyword, ReadOnlySpan<byte> text, bool isCutShort)
    {
        if (keyword == XmpKeyword)
        {
            this.AddXmp(text, isCutShort);
            return true;
        }

        if (!keyword.StartsWith(RawProfileKeyword, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string type = keyword.Substring(RawProfileKeyword.Length).ToLowerInvariant();
        if (type is not ("exif" or "app1" or "xmp" or "iptc" or "8bim" or "icc" or "icm"))
        {
            return false;
        }

        this.AddRawProfile(type, ReadRawProfile(text, type), isCutShort);
        return true;
    }

    /// <summary>
    /// Creates the text of a "Raw profile type" chunk, in the layout of ImageMagick.
    /// </summary>
    /// <param name="name">The name in the keyword.</param>
    /// <param name="data">The bytes of the profile.</param>
    /// <returns>The text in ASCII.</returns>
    public static byte[] CreateRawProfile(string name, ReadOnlySpan<byte> data)
    {
        const int BytesPerLine = 36;
        byte[] header = PngConstants.Encoding.GetBytes($"\n{name}\n{data.Length,8}\n");
        int lineCount = (data.Length + BytesPerLine - 1) / BytesPerLine;
        byte[] text = new byte[header.Length + (data.Length * 2) + lineCount];
        header.CopyTo(text, 0);

        ReadOnlySpan<byte> digits = "0123456789abcdef"u8;
        int offset = header.Length;
        for (int i = 0; i < data.Length; i++)
        {
            text[offset++] = digits[data[i] >> 4];
            text[offset++] = digits[data[i] & 0xF];
            if ((i + 1) % BytesPerLine == 0 || i == data.Length - 1)
            {
                text[offset++] = (byte)'\n';
            }
        }

        return text;
    }

    // Writers do not agree on the keyword, so data that names its own kind goes by that.
    private void AddRawProfile(string type, ReadOnlySpan<byte> data, bool isCutShort)
    {
        if (ProfileResolver.IsProfile(data, ProfileResolver.ExifMarker))
        {
            this.AddExif(data.Slice(ProfileResolver.ExifMarker.Length));
        }
        else if (ProfileResolver.IsProfile(data, ProfileResolver.XmpMarker))
        {
            this.AddXmp(data.Slice(ProfileResolver.XmpMarker.Length), isCutShort);
        }
        else if (ProfileResolver.IsProfile(data, ProfileResolver.AdobeImageResourceBlockMarker))
        {
            this.AddImageResources(data, isCutShort);
        }
        else if (type is "exif" or "app1")
        {
            if (IsTiffHeader(data))
            {
                this.AddExif(data);
            }
        }
        else if (type is "xmp")
        {
            this.AddXmp(data, isCutShort);
        }
        else if (type is "icc" or "icm")
        {
            this.AddIcc(data);
        }
        else
        {
            this.AddIptc(data);
        }
    }

    private void AddImageResources(ReadOnlySpan<byte> blocks, bool isCutShort)
    {
        while (PhotoshopImageResources.TryReadNext(ref blocks, out ushort id, out ReadOnlySpan<byte> data))
        {
            switch (id)
            {
                case PhotoshopImageResources.Iptc:
                    this.AddIptc(data);
                    break;
                case PhotoshopImageResources.Icc:
                    this.AddIcc(data);
                    break;
                case PhotoshopImageResources.Xmp:
                    this.AddXmp(data, isCutShort);
                    break;
            }
        }
    }

    private void AddExif(ReadOnlySpan<byte> data)
    {
        if (!data.IsEmpty)
        {
            this.exif.Add(data.ToArray());
        }
    }

    private void AddXmp(ReadOnlySpan<byte> data, bool isCutShort)
    {
        ref XmpProfile xmp = ref isCutShort ? ref this.cutShortXmp : ref this.completeXmp;
        if (xmp is null && !data.IsEmpty)
        {
            xmp = new XmpProfile(data.ToArray());
        }
    }

    private void AddIptc(ReadOnlySpan<byte> data)
    {
        const byte TagMarker = 0x1C;
        if (this.Iptc is null && !data.IsEmpty && data[0] == TagMarker)
        {
            this.Iptc = new IptcProfile(data.ToArray());
        }
    }

    private void AddIcc(ReadOnlySpan<byte> data)
    {
        if (this.Icc is null && data.Length <= PngDecoderCore.MaxIccProfileSize)
        {
            var profile = new IccProfile(data.ToArray());
            if (profile.CheckIsValid())
            {
                this.Icc = profile;
            }
        }
    }

    private static bool IsTiffHeader(ReadOnlySpan<byte> data)
        => ProfileResolver.IsProfile(data, new byte[] { 0x49, 0x49, 0x2A, 0x00 })
            || ProfileResolver.IsProfile(data, new byte[] { 0x4D, 0x4D, 0x00, 0x2A });

    /// <summary>
    /// Reads the text of a "Raw profile type" chunk: a line with the name of the profile, a line with its length,
    /// and its bytes as hexadecimal digits with white space between them.
    /// </summary>
    /// <param name="text">The text of the chunk.</param>
    /// <param name="name">The name in the keyword. A length after it on the same line is accepted.</param>
    /// <returns>
    /// The bytes before the first character that is not a hexadecimal digit. The stated length is ignored, as in
    /// ExifTool, so that a wrong one does not hide the profile.
    /// </returns>
    private static ReadOnlySpan<byte> ReadRawProfile(ReadOnlySpan<byte> text, string name)
    {
        ReadOnlySpan<byte> line = ReadLine(ref text);
        if (StartsWith(line, name))
        {
            line = line.Slice(name.Length);
        }

        if (!IsNumber(line))
        {
            ReadLine(ref text);
        }

        byte[] profile = new byte[text.Length / 2];
        int length = 0;
        Span<char> digits = stackalloc char[2];
        int digitCount = 0;
        foreach (byte value in text)
        {
            char c = (char)value;
            if (char.IsWhiteSpace(c))
            {
                continue;
            }

            if (!Uri.IsHexDigit(c))
            {
                break;
            }

            digits[digitCount++] = c;
            if (digitCount == digits.Length)
            {
                length += HexConverter.HexStringToBytes(digits, profile.AsSpan(length));
                digitCount = 0;
            }
        }

        return profile.AsSpan(0, length);
    }

    /// <summary>
    /// Reads the first line that is not blank, and moves <paramref name="text"/> after it. Without a line end,
    /// nothing is left.
    /// </summary>
    private static ReadOnlySpan<byte> ReadLine(ref ReadOnlySpan<byte> text)
    {
        text = TrimStart(text);
        int lineEnd = text.IndexOf((byte)'\n');
        if (lineEnd < 0)
        {
            text = default;
            return default;
        }

        ReadOnlySpan<byte> line = text.Slice(0, lineEnd);
        text = text.Slice(lineEnd + 1);
        return line;
    }

    private static ReadOnlySpan<byte> TrimStart(ReadOnlySpan<byte> text)
    {
        int start = 0;
        while (start < text.Length && char.IsWhiteSpace((char)text[start]))
        {
            start++;
        }

        return text.Slice(start);
    }

    private static bool StartsWith(ReadOnlySpan<byte> line, string name)
        => line.Length >= name.Length
            && PngConstants.Encoding.GetString(line.Slice(0, name.Length)).Equals(name, StringComparison.OrdinalIgnoreCase);

    private static bool IsNumber(ReadOnlySpan<byte> line)
    {
        line = TrimStart(line);
        int digits = 0;
        while (digits < line.Length && line[digits] is >= (byte)'0' and <= (byte)'9')
        {
            digits++;
        }

        return digits > 0 && TrimStart(line.Slice(digits)).IsEmpty;
    }
}
