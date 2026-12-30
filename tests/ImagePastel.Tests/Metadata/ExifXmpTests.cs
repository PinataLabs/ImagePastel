// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Ico;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Cr3;
using PinataLabs.ImagePastel.Tests.Formats.Png;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Metadata;

/// <summary>
/// XMP that a file stores in its Exif, in tag 0x02BC, is the XMP of the image, and is not written as an Exif tag (#634).
/// </summary>
public class ExifXmpTests
{
    private const ushort XmpTag = 0x02BC;

    private const ushort ExifPointer = 0x8769;

    private const ushort Make = 0x010F;

    private const ushort Byte = 1;

    private const ushort Ascii = 2;

    private const ushort Long = 4;

    private const ushort Undefined = 7;

    private static readonly byte[] Xmp = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">exif</x:xmpmeta>"u8.ToArray();

    private static readonly byte[] StandardXmp = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">standard</x:xmpmeta>"u8.ToArray();

    private static readonly Dictionary<string, IImageEncoder> Encoders = new()
    {
        { "jpeg", new JpegEncoder() },
        { "png", new PngEncoder() },
        { "webp lossy", new WebpEncoder { FileFormat = WebpFileFormatType.Lossy } },
        { "webp lossless", new WebpEncoder { FileFormat = WebpFileFormatType.Lossless } },
        { "jxl", new JxlEncoder() },
        { "tiff", new TiffEncoder() },
    };

    public static TheoryData<string> OutputFormats { get; } = new() { "jpeg", "png", "webp lossy", "webp lossless", "jxl", "tiff" };

    public static TheoryData<string> InputFormats { get; } = new() { "jpeg", "png", "png text", "webp", "jxl", "ico" };

    [Theory]
    [MemberData(nameof(InputFormats))]
    public void Load_XmpInExifOnly_IsTheXmpOfTheImage(string format)
    {
        byte[] file = CreateFile(format, ExifBlock((XmpTag, Byte, Xmp)), null);

        using Image<Rgba32> image = Image.Load<Rgba32>(file);
        using Image nativeImage = Image.Load(file);

        Assert.Equal(Xmp, image.Metadata.XmpProfile?.ToByteArray());
        Assert.Equal(Xmp, nativeImage.Metadata.XmpProfile?.ToByteArray());
        Assert.Equal(Xmp, Image.Identify(file).Metadata.XmpProfile?.ToByteArray());
    }

    [Theory]
    [MemberData(nameof(InputFormats))]
    public void Load_XmpInExifAndInItsNormalPlace_UsesTheNormalPlace(string format)
    {
        byte[] exif = ExifBlock((XmpTag, Byte, Xmp));

        foreach (bool exifFirst in new[] { true, false })
        {
            byte[] file = CreateFile(format, exif, StandardXmp, exifFirst);

            using Image image = Image.Load(file);

            Assert.NotNull(image.Metadata.ExifProfile);
            Assert.Equal(StandardXmp, image.Metadata.XmpProfile?.ToByteArray());
            Assert.Equal(StandardXmp, Image.Identify(file).Metadata.XmpProfile?.ToByteArray());
        }
    }

    [Fact]
    public void Load_IgnoreMetadata_SkipsXmpInExif()
    {
        byte[] exif = ExifBlock((XmpTag, Byte, Xmp));
        var decoders = new Dictionary<string, IImageDecoder>
        {
            { "jpeg", new JpegDecoder { IgnoreMetadata = true } },
            { "png", new PngDecoder { IgnoreMetadata = true } },
            { "webp", new WebpDecoder { IgnoreMetadata = true } },
            { "jxl", new JxlDecoder { IgnoreMetadata = true } },
            { "ico", new IcoDecoder { IgnoreMetadata = true } },
        };

        foreach ((string format, IImageDecoder decoder) in decoders)
        {
            using Image image = Image.Load(CreateFile(format, exif, null), decoder);

            Assert.Null(image.Metadata.XmpProfile);
        }
    }

    [Fact]
    public void IconFileLoad_XmpInExifOfAnEntry_IsTheXmpOfItsImage()
    {
        using var stream = new MemoryStream(CreateFile("ico", ExifBlock((XmpTag, Byte, Xmp)), null));

        using IconFile icon = IconFile.Load(stream);

        Assert.Equal(Xmp, icon.Entries[0].Image.Metadata.XmpProfile?.ToByteArray());
    }

    [Fact]
    public void Identify_Cr3WithXmpInExifOnly_HasXmp()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Canon.Child("CMT1").Fields = ExifBlock((XmpTag, Byte, Xmp));
        file.Top.RemoveAll(box => box.Type == "uuid" && box.Fields.AsSpan().StartsWith(Cr3TestFile.XmpUuid));

        IImageInfo info = Image.Identify(file.ToArray());

        Assert.Equal(Xmp, info.Metadata.XmpProfile?.ToByteArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Load_XmpInTheExifDirectory_IsRead(bool bigEndian)
    {
        byte[] exif = ExifBlock(bigEndian, true, (XmpTag, Undefined, Xmp));

        using Image image = Image.Load(CreateFile("png", exif, null));

        Assert.Equal(Xmp, image.Metadata.XmpProfile?.ToByteArray());
    }

    [Fact]
    public void Load_DamagedXmpInExif_IsNotRead()
    {
        byte[] pastTheEnd = ExifBlock((XmpTag, Byte, Xmp)).AsSpan(..^1).ToArray();
        byte[][] blocks =
        {
            ExifBlock((XmpTag, Byte, Array.Empty<byte>())),
            ExifBlock((XmpTag, Undefined, new byte[4])),
            ExifBlock((XmpTag, Ascii, Xmp)),
            ExifBlock((XmpTag, Long, new byte[16])),
            ExifBlock((XmpTag, 99, Xmp)),
            pastTheEnd,
        };

        foreach (string format in new[] { "jpeg", "png", "webp", "jxl" })
        {
            foreach (byte[] block in blocks)
            {
                byte[] file = CreateFile(format, block, null);

                using Image image = Image.Load(file);

                Assert.Null(image.Metadata.XmpProfile);
                Assert.Null(Image.Identify(file).Metadata.XmpProfile);
            }
        }
    }

    // The profile of a PNG with two eXIf chunks is merged, so its values are read before the XMP is taken from them.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_RepeatedXmpInExif_UsesTheFirstWithAValue(bool merged)
    {
        byte[] exif = ExifBlock(
            (XmpTag, Byte, Array.Empty<byte>()),
            (XmpTag, Byte, Xmp),
            (XmpTag, Byte, StandardXmp));
        byte[] png = CreateFile("png", exif, null);
        if (merged)
        {
            png = PngTestFileBuilder.InsertAfterHeader(
                CreateFile("png", ExifBlock((Make, Ascii, "Canon\0"u8.ToArray())), null),
                PngTestFileBuilder.Chunk("eXIf", exif));
        }

        using Image image = Image.Load(png);

        Assert.Equal(Xmp, image.Metadata.XmpProfile?.ToByteArray());
    }

    // The value of a pointer is one offset. A longer one is not a pointer, but its entry is still in the directory.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_XmpInExifNextToADamagedPointer_IsRead(bool pointerFirst)
    {
        (ushort, ushort, byte[]) pointer = (ExifPointer, Long, new byte[8]);
        (ushort, ushort, byte[]) xmp = (XmpTag, Byte, Xmp);
        byte[] exif = pointerFirst ? ExifBlock(pointer, xmp) : ExifBlock(xmp, pointer);

        using Image image = Image.Load(CreateFile("png", exif, null));

        Assert.Equal(Xmp, image.Metadata.XmpProfile?.ToByteArray());
        Assert.Equal(Xmp, image.Metadata.ExifProfile.GetValue(ExifTag.XMP)?.Value);
    }

    // Each entry points at the same packet, so a copy for each would take many times the size of the file.
    [Fact]
    public void Identify_ManyEntriesThatShareLargeXmp_AllocatesInProportionToTheFile()
    {
        byte[] xmp = new byte[4 << 20];
        xmp.AsSpan().Fill((byte)' ');
        byte[] file = CreateFile("png", ExifBlock(Enumerable.Repeat((XmpTag, Byte, xmp), 10).ToArray()), null);

        long before = GC.GetAllocatedBytesForCurrentThread();
        IImageInfo info = Image.Identify(file);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(xmp.Length, info.Metadata.XmpProfile?.ToByteArray().Length);
        Assert.True(allocated < 6L * file.Length, $"Allocated {allocated} bytes for a file of {file.Length}.");
    }

    [Fact]
    public void Load_XmpInExif_DoesNotChangeTheExifProfile()
    {
        byte[] exif = ExifBlock((Make, Ascii, "Canon\0"u8.ToArray()), (XmpTag, Byte, Xmp));

        using Image image = Image.Load(CreateFile("png", exif, null));

        Assert.NotNull(image.Metadata.XmpProfile);
        Assert.Equal(exif, image.Metadata.ExifProfile.ToByteArray());
    }

    [Theory]
    [MemberData(nameof(OutputFormats))]
    public void Save_JpegFileWithXmpInExif_WritesXmpInItsNormalPlaceOnly(string format)
    {
        using Image<Rgba32> image = LoadIptcJpeg();
        byte[] xmp = image.Metadata.ExifProfile.GetValue(ExifTag.XMP).Value;
        byte[] exifBefore = image.Metadata.ExifProfile.ToByteArray();
        Assert.Equal(15332, xmp.Length);
        Assert.Equal(xmp, image.Metadata.XmpProfile?.ToByteArray());

        byte[] saved = Save(image, format);

        AssertXmp(saved, xmp);
        Assert.Equal(1, CountOf(saved, "<x:xmpmeta"u8));
        Assert.Equal(exifBefore, image.Metadata.ExifProfile.ToByteArray());
        Assert.Equal(xmp, image.Metadata.XmpProfile.ToByteArray());
    }

    [Theory]
    [MemberData(nameof(OutputFormats))]
    public void Save_XmpFromExifRemovedOrChanged_DoesNotWriteTheOldXmp(string format)
    {
        using Image<Rgba32> image = LoadIptcJpeg();

        image.Metadata.XmpProfile = null;
        byte[] withoutXmp = Save(image, format);
        image.Metadata.XmpProfile = new XmpProfile(StandardXmp);
        byte[] withNewXmp = Save(image, format);

        AssertXmp(withoutXmp, null);
        Assert.Equal(0, CountOf(withoutXmp, "<x:xmpmeta"u8));
        AssertXmp(withNewXmp, StandardXmp);
        Assert.Equal(1, CountOf(withNewXmp, "<x:xmpmeta"u8));
    }

    [Theory]
    [MemberData(nameof(OutputFormats))]
    public void Save_ExifWithOnlyXmp_WritesNoExif(string format)
    {
        using var image = new Image<Rgba32>(8, 8);
        image.Metadata.ExifProfile = new ExifProfile();
        image.Metadata.ExifProfile.SetValue(ExifTag.XMP, Xmp);

        byte[] saved = Save(image, format);

        Assert.Equal(0, CountOf(saved, "<x:xmpmeta"u8));
        using Image<Rgba32> loaded = Image.Load<Rgba32>(saved);
        Assert.Null(loaded.Metadata.ExifProfile);
        Assert.Equal(Xmp, image.Metadata.ExifProfile.GetValue(ExifTag.XMP).Value);
    }

    private static Image<Rgba32> LoadIptcJpeg() => Image.Load<Rgba32>(TestFile.Create(TestImages.Jpeg.Baseline.Iptc).Bytes);

    private static void AssertXmp(byte[] file, byte[] expected)
    {
        using Image<Rgba32> image = Image.Load<Rgba32>(file);
        ImageFrameMetadata frame = image.Frames.RootFrame.Metadata;
        Assert.Equal(expected, (image.Metadata.XmpProfile ?? frame.XmpProfile)?.ToByteArray());

        // Exif from the source is still saved. Only a TIFF frame has the tag, as its directory is where TIFF stores XMP.
        ExifProfile exif = image.Metadata.ExifProfile ?? frame.ExifProfile;
        Assert.NotEmpty(exif.Values);
        Assert.Equal(expected is not null && frame.ExifProfile is not null ? 1 : 0, exif.Values.Count(value => value.Tag == ExifTag.XMP));
    }

    private static int CountOf(byte[] data, ReadOnlySpan<byte> text)
    {
        int count = 0;
        ReadOnlySpan<byte> rest = data;
        for (int index = rest.IndexOf(text); index >= 0; index = rest.IndexOf(text))
        {
            count++;
            rest = rest.Slice(index + text.Length);
        }

        return count;
    }

    private static byte[] Save(Image image, string format)
    {
        using var stream = new MemoryStream();
        image.Save(stream, Encoders[format]);
        return stream.ToArray();
    }

    private static byte[] ExifBlock(params (ushort Tag, ushort Type, byte[] Value)[] entries) => ExifBlock(false, false, entries);

    /// <summary>
    /// Builds an Exif block of one directory, or of one that only points to the Exif directory with the entries.
    /// Entries with the same array share its bytes.
    /// </summary>
    private static byte[] ExifBlock(bool bigEndian, bool inExifDirectory, params (ushort Tag, ushort Type, byte[] Value)[] entries)
    {
        using var stream = new MemoryStream();
        stream.Write(bigEndian ? "MM\0*"u8 : "II*\0"u8);
        Write32(8);
        if (inExifDirectory)
        {
            Write16(1);
            Write16(ExifPointer);
            Write16(Long);
            Write32(1);
            Write32(26);
            Write32(0);
        }

        var offsets = new Dictionary<byte[], uint>();
        uint end = (uint)stream.Length + 2 + ((uint)entries.Length * 12) + 4;
        Write16((ushort)entries.Length);
        foreach ((ushort tag, ushort type, byte[] value) in entries)
        {
            Write16(tag);
            Write16(type);
            Write32((uint)value.Length / (type == Long ? 4u : 1u));
            if (value.Length <= 4)
            {
                stream.Write(value);
                stream.Write(new byte[4 - value.Length]);
                continue;
            }

            if (!offsets.TryGetValue(value, out uint offset))
            {
                offset = end;
                offsets.Add(value, offset);
                end += (uint)value.Length;
            }

            Write32(offset);
        }

        Write32(0);
        foreach (byte[] value in offsets.Keys)
        {
            stream.Write(value);
        }

        return stream.ToArray();

        void Write16(ushort value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, bigEndian ? BinaryPrimitives.ReverseEndianness(value) : value);
            stream.Write(bytes);
        }

        void Write32(uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, bigEndian ? BinaryPrimitives.ReverseEndianness(value) : value);
            stream.Write(bytes);
        }
    }

    // Builds a file with the Exif as given, because no encoder writes tag 0x02BC.
    private static byte[] CreateFile(string format, byte[] exif, byte[] xmp, bool exifFirst = true)
    {
        using var image = new Image<Rgba32>(8, 8);
        byte[] exifPart = format switch
        {
            "jpeg" => JpegSegment([.. "Exif\0\0"u8, .. exif]),
            "png" or "ico" => PngTestFileBuilder.Chunk("eXIf", exif),
            "png text" => PngTestFileBuilder.Chunk("tEXt", RawExifText(exif)),
            "webp" => RiffChunk("EXIF", exif),
            _ => JxlBox("Exif", [0, 0, 0, 0, .. exif]),
        };
        byte[] xmpPart = xmp is null
            ? []
            : format switch
            {
                "jpeg" => JpegSegment([.. "http://ns.adobe.com/xap/1.0/\0"u8, .. xmp]),
                "png" or "ico" or "png text" => PngTestFileBuilder.Chunk("iTXt", [.. "XML:com.adobe.xmp\0\0\0\0\0"u8, .. xmp]),
                "webp" => RiffChunk("XMP ", xmp),
                _ => JxlBox("xml ", xmp),
            };
        byte[] parts = exifFirst ? [.. exifPart, .. xmpPart] : [.. xmpPart, .. exifPart];

        switch (format)
        {
            case "jpeg":
                byte[] jpeg = Save(image, "jpeg");
                return [.. jpeg.AsSpan(0, 2), .. parts, .. jpeg.AsSpan(2)];
            case "png":
            case "png text":
                return PngTestFileBuilder.InsertAfterHeader(Save(image, "png"), parts);
            case "ico":
                byte[] png = PngTestFileBuilder.InsertAfterHeader(Save(image, "png"), parts);
                byte[] header = [0, 0, 1, 0, 1, 0, 8, 8, 0, 0, 1, 0, 32, 0, 0, 0, 0, 0, 22, 0, 0, 0];
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(14), (uint)png.Length);
                return [.. header, .. png];
            case "webp":
                byte flags = (byte)(0x08 | (xmp is null ? 0 : 0x04));
                byte[] extended = RiffChunk("VP8X", [flags, 0, 0, 0, 7, 0, 0, 7, 0, 0]);
                return RiffChunk("RIFF", [.. "WEBP"u8, .. extended, .. Save(image, "webp lossless").AsSpan(12), .. parts]);
            default:
                byte[] signature = JxlBox("JXL ", [0x0D, 0x0A, 0x87, 0x0A]);
                byte[] type = JxlBox("ftyp", "jxl \0\0\0\0jxl "u8.ToArray());
                return [.. signature, .. type, .. parts, .. JxlBox("jxlc", Save(image, "jxl"))];
        }
    }

    private static byte[] JpegSegment(byte[] data)
        => [0xFF, 0xE1, (byte)((data.Length + 2) >> 8), (byte)(data.Length + 2), .. data];

    private static byte[] RawExifText(byte[] exif)
        => Encoding.ASCII.GetBytes($"Raw profile type exif\0\nexif\n{exif.Length + 6}\n{Convert.ToHexString([.. "Exif\0\0"u8, .. exif])}\n");

    private static byte[] RiffChunk(string type, byte[] data)
    {
        byte[] length = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(length, (uint)data.Length);
        return [.. Encoding.ASCII.GetBytes(type), .. length, .. data, .. new byte[data.Length % 2]];
    }

    private static byte[] JxlBox(string type, byte[] data)
    {
        byte[] length = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length + 8);
        return [.. length, .. Encoding.ASCII.GetBytes(type), .. data];
    }
}
