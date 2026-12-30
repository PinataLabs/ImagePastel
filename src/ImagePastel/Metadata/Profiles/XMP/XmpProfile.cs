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
    private const int MaxDocumentSize = 16 * 1024 * 1024;

    private const int MaxElementDepth = 256;

    private const int MaxNamespaceLength = 1024;

    /// <summary>
    /// Initializes a new instance of the <see cref="XmpProfile"/> class.
    /// </summary>
    public XmpProfile()
        : this((byte[])null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XmpProfile"/> class.
    /// </summary>
    /// <param name="data">The XMP packet, in UTF-8, or in UTF-16 with a byte order mark.</param>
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
    /// NUL and U+000F characters at the end of the profile are ignored.
    /// </summary>
    /// <remarks>
    /// To read a profile larger than 16 MiB, pass the bytes from <see cref="ToByteArray"/> to your own XML reader.
    /// The limits of this method on DTDs, nesting and namespace URIs do not apply there.
    /// </remarks>
    /// <returns>The <see cref="XDocument"/></returns>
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

        if (byteArray.Length > MaxDocumentSize)
        {
            throw new XmlException($"The XMP profile is larger than {MaxDocumentSize} bytes.");
        }

        int count = GetLengthWithoutPadding(byteArray);

        // XDocument.Load parses a DTD, takes quadratic time in the nesting depth, and can hash the whole namespace URI
        // again for each element and attribute, so check for these first.
        using (StreamReader checkReader = OpenText(byteArray, count))
        {
            ThrowIfOverLimits(checkReader);
        }

        using StreamReader reader = OpenText(byteArray, count);
        return XDocument.Load(reader);
    }

    /// <summary>
    /// Convert the content of this <see cref="XmpProfile"/> into a byte array.
    /// </summary>
    /// <returns>The <see cref="T:byte[]"/></returns>
    public byte[] ToByteArray()
    {
        byte[] result = new byte[this.Data.Length];
        this.Data.AsSpan().CopyTo(result);
        return result;
    }

    /// <inheritdoc/>
    public XmpProfile DeepClone() => new(this);

    private static int GetLengthWithoutPadding(byte[] data)
    {
        int count = data.Length;
        bool littleEndian = data is [0xFF, 0xFE, ..];
        bool bigEndian = data is [0xFE, 0xFF, ..];
        if (!littleEndian && !bigEndian)
        {
            while (count > 0 && data[count - 1] is 0 or 0x0F)
            {
                count--;
            }

            return count;
        }

        // Remove whole characters, because the '>' at the end of the XML is 3E 00 in little-endian.
        // The byte order mark ends the loop.
        int low = littleEndian ? 2 : 1;
        int high = littleEndian ? 1 : 2;
        while (data[count - high] == 0 && data[count - low] is 0 or 0x0F)
        {
            count -= 2;
        }

        return count;
    }

    private static StreamReader OpenText(byte[] data, int count)
        => new(new MemoryStream(data, 0, count), Encoding.UTF8);

    private static void ThrowIfOverLimits(TextReader text)
    {
        // Default attributes and entities let a small DTD take many seconds to process.
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit };
        using var reader = XmlReader.Create(text, settings);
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
