// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Jp2;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.TestUtilities.ReferenceCodecs;
using Xunit;
using static PinataLabs.ImagePastel.Tests.Formats.Jpeg2000.Jp2BoxWriter;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>
/// <c>Image.Load</c> of the fixtures, which needs the codestream decoder: these tests stay red until it merges.
/// </summary>
[Trait("Format", "Jpeg2000")]
public class Jpeg2000ImageLoadTests
{
    [Theory]
    [InlineData("rgb_jp2.jp2")]
    [InlineData("gray_jp2.jp2")]
    [InlineData("rgb_default.j2k")]
    public void Load_MatchesMagick(string name)
    {
        string path = Path.Combine(Jpeg2000Fixtures.Directory, name);
        int tolerance = Jpeg2000Fixtures.Get(name).Tolerance * 257;

        using Image loaded = Image.Load(path, out IImageFormat format);
        using Image<Rgba64> actual = loaded.CloneAs<Rgba64>();
        using FileStream stream = File.OpenRead(path);
        using Image<Rgba64> expected = MagickReferenceDecoder.HighBitDepthInstance.Decode<Rgba64>(Configuration.Default, stream, TestContext.Current.CancellationToken);

        Assert.Same(Jpeg2000Format.Instance, format);
        Assert.Equal(expected.Size(), actual.Size());
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                Rgba64 e = expected[x, y];
                Rgba64 a = actual[x, y];
                Assert.True(
                    Math.Abs(e.R - a.R) <= tolerance && Math.Abs(e.G - a.G) <= tolerance && Math.Abs(e.B - a.B) <= tolerance && Math.Abs(e.A - a.A) <= tolerance,
                    $"pixel ({x}, {y}): expected {e}, actual {a}");
            }
        }
    }

    [Fact]
    public void Load_PicksEightBitPixelTypesFor8BitFiles()
    {
        using Image grey = Image.Load(Path.Combine(Jpeg2000Fixtures.Directory, "gray_jp2.jp2"));
        using Image rgb = Image.Load(Path.Combine(Jpeg2000Fixtures.Directory, "rgb_jp2.jp2"));

        Assert.IsType<Image<L8>>(grey);
        Assert.IsType<Image<Rgb24>>(rgb);
    }

    [Fact]
    public void Load_PicksSixteenBitPixelTypesForDeeperFiles()
    {
        using Image grey = Image.Load(Path.Combine(Jpeg2000Fixtures.Directory, "gray12.j2k"));

        Assert.IsType<Image<L16>>(grey);
    }

    [Theory]
    [InlineData("rgb_jp2.jp2", 3)]
    [InlineData("gray_jp2.jp2", 1)]
    [InlineData("rgb_default.j2k", 3)]
    public void Identify_ReportsTheSizeAndFormat(string name, int channels)
    {
        string path = Path.Combine(Jpeg2000Fixtures.Directory, name);
        using Image loaded = Image.Load(path);

        IImageInfo info = Image.Identify(path, out IImageFormat format);

        Assert.Same(Jpeg2000Format.Instance, format);
        Assert.Equal(loaded.Size(), info.Size());
        Assert.Equal(channels * 8, info.PixelType.BitsPerPixel);
        Assert.NotNull(info.Metadata.GetFormatMetadata(Jpeg2000Format.Instance));
    }

    [Fact]
    public void Load_ColorBoxesOfAJp2File_AreInTheMetadata()
    {
        using Image image = Image.Load(Path.Combine(Jpeg2000Fixtures.Directory, "rgb_jp2.jp2"));

        Jpeg2000ColorMetadata color = image.Metadata.GetFormatMetadata(Jpeg2000Format.Instance).ColorMetadata;

        Assert.NotNull(color);
        Assert.Equal(16u, color.ColorSpecifications[0].EnumeratedColorSpace);
    }

    [Fact]
    public void Load_IgnoreMetadata_LeavesTheColorBoxesOut()
    {
        byte[] file = Jpeg2000Fixtures.ReadBytes("rgb_jp2.jp2");
        using MemoryStream stream = new(file);

        using Image image = new Jpeg2000Decoder { IgnoreMetadata = true }.Decode(Configuration.Default, stream, TestContext.Current.CancellationToken);

        Assert.Null(image.Metadata.GetFormatMetadata(Jpeg2000Format.Instance).ColorMetadata);
    }

    [Fact]
    public void Load_DiscardLevels_HalvesTheSize()
    {
        byte[] file = Jpeg2000Fixtures.ReadBytes("rgb_default.j2k");
        using Image full = Image.Load(file);
        using MemoryStream stream = new(file);

        using Image half = new Jpeg2000Decoder { DiscardLevels = 1 }.Decode(Configuration.Default, stream, TestContext.Current.CancellationToken);

        Assert.Equal((full.Width + 1) / 2, half.Width);
        Assert.Equal((full.Height + 1) / 2, half.Height);
    }

    [Fact]
    public void Load_CodestreamInAJp2FileWithAPalette_AppliesThePalette()
    {
        byte[] codestream = Jpeg2000Fixtures.ReadBytes("gray_default.j2k");
        using Image<L8> grey = Image.Load<L8>(codestream);

        // SIZ follows SOC: Lsiz and Rsiz, then Xsiz and Ysiz.
        int width = (int)BinaryPrimitives.ReadUInt32BigEndian(codestream.AsSpan(8));
        int height = (int)BinaryPrimitives.ReadUInt32BigEndian(codestream.AsSpan(12));
        long[][] entries = new long[256][];
        for (int i = 0; i < 256; i++)
        {
            entries[i] = [i, 255 - i, i / 2];
        }

        byte[] file = Concat(
            Signature(),
            FileType(),
            Header(
                ImageHeader(width, height, 1),
                EnumeratedColor(16),
                Palette([8, 8, 8], [false, false, false], entries),
                ComponentMap((0, 1, 0), (0, 1, 1), (0, 1, 2))),
            Codestream(codestream));

        Assert.NotNull(Jp2FileReader.Read(file).ColorMetadata.Palette);

        using Image<Rgb24> image = Image.Load<Rgb24>(file);

        Assert.Equal(grey.Size(), image.Size());
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int g = grey[x, y].PackedValue;
                Assert.Equal(new Rgb24((byte)g, (byte)(255 - g), (byte)(g / 2)), image[x, y]);
            }
        }
    }

    [Fact]
    public void Load_SubsampledPastMaxSamples_ThrowsBeforeAllocatingTheImage()
    {
        // XRsiz 255 makes the 47 rows of 61 samples a 15555 x 47 image once upsampled: 731085 samples.
        byte[] codestream = Jpeg2000Fixtures.ReadBytes("gray_default.j2k");
        Assert.Equal(1, codestream[43]);
        codestream[43] = 0xFF;
        BinaryPrimitives.WriteUInt32BigEndian(codestream.AsSpan(8), 61 * 255);
        Jpeg2000Decoder decoder = new() { MaxSamples = 100_000 };
        using MemoryStream stream = new(codestream);

        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidMemoryOperationException>(() => decoder.Decode(Configuration.Default, stream, TestContext.Current.CancellationToken));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1 << 20);
    }
}
