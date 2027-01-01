// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace PinataLabs.ImagePastel.Metadata.Profiles.Xmp;

/// <summary>
/// Represents an XMP profile, providing access to the raw XML.
/// See <seealso href="https://www.adobe.com/devnet/xmp.html"/> for the full specification.
/// </summary>
public sealed class XmpProfile : IDeepCloneable<XmpProfile>
{
    /// <summary>
    /// The largest profile, in bytes, that is parsed.
    /// </summary>
    internal const int MaxDocumentSize = 16 * 1024 * 1024;

    private const int MaxElementDepth = 256;

    private const int MaxNamespaceLength = 1024;

    /// <summary>
    /// Initializes a new instance of the <see cref="XmpProfile"/> class without data. It is saved as no XMP.
    /// </summary>
    public XmpProfile()
        : this((byte[])null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XmpProfile"/> class.
    /// </summary>
    /// <param name="data">The XMP packet, in UTF-8, UTF-16 or UTF-32.</param>
    public XmpProfile(byte[] data) => this.Data = data;

    /// <summary>
    /// Initializes a new instance of the <see cref="XmpProfile"/> class
    /// by making a copy from another XMP profile.
    /// </summary>
    /// <param name="other">The other XMP profile, from which the clone should be made from.</param>
    private XmpProfile(XmpProfile other)
    {
        Guard.NotNull(other, nameof(other));

        this.Data = other.Data;
    }

    /// <summary>
    /// Gets the XMP raw data byte array.
    /// </summary>
    internal byte[] Data { get; private set; }

    /// <summary>
    /// Gets the raw XML document containing the XMP profile.
    /// The profile can be in UTF-8, UTF-16 or UTF-32, with or without a byte order mark.
    /// NUL and U+000F characters at the end of the profile are ignored.
    /// </summary>
    /// <remarks>
    /// To read a profile larger than 16 MiB, pass the bytes from <see cref="ToByteArray"/> to your own XML reader.
    /// The limits of this method on DTDs, nesting and namespace URIs do not apply there.
    /// </remarks>
    /// <returns>The <see cref="XDocument"/>, or <see langword="null"/> if the profile was created without data.</returns>
    /// <exception cref="XmlException">
    /// The profile is larger than 16 MiB (16,777,216 bytes, including padding), or the XML is malformed,
    /// has a document type declaration (DTD), nests elements more than 256 levels deep,
    /// or has an element or attribute with a namespace URI longer than 1024 characters.
    /// </exception>
    public XDocument GetDocument()
    {
        byte[] byteArray = this.Data;
        if (byteArray is null)
        {
            return null;
        }

        using var reader = new StringReader(GetCheckedText(byteArray));
        return XDocument.Load(reader);
    }

    /// <summary>
    /// Convert the content of this <see cref="XmpProfile"/> into a byte array.
    /// </summary>
    /// <returns>The <see cref="T:byte[]"/>, which is empty if the profile has no data.</returns>
    public byte[] ToByteArray() => this.Data.AsSpan().ToArray();

    /// <inheritdoc/>
    public XmpProfile DeepClone() => new(this);

    /// <summary>
    /// Decodes an XMP packet and checks that it is well-formed and within the limits of <see cref="GetDocument"/>.
    /// </summary>
    /// <param name="data">The XMP packet.</param>
    /// <param name="throwOnInvalidBytes">Whether to throw for bytes that are not valid in the encoding. If not, U+FFFD replaces them.</param>
    /// <returns>The text.</returns>
    /// <exception cref="XmlException">The packet is not well-formed or exceeds a limit.</exception>
    /// <exception cref="DecoderFallbackException">The packet has invalid bytes.</exception>
    internal static string GetCheckedText(byte[] data, bool throwOnInvalidBytes = false)
    {
        if (data.Length > MaxDocumentSize)
        {
            throw new XmlException($"The XMP profile is larger than {MaxDocumentSize} bytes.");
        }

        string text = DecodeText(data, throwOnInvalidBytes);

        // XDocument.Load parses a DTD, takes quadratic time in the nesting depth, and can hash the whole namespace URI
        // again for each element and attribute, so check for these first.
        ThrowIfOverLimits(text);
        return text;
    }

    /// <summary>
    /// Decodes an XMP packet in UTF-8, UTF-16 or UTF-32.
    /// </summary>
    /// <param name="data">The XMP packet.</param>
    /// <param name="throwOnInvalidBytes">Whether to throw for bytes that are not valid in the encoding. If not, U+FFFD replaces them.</param>
    /// <returns>The text, without the byte order mark, and without NUL and U+000F characters at the end.</returns>
    internal static string DecodeText(byte[] data, bool throwOnInvalidBytes = false)
    {
        // Without a byte order mark, the zero bytes of the first character, which is ASCII in XML, give the encoding.
        Encoding encoding = data switch
        {
            [0xFF, 0xFE, 0, 0, ..] or [not 0, 0, 0, 0, ..] => Encoding.UTF32,
            [0, 0, 0xFE, 0xFF, ..] or [0, 0, 0, not 0, ..] => new UTF32Encoding(bigEndian: true, byteOrderMark: true),
            [0xFF, 0xFE, ..] or [not 0, 0, ..] => Encoding.Unicode,
            [0xFE, 0xFF, ..] or [0, not 0, ..] => Encoding.BigEndianUnicode,
            _ => Encoding.UTF8
        };

        if (throwOnInvalidBytes)
        {
            encoding = Encoding.GetEncoding(encoding.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }

        // Some files have a padding byte after the packet, which is not a whole character.
        int count = data.Length - (data.Length % encoding.GetByteCount("<"));
        string text = encoding.GetString(data, 0, count).TrimEnd('\0', '\u000F');
        return text.StartsWith('\uFEFF') ? text.Substring(1) : text;
    }

    private static void ThrowIfOverLimits(string text)
    {
        // Default attributes and entities let a small DTD take many seconds to process.
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit };
        using var reader = XmlReader.Create(new StringReader(text), settings);
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            // The root element has depth 0.
            if (reader.Depth >= MaxElementDepth)
            {
                throw new XmlException($"The XMP profile nests elements more than {MaxElementDepth} levels deep.");
            }

            do
            {
                if (reader.NamespaceURI.Length > MaxNamespaceLength)
                {
                    throw new XmlException($"The XMP profile has a namespace URI longer than {MaxNamespaceLength} characters.");
                }
            }
            while (reader.MoveToNextAttribute());
        }
    }
}
