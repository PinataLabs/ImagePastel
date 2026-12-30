// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace PinataLabs.ImagePastel.Metadata.Profiles.Xmp;

/// <summary>
/// Splits an XMP packet into the StandardXMP and the ExtendedXMP of a JPEG, and merges them again.
/// See section 1.1.3.1 of the XMP Specification Part 3, Storage in Files.
/// </summary>
internal static class ExtendedXmp
{
    /// <summary>
    /// The number of characters in the digest that names an ExtendedXMP.
    /// </summary>
    public const int DigestLength = 32;

    private const string RdfNamespace = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";

    private const string MetaNamespace = "adobe:ns:meta/";

    private const string NoteNamespace = "http://ns.adobe.com/xmp/note/";

    private const string HasExtendedXmp = "HasExtendedXMP";

    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    // Escaping makes a character at most 6 times longer. Only repeated namespace declarations can exceed this.
    private const int MaxGrowth = 8;

    /// <summary>
    /// Makes a packet fit in one JPEG segment. If it is too large without its padding, the largest properties move
    /// to an extended part.
    /// </summary>
    /// <param name="packet">The XMP packet.</param>
    /// <param name="maxStandardLength">The largest length of the standard part.</param>
    /// <param name="standard">The standard part.</param>
    /// <param name="extended">The extended part, or <see langword="null"/> if the standard part has all properties.</param>
    /// <param name="digest">The digest of the extended part, or <see langword="null"/> if there is none.</param>
    /// <returns><see langword="false"/> if the packet cannot be split.</returns>
    public static bool TrySplit(byte[] packet, int maxStandardLength, out byte[] standard, out byte[] extended, out string digest)
    {
        standard = null;
        extended = null;
        digest = null;
        try
        {
            string text = XmpProfile.GetCheckedText(packet, throwOnInvalidBytes: true);
            long maxLength = (long)packet.Length * MaxGrowth;

            var sizes = new List<long>();
            byte[] all = WritePart(text, maxLength, new string('0', DigestLength), isStandard: true, _ => true, sizes);
            if (all.Length <= maxStandardLength)
            {
                standard = WritePart(text, maxLength, digest: null, isStandard: true, _ => true);
                return true;
            }

            bool[] isMoved = SelectLargest(sizes, all.Length - maxStandardLength);
            byte[] moved = WritePart(text, maxLength, digest: null, isStandard: false, i => isMoved[i]);
            string movedDigest = GetDigest(moved);
            byte[] kept = WritePart(text, maxLength, movedDigest, isStandard: true, i => !isMoved[i]);

            // TryMerge must accept the parts when the file is read.
            if (kept.Length > maxStandardLength || kept.Length + moved.Length > XmpProfile.MaxDocumentSize)
            {
                return false;
            }

            standard = kept;
            extended = moved;
            digest = movedDigest;
            return true;
        }
        catch (Exception ex) when (ex is XmlException or DecoderFallbackException or PlatformNotSupportedException or CryptographicException)
        {
            // Some platforms, such as browsers, do not have MD5.
            return false;
        }
    }

    /// <summary>
    /// Finds the digest of the extended part that belongs to a standard part.
    /// </summary>
    /// <param name="standard">The standard part.</param>
    /// <returns>The digest, or <see langword="null"/> if there is none or the packet cannot be read.</returns>
    public static string FindDigest(byte[] standard)
    {
        try
        {
            using XmlReader reader = OpenRdf(XmpProfile.GetCheckedText(standard), out _);
            using var output = new PartWriter(maxLength: 0);
            output.CopyDescriptions(reader, (_, _) => false);
            return output.Digest;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>
    /// Merges the two parts into one packet without the property that names the extended part.
    /// If both parts have a property, the one in the standard part is used.
    /// </summary>
    /// <param name="standard">The standard part.</param>
    /// <param name="extended">The extended part.</param>
    /// <param name="merged">The packet with all properties.</param>
    /// <returns><see langword="false"/> if a part cannot be read, or if the packet would be too large.</returns>
    public static bool TryMerge(byte[] standard, byte[] extended, out byte[] merged)
    {
        merged = null;
        long length = (long)standard.Length + extended.Length;
        if (length > XmpProfile.MaxDocumentSize)
        {
            return false;
        }

        try
        {
            using XmlReader standardReader = OpenRdf(XmpProfile.GetCheckedText(standard), out List<Element> ancestors);
            using XmlReader extendedReader = OpenRdf(XmpProfile.GetCheckedText(extended), out List<Element> extendedAncestors);
            AddNamespaces(ancestors, extendedAncestors);

            using var output = new PartWriter(Math.Min(XmpProfile.MaxDocumentSize, length * MaxGrowth));
            output.Start(ancestors, isStandard: true);

            var names = new HashSet<(string Namespace, string LocalName)>();
            output.CopyDescriptions(standardReader, (ns, name) =>
            {
                names.Add((ns, name));
                return true;
            });
            output.CopyDescriptions(extendedReader, (ns, name) => !names.Contains((ns, name)));
            merged = output.Finish(ancestors.Count, isStandard: true);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static byte[] WritePart(string text, long maxLength, string digest, bool isStandard, Predicate<int> isInPart, List<long> sizes = null)
    {
        using XmlReader reader = OpenRdf(text, out List<Element> ancestors);
        using var output = new PartWriter(maxLength, sizes);
        output.Start(ancestors, isStandard);

        int index = 0;
        output.CopyDescriptions(reader, (_, _) => isInPart(index++));
        if (digest is not null)
        {
            output.WriteDigest(ancestors[^1].Prefix, digest);
        }

        return output.Finish(ancestors.Count, isStandard);
    }

    private static bool[] SelectLargest(List<long> sizes, long excess)
    {
        int[] order = new int[sizes.Count];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (a, b) => sizes[a] != sizes[b] ? sizes[b].CompareTo(sizes[a]) : a.CompareTo(b));

        bool[] isSelected = new bool[order.Length];
        for (int i = 0; i < order.Length && excess > 0; i++)
        {
            isSelected[order[i]] = true;
            excess -= sizes[order[i]];
        }

        return isSelected;
    }

    private static string GetDigest(byte[] extended)
    {
        // The file format requires MD5. It is not used for security.
        using var md5 = MD5.Create();
        return BitConverter.ToString(md5.ComputeHash(extended)).Replace("-", string.Empty);
    }

    /// <summary>
    /// Opens a packet at its rdf:RDF element.
    /// </summary>
    private static XmlReader OpenRdf(string text, out List<Element> ancestors)
    {
        ancestors = new List<Element>();
        var reader = XmlReader.Create(new StringReader(text));
        if (reader.MoveToContent() == XmlNodeType.Element && reader.NamespaceURI == MetaNamespace)
        {
            ancestors.Add(Element.Read(reader));
            reader.Read();
        }

        if (reader.MoveToContent() != XmlNodeType.Element || !IsRdf(reader, "RDF"))
        {
            throw new XmlException("The XMP profile has no rdf:RDF element.");
        }

        ancestors.Add(Element.Read(reader));
        return reader;
    }

    private static bool IsRdf(XmlReader reader, string localName)
        => reader.LocalName == localName && reader.NamespaceURI == RdfNamespace;

    /// <summary>
    /// Declares the namespaces of the extended part once, on the rdf:RDF element of the merged packet.
    /// Where the parts use a prefix for different namespaces, <see cref="XmlWriter"/> adds a declaration at each use.
    /// </summary>
    private static void AddNamespaces(List<Element> ancestors, List<Element> extendedAncestors)
    {
        var declared = new HashSet<(string Prefix, string LocalName)>();
        foreach (Element element in ancestors)
        {
            foreach (Attribute attribute in element.Attributes)
            {
                if (attribute.Namespace == XmlnsNamespace)
                {
                    declared.Add((attribute.Prefix, attribute.LocalName));
                }
            }
        }

        // The declarations of the inner element hide those of the outer one.
        for (int i = extendedAncestors.Count - 1; i >= 0; i--)
        {
            foreach (Attribute attribute in extendedAncestors[i].Attributes)
            {
                if (attribute.Namespace == XmlnsNamespace && declared.Add((attribute.Prefix, attribute.LocalName)))
                {
                    ancestors[^1].Attributes.Add(attribute);
                }
            }
        }
    }

    private readonly struct Attribute
    {
        public Attribute(XmlReader reader)
        {
            this.Prefix = reader.Prefix;
            this.LocalName = reader.LocalName;
            this.Namespace = reader.NamespaceURI;
            this.Value = reader.Value;
        }

        public string Prefix { get; }

        public string LocalName { get; }

        public string Namespace { get; }

        public string Value { get; }

        // RDF allows a simple property as an attribute of rdf:Description.
        public bool IsProperty => this.Namespace.Length > 0 && this.Namespace is not (RdfNamespace or XmlnsNamespace or XmlNamespace);
    }

    private readonly struct Element
    {
        private Element(XmlReader reader, List<Attribute> attributes)
        {
            this.Prefix = reader.Prefix;
            this.LocalName = reader.LocalName;
            this.Namespace = reader.NamespaceURI;
            this.Attributes = attributes;
        }

        public string Prefix { get; }

        public string LocalName { get; }

        public string Namespace { get; }

        public List<Attribute> Attributes { get; }

        public static Element Read(XmlReader reader)
        {
            var attributes = new List<Attribute>();
            while (reader.MoveToNextAttribute())
            {
                attributes.Add(new Attribute(reader));
            }

            reader.MoveToElement();
            return new Element(reader, attributes);
        }
    }

    /// <summary>
    /// Writes a packet with the chosen properties of one or more packets.
    /// </summary>
    private sealed class PartWriter : IDisposable
    {
        private readonly BoundedStream stream;

        private readonly XmlWriter writer;

        private readonly List<long> sizes;

        private string about = string.Empty;

        public PartWriter(long maxLength, List<long> sizes = null)
        {
            this.stream = new BoundedStream(maxLength);
            this.sizes = sizes;
            this.writer = XmlWriter.Create(this.stream, new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                NamespaceHandling = NamespaceHandling.OmitDuplicates,
                NewLineHandling = NewLineHandling.Entitize,
                OmitXmlDeclaration = true
            });
        }

        /// <summary>
        /// Gets the value of the xmpNote:HasExtendedXMP property, which is never copied.
        /// </summary>
        public string Digest { get; private set; }

        public void Start(List<Element> ancestors, bool isStandard)
        {
            if (isStandard)
            {
                this.writer.WriteProcessingInstruction("xpacket", "begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"");
            }

            foreach (Element element in ancestors)
            {
                this.StartElement(element);
                foreach (Attribute attribute in element.Attributes)
                {
                    this.WriteAttribute(attribute);
                }
            }
        }

        public void CopyDescriptions(XmlReader reader, Func<string, string, bool> isInPart)
        {
            int depth = reader.Depth;
            this.CopyChildren(reader, () =>
            {
                if (!IsRdf(reader, "Description"))
                {
                    throw new XmlException("The XMP profile has an element other than rdf:Description in rdf:RDF.");
                }

                this.CopyDescription(reader, isInPart);
            });

            if (depth > 0)
            {
                if (reader.MoveToContent() != XmlNodeType.EndElement)
                {
                    throw new XmlException("The XMP profile has content after rdf:RDF.");
                }

                reader.Read();
            }

            // Reading to the end finds a second root element or other data, which would be lost.
            reader.MoveToContent();
        }

        public void WriteDigest(string rdfPrefix, string digest)
        {
            this.writer.WriteStartElement(rdfPrefix, "Description", RdfNamespace);
            this.writer.WriteAttributeString("about", RdfNamespace, this.about);
            this.writer.WriteAttributeString("xmpNote", HasExtendedXmp, NoteNamespace, digest);
            this.writer.WriteEndElement();
        }

        public byte[] Finish(int depth, bool isStandard)
        {
            for (int i = 0; i < depth; i++)
            {
                this.writer.WriteEndElement();
            }

            if (isStandard)
            {
                this.writer.WriteProcessingInstruction("xpacket", "end=\"w\"");
            }

            this.writer.Flush();
            return this.stream.ToArray();
        }

        public void Dispose()
        {
            this.writer.Dispose();
            this.stream.Dispose();
        }

        private void CopyDescription(XmlReader reader, Func<string, string, bool> isInPart)
        {
            var description = Element.Read(reader);
            var properties = new List<Attribute>();
            foreach (Attribute attribute in description.Attributes)
            {
                if (attribute.Namespace == RdfNamespace && attribute.LocalName == "about" && this.about.Length == 0)
                {
                    this.about = attribute.Value;
                }

                if (!attribute.IsProperty)
                {
                    continue;
                }

                if (IsDigest(attribute.Namespace, attribute.LocalName))
                {
                    this.Digest ??= attribute.Value.Trim();
                }
                else if (isInPart(attribute.Namespace, attribute.LocalName))
                {
                    properties.Add(attribute);
                }
            }

            bool isStarted = properties.Count > 0;
            if (isStarted)
            {
                this.StartDescription(description);
                foreach (Attribute property in properties)
                {
                    long start = this.GetPosition();
                    this.WriteAttribute(property);
                    this.AddSize(start);
                }
            }

            this.CopyChildren(reader, () =>
            {
                if (IsDigest(reader.NamespaceURI, reader.LocalName))
                {
                    this.Digest ??= reader.ReadElementContentAsString().Trim();
                }
                else if (!isInPart(reader.NamespaceURI, reader.LocalName))
                {
                    reader.Skip();
                }
                else
                {
                    if (!isStarted)
                    {
                        this.StartDescription(description);
                        isStarted = true;
                    }

                    long start = this.GetPosition();
                    this.writer.WriteNode(reader, defattr: false);
                    this.AddSize(start);
                }
            });

            if (isStarted)
            {
                this.writer.WriteEndElement();
            }
        }

        /// <summary>
        /// Calls <paramref name="copyChild"/>, which must read past the element, for each child element of the current element.
        /// </summary>
        private void CopyChildren(XmlReader reader, Action copyChild)
        {
            bool isEmpty = reader.IsEmptyElement;
            reader.Read();
            if (isEmpty)
            {
                return;
            }

            while (reader.MoveToContent() != XmlNodeType.EndElement)
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    throw new XmlException("The XMP profile has text between its properties.");
                }

                copyChild();
            }

            reader.Read();
        }

        private static bool IsDigest(string ns, string localName) => localName == HasExtendedXmp && ns == NoteNamespace;

        private void StartDescription(Element description)
        {
            this.StartElement(description);
            foreach (Attribute attribute in description.Attributes)
            {
                if (!attribute.IsProperty)
                {
                    this.WriteAttribute(attribute);
                }
            }
        }

        private void StartElement(Element element)
            => this.writer.WriteStartElement(element.Prefix, element.LocalName, element.Namespace);

        private void WriteAttribute(Attribute attribute)
            => this.writer.WriteAttributeString(attribute.Prefix, attribute.LocalName, attribute.Namespace, attribute.Value);

        private long GetPosition()
        {
            if (this.sizes is null)
            {
                return 0;
            }

            this.writer.Flush();
            return this.stream.Length;
        }

        private void AddSize(long start) => this.sizes?.Add(this.GetPosition() - start);
    }

    /// <summary>
    /// A stream that stops the writer when the output becomes much larger than the input.
    /// </summary>
    private sealed class BoundedStream : MemoryStream
    {
        private readonly long maxLength;

        public BoundedStream(long maxLength) => this.maxLength = maxLength;

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count > this.maxLength - this.Length)
            {
                throw new XmlException("The XMP profile is too large.");
            }

            base.Write(buffer, offset, count);
        }
    }
}
