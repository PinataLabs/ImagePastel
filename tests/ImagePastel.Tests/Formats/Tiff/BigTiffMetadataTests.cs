// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Writers;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

[Trait("Format", "Tiff")]
public class BigTiffMetadataTests
{
    [Fact]
    public void ExifLong8()
    {
        var long8 = new ExifLong8(ExifTagValue.StripByteCounts);

        Assert.True(long8.TrySetValue(0));
        Assert.Equal(0UL, long8.GetValue());

        Assert.True(long8.TrySetValue(100u));
        Assert.Equal(100UL, long8.GetValue());

        Assert.True(long8.TrySetValue(ulong.MaxValue));
        Assert.Equal(ulong.MaxValue, long8.GetValue());

        Assert.False(long8.TrySetValue(-65));
        Assert.Equal(ulong.MaxValue, long8.GetValue());
    }

    [Fact]
    public void ExifSignedLong8()
    {
        var long8 = new ExifSignedLong8(ExifTagValue.ImageID);

        Assert.False(long8.TrySetValue(0));

        Assert.True(long8.TrySetValue(0L));
        Assert.Equal(0L, long8.GetValue());

        Assert.True(long8.TrySetValue(-100L));
        Assert.Equal(-100L, long8.GetValue());
        Assert.Equal(ExifDataType.SignedLong8, long8.DataType);

        Assert.True(long8.TrySetValue(long.MaxValue));
        Assert.Equal(long.MaxValue, long8.GetValue());
        Assert.Equal(ExifDataType.SignedLong8, long8.DataType);
    }

    [Fact]
    public void ExifLong8Array()
    {
        var long8 = new ExifLong8Array(ExifTagValue.StripOffsets);

        Assert.True(long8.TrySetValue((short)-123));
        Assert.Equal(new[] { 0UL }, long8.GetValue());

        Assert.True(long8.TrySetValue((ushort)123));
        Assert.Equal(new[] { 123UL }, long8.GetValue());

        Assert.True(long8.TrySetValue((short)123));
        Assert.Equal(new[] { 123UL }, long8.GetValue());

        Assert.True(long8.TrySetValue(123));
        Assert.Equal(new[] { 123UL }, long8.GetValue());

        Assert.True(long8.TrySetValue(123u));
        Assert.Equal(new[] { 123UL }, long8.GetValue());

        Assert.True(long8.TrySetValue(123L));
        Assert.Equal(new[] { 123UL }, long8.GetValue());

        Assert.True(long8.TrySetValue(123UL));
        Assert.Equal(new[] { 123UL }, long8.GetValue());

        Assert.True(long8.TrySetValue(new short[] { -1, 2, -3, 4 }));
        Assert.Equal(new ulong[] { 0, 2UL, 0, 4UL }, long8.GetValue());

        Assert.True(long8.TrySetValue(new[] { 1, 2, 3, 4 }));
        Assert.Equal(new[] { 1UL, 2UL, 3UL, 4UL }, long8.GetValue());
        Assert.Equal(ExifDataType.Long, long8.DataType);

        Assert.True(long8.TrySetValue(new[] { 1, 2, 3, 4, long.MaxValue }));
        Assert.Equal(new[] { 1UL, 2UL, 3UL, 4UL, (ulong)long.MaxValue }, long8.GetValue());
        Assert.Equal(ExifDataType.Long8, long8.DataType);
    }

    [Fact]
    public void ExifSignedLong8Array()
    {
        var long8 = new ExifSignedLong8Array(ExifTagValue.StripOffsets);

        Assert.True(long8.TrySetValue(new[] { 0L }));
        Assert.Equal(new[] { 0L }, long8.GetValue());
        Assert.Equal(ExifDataType.SignedLong8, long8.DataType);

        Assert.True(long8.TrySetValue(new[] { -1L, 2L, long.MinValue, 4L }));
        Assert.Equal(new[] { -1L, 2L, long.MinValue, 4L }, long8.GetValue());
        Assert.Equal(ExifDataType.SignedLong8, long8.DataType);
    }

    [Fact]
    public void NotCoveredTags()
    {
        using var input = new Image<Rgba32>(10, 10);

        var testTags = new Dictionary<ExifTag, (ExifDataType DataType, object Value)>
        {
            { new ExifTag<float[]>((ExifTagValue)0xdd01), (ExifDataType.SingleFloat, new float[] { 1.2f, 2.3f, 4.5f }) },
            { new ExifTag<float>((ExifTagValue)0xdd02), (ExifDataType.SingleFloat, 2.345f) },
            { new ExifTag<double[]>((ExifTagValue)0xdd03), (ExifDataType.DoubleFloat, new double[] { 4.5, 6.7 }) },
            { new ExifTag<double>((ExifTagValue)0xdd04), (ExifDataType.DoubleFloat, 8.903) },
            { new ExifTag<sbyte>((ExifTagValue)0xdd05), (ExifDataType.SignedByte, (sbyte)-3) },
            { new ExifTag<sbyte[]>((ExifTagValue)0xdd06), (ExifDataType.SignedByte, new sbyte[] { -3, 0, 5 }) },
            { new ExifTag<int[]>((ExifTagValue)0xdd07), (ExifDataType.SignedLong, new int[] { int.MinValue, 1, int.MaxValue }) },
            { new ExifTag<uint[]>((ExifTagValue)0xdd08), (ExifDataType.Long, new uint[] { 0, 1, uint.MaxValue }) },
            { new ExifTag<short>((ExifTagValue)0xdd09), (ExifDataType.SignedShort, (short)-1234) },
            { new ExifTag<ushort>((ExifTagValue)0xdd10), (ExifDataType.Short, (ushort)1234) },
        };

        // arrange
        var values = new List<IExifValue>();
        foreach (KeyValuePair<ExifTag, (ExifDataType DataType, object Value)> tag in testTags)
        {
            ExifValue newExifValue = ExifValues.Create((ExifTagValue)(ushort)tag.Key, tag.Value.DataType, tag.Value.Value is Array);

            Assert.True(newExifValue.TrySetValue(tag.Value.Value));
            values.Add(newExifValue);
        }

        input.Frames.RootFrame.Metadata.ExifProfile = new ExifProfile(values, Array.Empty<ExifTag>());

        // act
        var encoder = new TiffEncoder();
        using var memStream = new MemoryStream();
        input.Save(memStream, encoder);

        // assert
        memStream.Position = 0;
        using var output = Image.Load<Rgba32>(memStream);
        ImageFrameMetadata loadedFrameMetadata = output.Frames.RootFrame.Metadata;
        foreach (KeyValuePair<ExifTag, (ExifDataType DataType, object Value)> tag in testTags)
        {
            IExifValue exifValue = loadedFrameMetadata.ExifProfile.GetValueInternal(tag.Key);
            Assert.NotNull(exifValue);
            object value = exifValue.GetValue();

            Assert.Equal(tag.Value.DataType, exifValue.DataType);
            {
                Assert.Equal(value, tag.Value.Value);
            }
        }
    }

    [Fact]
    public void NotCoveredTags64bit()
    {
        var testTags = new Dictionary<ExifTag, (ExifDataType DataType, object Value)>
        {
            { new ExifTag<ulong>((ExifTagValue)0xdd11), (ExifDataType.Long8, ulong.MaxValue) },
            { new ExifTag<long>((ExifTagValue)0xdd12), (ExifDataType.SignedLong8, long.MaxValue) },
            //// WriteIfdTags64Bit: arrays aren't support (by our code)
            ////{ new ExifTag<ulong[]>((ExifTagValue)0xdd13), (ExifDataType.Long8, new ulong[] { 0, 1234, 56789UL, ulong.MaxValue }) },
            ////{ new ExifTag<long[]>((ExifTagValue)0xdd14), (ExifDataType.SignedLong8, new long[] { -1234, 56789L, long.MaxValue }) },
        };

        var values = new List<IExifValue>();
        foreach (KeyValuePair<ExifTag, (ExifDataType DataType, object Value)> tag in testTags)
        {
            ExifValue newExifValue = ExifValues.Create((ExifTagValue)(ushort)tag.Key, tag.Value.DataType, tag.Value.Value is Array);

            Assert.True(newExifValue.TrySetValue(tag.Value.Value));
            values.Add(newExifValue);
        }

        // act
        byte[] inputBytes = WriteIfdTags64Bit(values);
        Configuration config = Configuration.Default;
        var reader = new EntryReader(
            new MemoryStream(inputBytes),
            BitConverter.IsLittleEndian ? ByteOrder.LittleEndian : ByteOrder.BigEndian,
            config.MemoryAllocator);

        reader.ReadTags(true, 0);

        List<IExifValue> outputTags = reader.Values;

        // assert
        foreach (KeyValuePair<ExifTag, (ExifDataType DataType, object Value)> tag in testTags)
        {
            IExifValue exifValue = outputTags.Find(t => t.Tag == tag.Key);
            Assert.NotNull(exifValue);
            object value = exifValue.GetValue();

            Assert.Equal(tag.Value.DataType, exifValue.DataType);
            {
                Assert.Equal(value, tag.Value.Value);
            }
        }
    }

    [Theory]
    [InlineData(0xC5A0, new ulong[] { 5, 6 })]
    [InlineData(0x9C9A, new ulong[] { 5, 6 })]
    [InlineData(0xC5A0, new ulong[] { 0, uint.MaxValue, 7 })]
    [InlineData(0xC5A0, new ulong[] { 5 })]
    [InlineData(0xC5A0, new ulong[] { uint.MaxValue })]
    public void SaveBigTiffAsTiff_Long8ValuesThatFitInLong_AreKeptAsLong(ushort tag, ulong[] values)
    {
        using Image<L8> image = Image.Load<L8>(CreateTwoPageBigTiff(tag, values));

        using Image<L8> saved = SaveAndLoadTiff(image);

        Assert.Equal(2, saved.Frames.Count);
        Assert.Equal(values, GetLongValues(saved.Frames[0], tag));
        Assert.Equal(values.Reverse(), GetLongValues(saved.Frames[1], tag));
    }

    [Theory]
    [InlineData(new ulong[] { 5, 1UL << 40 })]
    [InlineData(new ulong[] { uint.MaxValue + 1UL })]
    public void SaveBigTiffAsTiff_Long8ValuesOver32Bits_AreLeftOut(ulong[] values)
    {
        const ushort tag = 0xC5A0;
        using Image<L8> image = Image.Load<L8>(CreateTwoPageBigTiff(tag, values));

        using Image<L8> saved = SaveAndLoadTiff(image);

        Assert.Equal(2, saved.Frames.Count);
        foreach (ImageFrame<L8> frame in saved.Frames)
        {
            Assert.DoesNotContain(frame.Metadata.ExifProfile.Values, v => (ushort)v.Tag == tag);
        }
    }

    [Fact]
    public void ToByteArray_ExifOfABigTiffFrame_KeepsTheStripOffsets()
    {
        using Image<L8> image = Image.Load<L8>(CreateTwoPageBigTiff(0xC5A0, new ulong[] { 5, 6 }));

        foreach (ImageFrame<L8> frame in image.Frames)
        {
            var offsets = (ulong[])frame.Metadata.ExifProfile.GetValueInternal(ExifTag.StripOffsets).GetValue();

            var actual = new ExifProfile(frame.Metadata.ExifProfile.ToByteArray());

            Assert.Equal(offsets.Select(v => (Number)(uint)v), actual.GetValue(ExifTag.StripOffsets).Value);
        }
    }

    [Theory]
    [InlineData(false, new ulong[] { 5 }, ExifDataType.Long)]
    [InlineData(false, new ulong[] { uint.MaxValue }, ExifDataType.Long)]
    [InlineData(false, new ulong[] { uint.MaxValue + 1UL }, ExifDataType.Long8)]
    [InlineData(true, new ulong[] { 5 }, ExifDataType.Long)]
    [InlineData(true, new ulong[] { 5, uint.MaxValue }, ExifDataType.Long)]
    [InlineData(true, new ulong[] { 5, uint.MaxValue + 1UL }, ExifDataType.Long8)]
    public void ToByteArray_Long8_WritesTheSmallestTypeThatHoldsEveryValue(bool isArray, ulong[] values, ExifDataType expectedType)
    {
        ExifValue entry = isArray ? new ExifLong8Array(ExifTagValue.StripOffsets) : new ExifLong8(ExifTagValue.StripOffsets);
        Assert.True(entry.TrySetValue(isArray ? values : values[0]));

        byte[] exif = new ExifProfile(new List<IExifValue> { entry }, Array.Empty<ExifTag>()).ToByteArray();

        // The directory starts at offset 8 with the number of entries, and its only entry follows.
        Span<byte> actual = exif.AsSpan(10, 12);
        Assert.Equal((ushort)expectedType, BinaryPrimitives.ReadUInt16LittleEndian(actual.Slice(2)));
        Assert.Equal(values.Length, BinaryPrimitives.ReadInt32LittleEndian(actual.Slice(4)));
        byte[] expected = values.SelectMany(v => expectedType == ExifDataType.Long ? BitConverter.GetBytes((uint)v) : BitConverter.GetBytes(v)).ToArray();
        int offset = expected.Length <= 4 ? 18 : BinaryPrimitives.ReadInt32LittleEndian(actual.Slice(8));
        Assert.Equal(expected, exif.AsSpan(offset, expected.Length).ToArray());
    }

    [Fact]
    public void ReadTags_ValueLargerThanIntMaxValue_IsAnInvalidTag()
    {
        // One MakerNote of 0x90000000 bytes. Only a stream longer than 2 GiB can hold it, and one buffer cannot.
        byte[] directory = new byte[8 + 20 + 8];
        BinaryPrimitives.WriteUInt64LittleEndian(directory, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(directory.AsSpan(8), (ushort)ExifTagValue.MakerNote);
        BinaryPrimitives.WriteUInt16LittleEndian(directory.AsSpan(10), (ushort)ExifDataType.Undefined);
        BinaryPrimitives.WriteUInt64LittleEndian(directory.AsSpan(12), 0x90000000);
        BinaryPrimitives.WriteUInt64LittleEndian(directory.AsSpan(20), 64);

        using LongZeroStream stream = new(directory, 3L << 30);
        EntryReader reader = new(stream, ByteOrder.LittleEndian, Configuration.Default.MemoryAllocator);

        reader.ReadTags(true, 0);
        reader.ReadBigValues();

        Assert.Contains(reader.InvalidTags, t => t == ExifTag.MakerNote);
        Assert.DoesNotContain(reader.Values, v => v.Tag == ExifTag.MakerNote);
    }

    /// <summary>
    /// A read-only stream of the given length that holds the given bytes and then zeros.
    /// </summary>
    private sealed class LongZeroStream : Stream
    {
        private readonly byte[] head;

        public LongZeroStream(byte[] head, long length)
        {
            this.head = head;
            this.Length = length;
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length { get; }

        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = (int)Math.Min(count, Math.Max(0, this.Length - this.Position));
            for (int i = 0; i < read; i++)
            {
                long position = this.Position + i;
                buffer[offset + i] = position < this.head.Length ? this.head[position] : (byte)0;
            }

            this.Position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
            => this.Position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => this.Position + offset,
                _ => this.Length + offset,
            };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static Image<L8> SaveAndLoadTiff(Image image)
    {
        using var stream = new MemoryStream();
        image.Save(stream, new TiffEncoder());
        stream.Position = 0;
        return Image.Load<L8>(stream);
    }

    private static IEnumerable<ulong> GetLongValues(ImageFrame frame, ushort tag)
    {
        IExifValue entry = frame.Metadata.ExifProfile.Values.Single(v => (ushort)v.Tag == tag);
        Assert.Equal(ExifDataType.Long, entry.DataType);
        return entry.GetValue() is uint[] array ? array.Select(v => (ulong)v) : new ulong[] { (uint)entry.GetValue() };
    }

    /// <summary>
    /// Creates a little-endian BigTIFF with two gray pages of one pixel. Each has a LONG8 entry, with the values in reverse order on the second page.
    /// </summary>
    private static byte[] CreateTwoPageBigTiff(ushort tag, ulong[] values)
    {
        const int entryCount = 10;
        const int directoryLength = 8 + (entryCount * 20) + 8;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(new byte[] { 0x49, 0x49, 43, 0, 8, 0, 0, 0 });
        writer.Write(16UL);

        for (int page = 0; page < 2; page++)
        {
            ulong[] pageValues = page == 0 ? values : values.Reverse().ToArray();
            ulong dataOffset = (ulong)stream.Position + directoryLength;
            ulong nextDirectory = dataOffset + ((ulong)values.Length * 8);

            writer.Write((ulong)entryCount);
            WriteEntry(ExifTagValue.ImageWidth, ExifDataType.Long, 1, 1);
            WriteEntry(ExifTagValue.ImageLength, ExifDataType.Long, 1, 1);
            WriteEntry(ExifTagValue.BitsPerSample, ExifDataType.Short, 1, 8);
            WriteEntry(ExifTagValue.Compression, ExifDataType.Short, 1, 1);
            WriteEntry(ExifTagValue.PhotometricInterpretation, ExifDataType.Short, 1, 1);
            WriteEntry(ExifTagValue.StripOffsets, ExifDataType.Long8, 1, 8);
            WriteEntry(ExifTagValue.SamplesPerPixel, ExifDataType.Short, 1, 1);
            WriteEntry(ExifTagValue.RowsPerStrip, ExifDataType.Long, 1, 1);
            WriteEntry(ExifTagValue.StripByteCounts, ExifDataType.Long8, 1, 1);
            WriteEntry((ExifTagValue)tag, ExifDataType.Long8, (ulong)values.Length, values.Length == 1 ? values[0] : dataOffset);
            writer.Write(page == 0 ? nextDirectory : 0UL);
            foreach (ulong value in pageValues)
            {
                writer.Write(value);
            }
        }

        return stream.ToArray();

        void WriteEntry(ExifTagValue entryTag, ExifDataType dataType, ulong count, ulong value)
        {
            writer.Write((ushort)entryTag);
            writer.Write((ushort)dataType);
            writer.Write(count);
            writer.Write(value);
        }
    }

    private static byte[] WriteIfdTags64Bit(List<IExifValue> values)
    {
        byte[] buffer = new byte[8];
        var ms = new MemoryStream();
        var writer = new TiffStreamWriter(ms);
        WriteLong8(writer, buffer, (ulong)values.Count);

        foreach (IExifValue entry in values)
        {
            writer.Write((ushort)entry.Tag);
            writer.Write((ushort)entry.DataType);
            WriteLong8(writer, buffer, ExifWriter.GetNumberOfComponents(entry));

            uint length = ExifWriter.GetLength(entry);

            Assert.True(length <= 8);

            if (length <= 8)
            {
                int sz = ExifWriter.WriteValue(entry, buffer, 0);
                DebugGuard.IsTrue(sz == length, "Incorrect number of bytes written");

                // write padded
                writer.BaseStream.Write(buffer.AsSpan(0, sz));
                int d = sz % 8;
                if (d != 0)
                {
                    writer.BaseStream.Write(new byte[d]);
                }
            }
        }

        WriteLong8(writer, buffer, 0);

        return ms.ToArray();
    }

    private static void WriteLong8(TiffStreamWriter writer, byte[] buffer, ulong value)
    {
        if (writer.IsLittleEndian)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(buffer, value);
        }
        else
        {
            BinaryPrimitives.WriteUInt64BigEndian(buffer, value);
        }

        writer.BaseStream.Write(buffer);
    }
}
