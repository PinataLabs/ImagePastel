// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using Moq;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Metadata.Profiles.Exif;

[Trait("Profile", "Exif")]
public class ExifReaderTests
{
    [Fact]
    public void Read_DataIsEmpty_ReturnsEmptyCollection()
    {
        var reader = new ExifReader(Array.Empty<byte>());

        IList<IExifValue> result = reader.ReadValues();

        Assert.Equal(0, result.Count);
    }

    [Fact]
    public void Read_DataIsMinimal_ReturnsEmptyCollection()
    {
        var reader = new ExifReader(new byte[] { 69, 120, 105, 102, 0, 0 });

        IList<IExifValue> result = reader.ReadValues();

        Assert.Equal(0, result.Count);
    }

    [Fact]
    public void Read_ComponentCountOverflowsSize_MarksTagInvalid()
    {
        // XResolution is a Rational (8 bytes); 0x20000001 components is 0x1_0000_0008 bytes, which wraps to 8 in 32 bits.
        byte[] data =
        {
            0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
            0x01, 0x00,
            0x1A, 0x01, 0x05, 0x00, 0x01, 0x00, 0x00, 0x20, 0x1A, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
            0x01, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00,
        };

        var reader = new ExifReader(data);

        IList<IExifValue> result = reader.ReadValues();

        Assert.Empty(result);
        Assert.Contains(reader.InvalidTags, t => (ushort)t == 0x011A);
    }

    // Before #444 each value was compared with every value read before it, so 262,000 entries took about 30 s.
    // The mock fails the test on any use of the list other than adding to it.
    [Fact]
    public void ReadBigValue_AddsToTheValuesWithoutReadingThem()
    {
        var values = new Mock<IList<IExifValue>>(MockBehavior.Strict);
        values.Setup(v => v.Add(It.IsAny<IExifValue>()));

        new BigValueReader(new byte[] { 6, 0 }).ReadShort(values.Object, ExifTag.Orientation);

        values.Verify(v => v.Add(It.Is<IExifValue>(e => e.Tag == ExifTag.Orientation && (ushort)e.GetValue() == 6)), Times.Once());
    }

    private sealed class BigValueReader(byte[] data) : BaseExifReader(new MemoryStream(data), null)
    {
        public void ReadShort(IList<IExifValue> values, ExifTag tag)
            => this.ReadBigValue(values, (0, ExifDataType.Short, 1, ExifValues.Create(tag)), stackalloc byte[2]);
    }
}
