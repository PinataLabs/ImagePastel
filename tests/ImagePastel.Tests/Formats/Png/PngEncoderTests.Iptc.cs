// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata.Profiles.Iptc;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

// ReSharper disable InconsistentNaming
namespace PinataLabs.ImagePastel.Tests.Formats.Png;

public partial class PngEncoderTests
{
    private const string RawIptcKeyword = "Raw profile type iptc";

    [Fact]
    public void IptcProfile_IsKeptWithItsOrderAndEncoding()
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Keywords, "zebra");
        profile.SetValue(IptcTag.Caption, "Žluťoučký kůň 馬");
        profile.SetValue(IptcTag.Keywords, "apple");
        profile.SetValue(IptcTag.Keywords, "zebra");
        profile.SetValue(IptcTag.Credit, "Agency");
        List<IptcValue> expected = profile.DeepClone().Values.ToList();

        byte[] png = SaveWithIptc(profile);

        Assert.Equal(expected, Image.Identify(png).Metadata.IptcProfile.Values);
        using Image loaded = Image.Load(png);
        Assert.Equal(expected, loaded.Metadata.IptcProfile.Values);
        Assert.Empty(loaded.Metadata.GetPngMetadata().TextData);

        // The 1:90 Coded Character Set DataSet tells other programs that the text is UTF-8.
        Assert.Equal(new byte[] { 0x1C, 1, 90, 0, 3, 0x1B, 0x25, 0x47 }, loaded.Metadata.IptcProfile.Data.Take(8));
    }

    [Fact]
    public void IptcProfile_InAnotherEncoding_KeepsItsBytesAndIsNotDeclaredAsUtf8()
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Caption, Encoding.Latin1, "café");

        IptcProfile saved = Image.Identify(SaveWithIptc(profile)).Metadata.IptcProfile;

        Assert.Equal(new byte[] { 0x1C, 2, 120, 0, 4, (byte)'c', (byte)'a', (byte)'f', 0xE9 }, saved.Data);
    }

    // The layout that ImageMagick writes. ExifTool and ImageMagick read it.
    [Theory]
    [InlineData(1024, "tEXt")]
    [InlineData(8, "zTXt")]
    public void IptcProfile_IsWrittenAsRawProfileText(int threshold, string expectedType)
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Caption, new string('A', 40));

        (string type, byte[] data) = Assert.Single(IptcChunks(SaveWithIptc(profile, new PngEncoder { TextCompressionThreshold = threshold })));

        Assert.Equal(expectedType, type);
        string expected = "\niptc\n      45\n"
            + "1c02780028" + string.Concat(Enumerable.Repeat("41", 31)) + "\n"
            + string.Concat(Enumerable.Repeat("41", 9)) + "\n";
        Assert.Equal(expected, ReadText(type, data));
    }

    [Fact]
    public void IptcProfile_IsNotChangedBySaving()
    {
        byte[] data = [0x1C, 2, 80, 0, 1, (byte)'a', 0x1C, 1, 0, 0, 2, 0, 4, 0x1C, 2, 25, 0, 1, (byte)'b'];
        var profile = new IptcProfile(data);
        profile.SetValue(IptcTag.Caption, "added");
        byte[] original = (byte[])data.Clone();

        byte[] png = SaveWithIptc(profile);

        Assert.Equal(3, Image.Identify(png).Metadata.IptcProfile.Values.Count());
        Assert.Same(data, profile.Data);
        Assert.Equal(original, profile.Data);
        Assert.Equal(new[] { "a", "b", "added" }, profile.Values.Select(v => v.Value));
    }

    [Fact]
    public void IptcProfile_NullOrWithoutValues_WritesTheSameFileAsNoProfile()
    {
        byte[] expected = SaveWithIptc(null);

        Assert.Empty(IptcChunks(expected));
        Assert.Equal(expected, SaveWithIptc(new IptcProfile()));
        Assert.Equal(expected, SaveWithIptc(new IptcProfile([])));
        Assert.Equal(expected, SaveWithIptc(new IptcProfile([0x1C, 1, 90, 0, 3, 0x1B, 0x25, 0x47])));
    }

    [Theory]
    [InlineData(PngChunkFilter.None, false, true)]
    [InlineData(PngChunkFilter.ExcludeExifChunk, false, true)]
    [InlineData(PngChunkFilter.ExcludeTextChunks, false, false)]
    [InlineData(PngChunkFilter.ExcludeAll, false, false)]
    [InlineData(null, true, false)]
    public void IptcProfile_FollowsTheFilterForTextChunks(object filter, bool ignoreMetadata, bool isWritten)
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Byline, "author");
        var encoder = new PngEncoder { ChunkFilter = (PngChunkFilter?)filter, IgnoreMetadata = ignoreMetadata };

        Assert.Equal(isWritten, IptcChunks(SaveWithIptc(profile, encoder)).Count == 1);
    }

    [Fact]
    public void IptcProfile_FromSeveralChunks_IsWrittenOnceAndIsGoneWhenRemoved()
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Byline, "author");
        byte[] png = SaveWithIptc(profile);
        byte[] text = [.. Encoding.ASCII.GetBytes(RawIptcKeyword), 0, .. "\niptc\n       6\n1c0250000173\n"u8];
        byte[] resource = [.. "Raw profile type 8bim\0\n8bim\n      18\n3842494d040400000000000"u8, .. "61c0250000173\n"u8];
        using Image image = Image.Load(PngTestFileBuilder.InsertAfterHeader(
            png,
            PngTestFileBuilder.Chunk("tEXt", resource),
            PngTestFileBuilder.Chunk("tEXt", text)));

        byte[] saved = SaveAsPng(image);
        Assert.Single(PngTestFileBuilder.ReadChunks(saved), c => c.Type is "tEXt" or "zTXt" or "iTXt");
        Assert.Equal("s", Assert.Single(Image.Identify(saved).Metadata.IptcProfile.Values).Value);

        image.Metadata.IptcProfile = null;
        Assert.DoesNotContain(PngTestFileBuilder.ReadChunks(SaveAsPng(image)), c => c.Type is "tEXt" or "zTXt" or "iTXt");
    }

    [Theory]
    [InlineData(TestImages.Jpeg.Baseline.Iptc)]
    [InlineData(TestImages.Tiff.IptcData)]
    public void IptcProfile_FromAnotherFormat_IsKeptAndIsGoneWhenRemoved(string file)
    {
        using Image image = Image.Load(TestFile.Create(file).Bytes);
        List<IptcValue> expected = image.Metadata.IptcProfile.Values.ToList();
        Assert.NotEmpty(expected);

        Assert.Equal(expected, Image.Identify(SaveAsPng(image)).Metadata.IptcProfile.Values);

        // The TIFF decoder also sets the profile on the frame.
        image.Metadata.IptcProfile = null;
        Assert.Empty(IptcChunks(SaveAsPng(image)));
    }

    [Theory]
    [InlineData(100_000)]
    [InlineData(34_000_000)]
    public void IptcProfile_WithALargeValue_IsKept(int length)
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Caption, new string('A', length), strict: false);
        profile.SetValue(IptcTag.Keywords, "last");

        List<IptcValue> saved = Image.Identify(SaveWithIptc(profile)).Metadata.IptcProfile.Values.ToList();

        Assert.Equal(new[] { length, 4 }, saved.Select(v => v.Length));
        Assert.Equal("last", saved[1].Value);
    }

    [Fact]
    public void IptcProfile_OverTheAllocationLimit_ThrowsAsForXmp()
    {
        using var image = new Image<Rgba32>(1, 1);
        image.Metadata.IptcProfile = new IptcProfile();
        image.Metadata.IptcProfile.SetValue(IptcTag.Caption, new string('A', 1 << 20), strict: false);
        var configuration = new Configuration(new PngConfigurationModule())
        {
            MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 1 })
        };
        using Image limited = image.Clone(configuration);

        Assert.Throws<InvalidMemoryOperationException>(() => SaveAsPng(limited));
    }

    private static byte[] SaveWithIptc(IptcProfile profile, PngEncoder encoder = null)
    {
        using var image = new Image<Rgba32>(1, 1);
        image.Metadata.IptcProfile = profile;
        return SaveAsPng(image, encoder);
    }

    private static byte[] SaveAsPng(Image image, PngEncoder encoder = null)
    {
        using var stream = new MemoryStream();
        image.Save(stream, encoder ?? new PngEncoder());
        return stream.ToArray();
    }

    private static List<(string Type, byte[] Data)> IptcChunks(byte[] png)
        => PngTestFileBuilder.ReadChunks(png).Where(c => c.Data.AsSpan().StartsWith("Raw profile type iptc\0"u8)).ToList();

    private static string ReadText(string type, byte[] data)
    {
        int start = RawIptcKeyword.Length + 1;
        if (type == "tEXt")
        {
            return Encoding.Latin1.GetString(data, start, data.Length - start);
        }

        using var zlib = new ZLibStream(new MemoryStream(data, start + 1, data.Length - start - 1), CompressionMode.Decompress);
        using var reader = new StreamReader(zlib, Encoding.Latin1);
        return reader.ReadToEnd();
    }
}
