// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.Metadata.Profiles.Iptc;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Metadata.Profiles.Exif;

/// <summary>
/// Large arrays are saved and loaded without an object for each value (#698).
/// </summary>
[Trait("Profile", "Exif")]
public class ExifArrayMemoryTests
{
    private const int Size = 2_000_000;

    // At most 3 times the size is needed. With an object for each value some of these cases need 6 times the size, and others up to 51 times.
    private const int MaxAllocated = 5 * Size;

    private const ExifTagValue PrivateTag = (ExifTagValue)0xFDE8;

    public enum LargeMetadata
    {
        Xmp,
        Icc,
        Iptc,
        ExifShorts,
        ExifRationals
    }

    public static TheoryData<ExifDataType, bool> ArrayTypes()
    {
        TheoryData<ExifDataType, bool> data = new();
        foreach (ExifDataType type in Enum.GetValues<ExifDataType>())
        {
            if (type is not (ExifDataType.Unknown or ExifDataType.Ascii or ExifDataType.Ifd or ExifDataType.Ifd8))
            {
                data.Add(type, false);
                data.Add(type, true);
            }
        }

        return data;
    }

    [Theory]
    [InlineData(LargeMetadata.Xmp)]
    [InlineData(LargeMetadata.Icc)]
    [InlineData(LargeMetadata.Iptc)]
    [InlineData(LargeMetadata.ExifShorts)]
    [InlineData(LargeMetadata.ExifRationals)]
    public void SaveAsTiff_LargeMetadata_AllocatesASmallMultipleOfItsSize(LargeMetadata kind)
    {
        using Image<L8> image = new(1, 1);
        SetMetadata(image.Metadata, kind);
        using MemoryStream stream = new(2 * Size);

        long allocated = Measure(() => image.SaveAsTiff(stream));

        Assert.True(stream.Length > Size);
        Assert.True(allocated < MaxAllocated, $"Allocated {allocated} bytes.");
    }

    [Theory]
    [MemberData(nameof(ArrayTypes))]
    public void ReadAndWrite_LargeArray_AllocatesASmallMultipleOfItsSize(ExifDataType type, bool bigEndian)
    {
        byte[] exif = BuildExif(type, CreateValue(type, Size / (int)ExifDataTypes.GetSize(type)), bigEndian);
        byte[] written = new byte[Size];

        long allocated = Measure(() => ExifWriter.WriteValue(new ExifReader(exif).ReadValues().Single(), written, 0));

        Assert.True(allocated < MaxAllocated, $"Allocated {allocated} bytes.");
    }

    [Theory]
    [MemberData(nameof(ArrayTypes))]
    public void ReadAndWrite_ArrayOfAnyLength_KeepsTheBytes(ExifDataType type, bool bigEndian)
    {
        foreach (int count in new[] { 2, 3, 4, 5, 1000 })
        {
            byte[] value = CreateValue(type, count);
            byte[] written = new byte[value.Length];

            IExifValue read = new ExifReader(BuildExif(type, value, bigEndian)).ReadValues().Single();
            int length = ExifWriter.WriteValue(read, written, 0);

            Assert.Equal(type, read.DataType);
            Assert.Equal(value.Length, length);
            Assert.Equal(value, written);
        }
    }

    [Theory]
    [InlineData(ushort.MaxValue, ExifDataType.Short, new byte[] { 1, 0, 0, 0, 255, 255 })]
    [InlineData(ushort.MaxValue + 1, ExifDataType.Long, new byte[] { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0 })]
    public void Write_NumberArray_ClampsNegativeValuesToZero(int last, ExifDataType type, byte[] expected)
    {
        IExifValue value = ExifValues.Create(ExifTag.ImageLayer);
        Assert.True(value.TrySetValue(new Number[] { 1u, -1, last }));
        byte[] written = new byte[expected.Length];

        ExifWriter.WriteValue(value, written, 0);

        Assert.Equal(type, value.DataType);
        Assert.Equal(expected, written);
    }

    // The type in the file is not that of the tag, so the values are converted.
    [Theory]
    [InlineData((ushort)ExifTagValue.ISOSpeedRatings, ExifDataType.SignedByte, 0)]
    [InlineData((ushort)ExifTagValue.XResolution, ExifDataType.Short, 0)]
    [InlineData((ushort)ExifTagValue.Compression, ExifDataType.Short, 7)]
    public void LoadTiff_LargeArrayOfAnotherType_AllocatesASmallMultipleOfItsSize(ushort tag, ExifDataType type, byte last)
    {
        byte[] value = new byte[Size];
        if (tag == (ushort)ExifTagValue.Compression)
        {
            for (int i = 0; i < Size; i += 2)
            {
                value[i] = (byte)TiffCompression.None;
            }
        }

        value[^2] = last;
        byte[] tiff = new TiffTestFileBuilder()
            .AddPage(new byte[] { 42 })
            .AddShort(ExifTagValue.ImageWidth, 1)
            .AddShort(ExifTagValue.ImageLength, 1)
            .AddShort(ExifTagValue.BitsPerSample, 8)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)TiffPhotometricInterpretation.BlackIsZero)
            .AddEntry((ExifTagValue)tag, type, Size / ExifDataTypes.GetSize(type), value)
            .Build();

        ExifProfile profile = null;
        long allocated = Measure(() =>
        {
            using Image image = Image.Load(tiff);
            profile = image.Frames.RootFrame.Metadata.ExifProfile;
        });

        Assert.DoesNotContain(profile.InvalidTags, t => (ushort)t == tag);
        Assert.True(allocated < MaxAllocated, $"Allocated {allocated} bytes.");
    }

    private static long Measure(Action action)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static void SetMetadata(ImageMetadata metadata, LargeMetadata kind)
    {
        switch (kind)
        {
            case LargeMetadata.Xmp:
                metadata.XmpProfile = new XmpProfile(new byte[Size]);
                break;
            case LargeMetadata.Icc:
                metadata.IccProfile = new IccProfile(new byte[Size]);
                break;
            case LargeMetadata.Iptc:
                metadata.IptcProfile = new IptcProfile();
                metadata.IptcProfile.SetValue(IptcTag.Caption, new string('a', Size), strict: false);
                break;
            case LargeMetadata.ExifShorts:
                metadata.ExifProfile = new ExifProfile();
                metadata.ExifProfile.SetValue(ExifTag.ISOSpeedRatings, new ushort[Size / 2]);
                break;
            case LargeMetadata.ExifRationals:
                metadata.ExifProfile = new ExifProfile();
                metadata.ExifProfile.SetValue(ExifTag.LensSpecification, new Rational[Size / 8]);
                break;
        }
    }

    // Each byte is different from those next to it, and the largest LONG8 does not fit in a LONG.
    private static byte[] CreateValue(ExifDataType type, int count)
        => Enumerable.Range(0, count * (int)ExifDataTypes.GetSize(type)).Select(i => (byte)((i * 37) + 1)).ToArray();

    private static byte[] BuildExif(ExifDataType type, byte[] littleEndianValue, bool bigEndian)
    {
        byte[] value = littleEndianValue;
        int size = (int)ExifDataTypes.GetSize(type);
        uint count = (uint)(value.Length / size);
        if (bigEndian)
        {
            int word = type is ExifDataType.Rational or ExifDataType.SignedRational ? 4 : size;
            value = value.ToArray();
            for (int i = 0; i < value.Length; i += word)
            {
                value.AsSpan(i, word).Reverse();
            }
        }

        // Header, a directory with one entry, and the value if it is longer than the entry holds.
        const int valueOffset = 26;
        byte[] exif = new byte[valueOffset + Math.Max(value.Length, 4)];
        exif[0] = exif[1] = (byte)(bigEndian ? 'M' : 'I');
        Write16(2, 42);
        Write32(4, 8);
        Write16(8, 1);
        Write16(10, (ushort)PrivateTag);
        Write16(12, (ushort)type);
        Write32(14, count);
        if (value.Length > 4)
        {
            Write32(18, valueOffset);
            value.CopyTo(exif, valueOffset);
        }
        else
        {
            value.CopyTo(exif, 18);
        }

        return exif;

        void Write16(int offset, ushort number) => BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(offset), bigEndian ? BinaryPrimitives.ReverseEndianness(number) : number);

        void Write32(int offset, uint number) => BinaryPrimitives.WriteUInt32LittleEndian(exif.AsSpan(offset), bigEndian ? BinaryPrimitives.ReverseEndianness(number) : number);
    }
}
