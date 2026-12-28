// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Memory;
using Xunit;
using Box = PinataLabs.ImagePastel.Tests.Formats.Cr3.Cr3TestFile.Box;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

/// <summary>
/// Each test breaks one thing in the small file that <see cref="Cr3TestFile"/> builds.
/// </summary>
[Trait("Format", "Cr3")]
public class Cr3BrokenFileTests
{
    private const long MaxPhotosites = 1L << 28;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public void Identify_UnbrokenFile_GivesTheActiveArea()
    {
        IImageInfo info = Identify(Cr3TestFile.Create().ToArray());

        Assert.Equal((Cr3TestFile.ActiveWidth, Cr3TestFile.ActiveHeight), (info.Width, info.Height));
    }

    [Fact]
    public void Identify_BoxLongerThanItsParent_Throws()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        Box box = file.Canon.Child("THMB");
        box.StatedSize = (uint)(8 + box.Fields.Length + 1);

        AssertInvalid(file);
    }

    [Theory]
    [InlineData(2u)]
    [InlineData(7u)]
    public void Identify_BoxShorterThanItsHeader_Throws(uint size)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Canon.Child("free").StatedSize = size;

        AssertInvalid(file);
    }

    [Theory]
    [InlineData(ulong.MaxValue)]
    [InlineData(1UL << 63)]
    [InlineData(long.MaxValue)]
    [InlineData(15UL)]
    public void Identify_LargeSizeThatDoesNotFit_Throws(ulong size)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Top.Last().StatedLargeSize = size;

        AssertInvalid(file);
    }

    [Fact]
    public void Identify_LargeSizeThatFits_Reads()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        Box mediaData = file.Top.Last();
        mediaData.StatedLargeSize = (ulong)(16 + mediaData.Fields.Length);

        Assert.Equal(Cr3TestFile.ActiveWidth, Identify(file.ToArray()).Width);
    }

    [Fact]
    public void Identify_TopLevelSizeZero_RunsToTheEndOfTheFile()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Top.Last().StatedSize = 0;

        Assert.Equal(Cr3TestFile.ActiveWidth, Identify(file.ToArray()).Width);
    }

    [Fact]
    public void Identify_NestedSizeZero_Throws()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Canon.Child("THMB").StatedSize = 0;

        AssertInvalid(file);
    }

    [Fact]
    public void Identify_TooManyBoxes_Throws()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Top.AddRange(Enumerable.Range(0, Cr3BoxReader.MaxBoxCount).Select(_ => new Box("free", Array.Empty<byte>())));

        AssertInvalid(file);
    }

    [Fact]
    public void ReadChildren_DeeperThanTheLimit_Throws()
    {
        var box = new Box("moov", Array.Empty<byte>());
        for (int i = 0; i < Cr3BoxReader.MaxDepth; i++)
        {
            box = new Box("moov", Array.Empty<byte>(), box);
        }

        using var stream = new MemoryStream();
        box.WriteTo(stream);
        var reader = new Cr3BoxReader(stream, CancellationToken);
        Cr3Box parent = reader.File;
        for (int i = 0; i < Cr3BoxReader.MaxDepth; i++)
        {
            parent = Assert.Single(reader.ReadChildren(parent));
        }

        Assert.Throws<InvalidImageContentException>(() => reader.ReadChildren(parent));
    }

    [Theory]
    [InlineData("moov")]
    [InlineData("ftyp")]
    public void Identify_WithoutTopLevelBox_Throws(string type)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Top.RemoveAll(b => b.Type == type);

        AssertInvalid(file);
    }

    [Theory]
    [InlineData("CNCV")]
    [InlineData("CMT3")]
    public void Identify_WithoutCanonBox_Throws(string type)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Canon.Boxes.RemoveAll(b => b.Type == type);

        AssertInvalid(file);
    }

    [Theory]
    [InlineData("CMT1")]
    [InlineData("CMT3")]
    [InlineData("CNCV")]
    public void Identify_CanonBoxTwice_Throws(string type)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Canon.Boxes.Add(file.Canon.Child(type));

        AssertInvalid(file);
    }

    [Fact]
    public void Identify_XmpBoxTwice_Throws()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Top.Insert(4, file.Top[3]);

        AssertInvalid(file);
    }

    [Fact]
    public void Identify_UuidBoxTooShortForItsUuid_Throws()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Top.Add(new Box("uuid", new byte[15]));

        AssertInvalid(file);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Identify_WithoutImageTrack_Throws(int track)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Movie.Boxes.Remove(track == 1 ? file.PictureTrack : file.RawTrack);

        AssertInvalid(file);
    }

    [Fact]
    public void Identify_RawTrackThatIsNotTheFullImage_Throws()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        Cr3TestFile.Table(file.RawTrack, "stsd").Child("CRAW").Child("CDI1").Child("IAD1").Fields = Cr3TestFile.Iad1(1);

        AssertInvalid(file);
    }

    [Theory]
    [InlineData(0UL, 0u)]
    [InlineData(0UL, uint.MaxValue)]
    [InlineData(1_000_000UL, 1u)]
    [InlineData(ulong.MaxValue, 8u)]
    [InlineData(ulong.MaxValue - 3, 8u)]
    public void Identify_SampleOutsideTheFile_Throws(ulong offset, uint length)
    {
        foreach (int track in new[] { 0, 1, 2 })
        {
            Cr3TestFile file = Cr3TestFile.Create();
            Cr3TestFile.SetSample(file.Movie.Children("trak").ElementAt(track), offset, length);

            AssertInvalid(file);
        }
    }

    [Theory]
    [InlineData("stsz", 8, 2u)]
    [InlineData("stsz", 8, 0u)]
    [InlineData("co64", 4, 2u)]
    public void Identify_TrackWithoutExactlyOneSample_Throws(string table, int position, uint count)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        BinaryPrimitives.WriteUInt32BigEndian(Cr3TestFile.Table(file.RawTrack, table).Fields.AsSpan(position), count);

        AssertInvalid(file);
    }

    [Theory]
    [InlineData(16384, 16385)]
    [InlineData(65536, 65536)]
    [InlineData(-1, -1)]
    public void Identify_MoreThanTwoToThe28Photosites_Throws(int width, int height)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.RawHeader.Fields = Cr3TestFile.Cmp1(width, height, 8, 8);

        Assert.Throws<InvalidMemoryOperationException>(() => Identify(file.ToArray()));
    }

    [Fact]
    public void Identify_ExactlyTwoToThe28Photosites_Reads()
    {
        Cr3TestFile file = Cr3TestFile.Create(16384, (int)(MaxPhotosites / 16384));

        Assert.Equal(Cr3TestFile.ActiveWidth, Identify(file.ToArray()).Width);
    }

    [Theory]
    [InlineData(0, 48, 64, 48, 14, 4, 0)]
    [InlineData(64, 0, 64, 48, 14, 4, 0)]
    [InlineData(64, 48, 0, 48, 14, 4, 0)]
    [InlineData(64, 48, 65, 48, 14, 4, 0)]
    [InlineData(64, 48, 64, 0, 14, 4, 0)]
    [InlineData(64, 48, 64, 49, 14, 4, 0)]
    [InlineData(64, 48, 64, 48, 0, 4, 0)]
    [InlineData(64, 48, 64, 48, 17, 4, 0)]
    [InlineData(64, 48, 64, 48, 14, 3, 0)]
    [InlineData(64, 48, 64, 48, 14, 4, 4)]
    public void Identify_BadRawHeader_Throws(int width, int height, int tileWidth, int tileHeight, int bits, int planes, int layout)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.RawHeader.Fields = Cr3TestFile.Cmp1(width, height, tileWidth, tileHeight, bits, planes, layout);

        AssertInvalid(file);
    }

    [Theory]
    [InlineData("CMP1", 26)]
    [InlineData("CDI1", 3)]
    public void Identify_ImageBoxTooShort_Throws(string type, int length)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        Box box = Cr3TestFile.Table(file.RawTrack, "stsd").Child("CRAW").Child(type);
        box.Fields = box.Fields.Take(length).ToArray();
        box.Boxes.Clear();

        AssertInvalid(file);
    }

    [Fact]
    public void Identify_SensorInfoOfAnotherSize_Throws()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Canon.Child("CMT3").Fields = Cr3TestFile.MakerNoteBlock(Cr3TestFile.SensorWidth + 2, Cr3TestFile.SensorHeight);

        AssertInvalid(file);
    }

    [Theory]
    [InlineData("big-endian byte order", 0, 0x4D4Du)]
    [InlineData("not the TIFF number", 2, 43u)]
    [InlineData("directory inside the header", 4, 7u)]
    [InlineData("directory past the end", 4, 51u)]
    [InlineData("directory offset overflows", 4, uint.MaxValue)]
    [InlineData("no SensorInfo tag", 10, 0x00E1u)]
    [InlineData("too few values", 14, 8u)]
    [InlineData("value count past the end", 14, uint.MaxValue)]
    [InlineData("values end one byte past the block", 18, 27u)]
    [InlineData("value offset overflows", 18, uint.MaxValue)]
    public void Identify_BrokenMakerNoteBlock_Throws(string fault, int position, uint value)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        byte[] block = file.Canon.Child("CMT3").Fields;
        int size = position is 0 or 2 or 10 ? 2 : 4;
        for (int i = 0; i < size; i++)
        {
            block[position + i] = (byte)(value >> (8 * i));
        }

        Exception exception = Record.Exception(() => Identify(file.ToArray()));
        Assert.True(exception is InvalidImageContentException, $"{fault}: {exception}");
    }

    [Fact]
    public void Identify_MakerNoteBlockOverOneMebibyte_Throws()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        Box box = file.Canon.Child("CMT3");
        byte[] block = new byte[(1 << 20) + 1];
        box.Fields.CopyTo(block, 0);
        box.Fields = block;

        AssertInvalid(file);
    }

    [Fact]
    public void Identify_CanonRawMovie_ThrowsNotSupported()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Canon.Child("CNCV").Fields = "CanonCRM0001"u8.ToArray();

        Assert.Throws<NotSupportedException>(() => Identify(file.ToArray()));
    }

    // The CNCV value of a burst roll is the one the canon_cr3 readme gives. A roll holds many frames per track.
    [Fact]
    public void Identify_RawBurstRoll_ThrowsNotSupported()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Canon.Child("CNCV").Fields = "CanonCR3_001/01.09.00/01.00.00"u8.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(Cr3TestFile.Table(file.RawTrack, "stsz").Fields.AsSpan(8), 36);

        Assert.Throws<NotSupportedException>(() => Identify(file.ToArray()));
    }

    [Fact]
    public void Identify_FrameExtractedFromARawBurst_ThrowsNotSupported()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.RawHeader.Fields = Cr3TestFile.Cmp1(Cr3TestFile.SensorWidth, Cr3TestFile.SensorHeight, Cr3TestFile.SensorWidth, Cr3TestFile.SensorHeight, encodingType: 3);

        Assert.Throws<NotSupportedException>(() => Identify(file.ToArray()));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    public void Identify_UnknownEncodingType_Throws(int encodingType)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.RawHeader.Fields = Cr3TestFile.Cmp1(Cr3TestFile.SensorWidth, Cr3TestFile.SensorHeight, Cr3TestFile.SensorWidth, Cr3TestFile.SensorHeight, encodingType: encodingType);

        AssertInvalid(file);
    }

    [Fact]
    public void Identify_CutShortAnywhere_Throws()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        ulong lastBytes = (ulong)file.ToArray().Length - Cr3TestFile.SampleLength;

        foreach (Box track in new[] { file.PictureTrack, file.RawTrack })
        {
            Cr3TestFile.SetSample(track, lastBytes, Cr3TestFile.SampleLength);
        }

        byte[] bytes = file.ToArray();
        Assert.Equal(Cr3TestFile.ActiveWidth, Identify(bytes).Width);

        for (int length = 0; length < bytes.Length; length++)
        {
            byte[] cut = bytes.AsSpan(0, length).ToArray();
            Exception exception = Record.Exception(() => Identify(cut));
            Assert.True(exception is InvalidImageContentException, $"Length {length}: {exception}");
        }
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0x01)]
    [InlineData(0x80)]
    [InlineData(0xFF)]
    public void Identify_AnyByteChanged_ReadsOrThrowsAnAllowedException(byte value)
    {
        byte[] bytes = Cr3TestFile.Create().ToArray();

        for (int i = 0; i < bytes.Length; i++)
        {
            byte[] changed = (byte[])bytes.Clone();
            changed[i] = value;

            Exception exception = Record.Exception(() => Identify(changed));
            Assert.True(exception is null or InvalidImageContentException or InvalidMemoryOperationException, $"Byte {i}: {exception}");
        }
    }

    [Fact]
    public void Identify_Canceled_Throws()
    {
        using var stream = new MemoryStream(Cr3TestFile.Create().ToArray());
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(
            () => new Cr3Decoder().Identify(Configuration.Default, stream, source.Token));
    }

    private static IImageInfo Identify(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return new Cr3Decoder().Identify(Configuration.Default, stream, CancellationToken);
    }

    private static void AssertInvalid(Cr3TestFile file)
        => Assert.Throws<InvalidImageContentException>(() => Identify(file.ToArray()));
}
