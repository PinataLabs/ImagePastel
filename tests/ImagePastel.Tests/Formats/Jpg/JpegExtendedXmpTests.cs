// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// XMP larger than one segment, as section 1.1.3.1 of the XMP Specification Part 3 describes it (#663).
/// </summary>
[Trait("Format", "Jpg")]
public class JpegExtendedXmpTests
{
    private const int MaxStandardLength = 65502;

    private const int MaxSegmentData = 65504;

    private const string StandardMarker = "http://ns.adobe.com/xap/1.0/\0";

    private const string ExtendedMarker = "http://ns.adobe.com/xmp/extension/\0";

    private const string Digest = "0123456789ABCDEF0123456789ABCDEF";

    private const string OtherDigest = "FEDCBA9876543210FEDCBA9876543210";

    private const string Head =
        "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\" xmlns:a=\"urn:a\">";

    private const string Tail = "</rdf:RDF></x:xmpmeta>";

    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";

    private static readonly string LargePacket = Head
        + "<!-- comment --><rdf:Description rdf:about=\"urn:it\" a:short=\"s&amp;&#xA;t\" a:long=\"" + new string('L', 70_000) + "\" xmlns:b=\"urn:b\">"
        + "<b:space> </b:space><b:text>" + new string('\u00E9', 40_000) + "&#xD;</b:text>"
        + "<b:list><rdf:Bag>" + string.Concat(Enumerable.Range(0, 5_000).Select(i => $"<rdf:li xml:lang=\"en\">{i}</rdf:li>")) + "</rdf:Bag></b:list>"
        + "</rdf:Description><rdf:Description rdf:about=\"urn:it\"><a:title>Title</a:title></rdf:Description>"
        + Tail;

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("utf-32BE")]
    public void Save_LargeXmp_WritesStandardAndExtendedXmp(string encoding)
    {
        byte[] packet = Encoding.GetEncoding(encoding).GetBytes(LargePacket);
        byte[] original = packet.ToArray();

        byte[] file = Save(packet);

        Assert.Equal(original, packet);
        byte[] standard = Assert.Single(ReadSegments(file, StandardMarker));
        Assert.InRange(standard.Length, 1, MaxStandardLength);
        string text = Encoding.UTF8.GetString(standard);
        Assert.StartsWith("<?xpacket begin=", text);
        Assert.EndsWith("<?xpacket end=\"w\"?>", text);

        List<byte[]> segments = ReadSegments(file, ExtendedMarker);
        Assert.True(segments.Count > 1);
        byte[] extended = segments.SelectMany(x => x.Skip(40)).ToArray();
        string digest = Convert.ToHexString(MD5.HashData(extended));
        Assert.Equal(digest, (string)XDocument.Parse(text).Descendants().Attributes(XName.Get("HasExtendedXMP", "http://ns.adobe.com/xmp/note/")).Single());
        Assert.DoesNotContain("xpacket", Encoding.UTF8.GetString(extended));

        uint offset = 0;
        foreach (byte[] segment in segments)
        {
            Assert.Equal(digest, Encoding.ASCII.GetString(segment, 0, 32));
            Assert.Equal((uint)extended.Length, BinaryPrimitives.ReadUInt32BigEndian(segment.AsSpan(32)));
            Assert.Equal(offset, BinaryPrimitives.ReadUInt32BigEndian(segment.AsSpan(36)));
            offset += (uint)segment.Length - 40;
        }
    }

    [Fact]
    public void Save_LargeXmp_LoadsWithTheSameProperties()
    {
        byte[] first = LoadXmp(Save(Encoding.UTF8.GetBytes(LargePacket)));
        byte[] second = LoadXmp(Save(first));
        byte[] third = LoadXmp(Save(second));

        List<string> expected = GetProperties(Encoding.UTF8.GetBytes(LargePacket));
        Assert.Equal(6, expected.Count);
        Assert.Equal(expected, GetProperties(first));
        Assert.Equal(expected, GetProperties(second));
        Assert.Equal(second, third);
    }

    [Fact]
    public void Save_LargeXmpWithManyProperties_KeepsTheSmallOnesInTheStandardPart()
    {
        string packet = Head + "<rdf:Description rdf:about=\"\">"
            + string.Concat(Enumerable.Range(0, 1_000).Select(i => $"<a:p{i}>{new string('x', i)}</a:p{i}>"))
            + "</rdf:Description>" + Tail;

        byte[] file = Save(Encoding.UTF8.GetBytes(packet));

        byte[] standard = Assert.Single(ReadSegments(file, StandardMarker));
        Assert.InRange(standard.Length, MaxStandardLength - 1_100, MaxStandardLength);
        Assert.Contains("<a:p0></a:p0>", Encoding.UTF8.GetString(standard));
        Assert.Equal(GetProperties(Encoding.UTF8.GetBytes(packet)), GetProperties(LoadXmp(file)));
    }

    [Fact]
    public void Save_XmpThatFitsInOneSegment_WritesTheSameBytes()
    {
        byte[] packet = Encoding.UTF8.GetBytes((Head + Tail).PadRight(MaxSegmentData));

        byte[] file = Save(packet);

        Assert.Equal(packet, Assert.Single(ReadSegments(file, StandardMarker)));
        Assert.Empty(ReadSegments(file, ExtendedMarker));
        Assert.Equal(packet, LoadXmp(file));
    }

    [Fact]
    public void Save_XmpThatFitsWithoutPadding_WritesOneSegment()
    {
        byte[] packet = Encoding.UTF8.GetBytes((Head + "<rdf:Description a:p=\"1\"/>" + Tail).PadRight(MaxSegmentData + 1));

        byte[] file = Save(packet);

        Assert.InRange(Assert.Single(ReadSegments(file, StandardMarker)).Length, 1, 1_000);
        Assert.Empty(ReadSegments(file, ExtendedMarker));
        Assert.Equal(GetProperties(packet), GetProperties(LoadXmp(file)));
    }

    [Theory]
    [InlineData("<a>")]
    [InlineData("<a/>")]
    [InlineData("<!DOCTYPE x><x/>")]
    [InlineData(Head + "text" + Tail)]
    [InlineData(Head + "<a:p/>" + Tail)]
    [InlineData(Head + "</rdf:RDF><a/></x:xmpmeta>")]
    [InlineData(Head + "<rdf:Description a:p=\"\u00FF\"/>" + Tail)]
    public void Save_LargeXmpThatCannotBeSplit_WritesTheSameBytesInSeveralSegments(string xmp)
    {
        // U+00FF becomes a byte that is not valid in UTF-8.
        byte[] packet = Encoding.Latin1.GetBytes(xmp.PadRight(150_000));

        byte[] file = Save(packet);

        Assert.Equal(3, ReadSegments(file, StandardMarker).Count);
        Assert.Empty(ReadSegments(file, ExtendedMarker));
        Assert.Equal(packet, LoadXmp(file));
    }

    [Fact]
    public void Save_XmpOverTheDocumentLimit_LoadsWithTheSameBytes()
    {
        byte[] packet = Encoding.UTF8.GetBytes(LargePacket.PadRight((16 * 1024 * 1024) + 1));

        Assert.Equal(packet, LoadXmp(Save(packet)));
    }

    // Versions up to 3.1.0 cut the packet into segments that all have the standard marker.
    [Fact]
    public void Load_PacketCutIntoStandardSegments_JoinsThem()
    {
        byte[] packet = Encoding.UTF8.GetBytes(LargePacket);
        byte[][] segments = packet.Chunk(MaxSegmentData).Select(x => Segment(StandardMarker, x)).ToArray();

        Assert.Equal(packet, LoadXmp(CreateFile(segments)));
    }

    [Fact]
    public void Load_ExtendedXmp_MergesTheParts()
    {
        const string Extended =
            "<r:RDF xmlns:r='http://www.w3.org/1999/02/22-rdf-syntax-ns#' xmlns:a='urn:other' xmlns:c='urn:c'>"
            + "<r:Description r:about='' xmlns:d='urn:a' d:both='extended' c:attribute='1'><a:conflict>2</a:conflict><c:element>3</c:element></r:Description></r:RDF>";
        byte[] extended = Encoding.UTF8.GetBytes(Extended);

        // In another order, with a repeat, and with a lowercase digest.
        byte[] merged = LoadXmp(CreateFile(
            Chunk(Digest, extended.Length, 100, extended[100..]),
            Chunk(OtherDigest, 1, 0, [0]),
            Segment(StandardMarker, Standard("<a:both>standard</a:both>")),
            Chunk(Digest, extended.Length, 100, extended[100..]),
            Chunk(Digest.ToLowerInvariant(), extended.Length, 0, extended[..100])));

        Assert.Equal(
            ["{urn:a}both=standard", "{urn:c}attribute=1", "{urn:c}element=3", "{urn:other}conflict=2"],
            GetProperties(merged));
    }

    public static TheoryData<string> BadParts => new()
    {
        "other digest", "gap", "overlap", "end missing", "length too large", "length too small", "offset too large", "not XML", "no chunk"
    };

    [Theory]
    [MemberData(nameof(BadParts))]
    public void Load_BadExtendedXmp_KeepsTheStandardPart(string fault)
    {
        byte[] extended = Encoding.UTF8.GetBytes(Head + "<rdf:Description a:p=\"1\"/>" + Tail);
        int length = extended.Length;
        byte[] standard = Standard("<a:s/>");
        byte[] start = Chunk(Digest, length, 0, extended[..50]);
        byte[] end = Chunk(Digest, length, 50, extended[50..]);
        byte[][] segments = fault switch
        {
            "other digest" => [Chunk(OtherDigest, length, 0, extended)],
            "gap" => [start, Chunk(Digest, length, 51, extended[51..])],
            "overlap" => [start, Chunk(Digest, length, 49, extended[49..])],
            "end missing" => [start],
            "length too large" => [Chunk(Digest, -1, 0, extended)],
            "length too small" => [Chunk(Digest, length - 1, 0, extended)],
            "offset too large" => [start, end, Chunk(Digest, length, -1, [0])],
            "not XML" => [Chunk(Digest, 3, 0, "<a>"u8.ToArray())],
            _ => [Chunk(Digest, 0, 0, [])],
        };

        Assert.Equal(standard, LoadXmp(CreateFile([Segment(StandardMarker, standard), .. segments])));
        Assert.Equal(
            GetProperties(Encoding.UTF8.GetBytes(Head + "<rdf:Description a:p=\"1\"/><rdf:Description><a:s/></rdf:Description>" + Tail)),
            GetProperties(LoadXmp(CreateFile(Segment(StandardMarker, standard), start, end))));
    }

    [Fact]
    public void Load_ExtendedXmpWithoutStandardXmp_HasNoProfile()
        => Assert.Null(Image.Identify(CreateFile(Chunk(Digest, 1, 0, [0]))).Metadata.XmpProfile);

    // The declaration of a prefix that the parts use for different namespaces is repeated at each use.
    [Fact]
    public void Load_ExtendedXmp_AllocatesInProportionToTheFile()
    {
        string part = "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\" xmlns:a=\"" + new string('u', 1_000) + "\"><rdf:Description>"
            + string.Concat(Enumerable.Repeat("<a:b/>", 100_000)) + "</rdf:Description></rdf:RDF>";
        byte[] extended = Encoding.UTF8.GetBytes(part);
        byte[] standard = Standard("<a:s/>");
        List<byte[]> segments = [Segment(StandardMarker, standard)];
        const int ChunkLength = 100;
        for (int offset = 0; offset < extended.Length; offset += ChunkLength)
        {
            segments.Add(Chunk(Digest, extended.Length, offset, extended[offset..Math.Min(offset + ChunkLength, extended.Length)]));
            segments.Add(Chunk(OtherDigest, -1, offset, []));
        }

        byte[] file = CreateFile([.. segments]);
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] actual = Image.Identify(file).Metadata.XmpProfile.ToByteArray();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(standard, actual);
        Assert.InRange(allocated, 1, 40L * file.Length);
    }

    private static byte[] Standard(string property) => Encoding.UTF8.GetBytes(
        Head + "<rdf:Description xmlns:xmpNote=\"http://ns.adobe.com/xmp/note/\"><xmpNote:HasExtendedXMP>" + Digest + "</xmpNote:HasExtendedXMP>"
        + property + "</rdf:Description>" + Tail);

    private static byte[] Chunk(string digest, int fullLength, int offset, byte[] data)
    {
        byte[] body = new byte[40 + data.Length];
        Encoding.ASCII.GetBytes(digest, body);
        BinaryPrimitives.WriteInt32BigEndian(body.AsSpan(32), fullLength);
        BinaryPrimitives.WriteInt32BigEndian(body.AsSpan(36), offset);
        data.CopyTo(body, 40);
        return Segment(ExtendedMarker, body);
    }

    private static byte[] Segment(string marker, byte[] data)
    {
        byte[] header = [0xFF, 0xE1, 0, 0, .. Encoding.ASCII.GetBytes(marker)];
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2), checked((ushort)(header.Length - 2 + data.Length)));
        return [.. header, .. data];
    }

    private static byte[] CreateFile(params byte[][] segments)
    {
        byte[] file = Save(null);
        return [.. file[..2], .. segments.SelectMany(x => x), .. file[2..]];
    }

    private static byte[] Save(byte[] xmp)
    {
        using var image = new Image<L8>(1, 1);
        image.Metadata.XmpProfile = xmp is null ? null : new XmpProfile(xmp);
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return stream.ToArray();
    }

    private static byte[] LoadXmp(byte[] file)
    {
        using Image image = Image.Load(file);
        return image.Metadata.XmpProfile.ToByteArray();
    }

    private static List<byte[]> ReadSegments(byte[] file, string marker)
    {
        var segments = new List<byte[]>();
        int position = 2;
        while (file[position + 1] != 0xDA)
        {
            int length = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(position + 2));
            byte[] data = file.AsSpan(position + 4, length - 2).ToArray();
            if (data.AsSpan().StartsWith(Encoding.ASCII.GetBytes(marker)))
            {
                segments.Add(data[marker.Length..]);
            }

            position += 2 + length;
        }

        return segments;
    }

    private static List<string> GetProperties(byte[] xmp)
    {
        using var stream = new MemoryStream(xmp);
        IEnumerable<XElement> descriptions = XDocument.Load(stream, LoadOptions.PreserveWhitespace).Descendants(Rdf + "Description");
        return descriptions
            .SelectMany(x => x.Attributes()
                .Where(y => !y.IsNamespaceDeclaration && y.Name.Namespace != Rdf)
                .Select(y => $"{y.Name}={y.Value}")
                .Concat(x.Elements().Select(y => $"{y.Name}={(y.HasElements ? string.Join("|", y.Descendants().Select(z => $"{z.Name}{z.Attribute(XNamespace.Xml + "lang")}{z.Value}")) : y.Value)}")))
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();
    }
}
