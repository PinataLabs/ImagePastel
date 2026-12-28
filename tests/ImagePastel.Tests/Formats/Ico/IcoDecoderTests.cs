// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using ImageMagick;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Ico;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Formats.Tga;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Ico;

[Trait("Format", "Ico")]
public class IcoDecoderTests
{
    private const uint Red = 0xFFFF0000;

    private static readonly Rgba32 Transparent = new(0, 0, 0, 0);

    public static TheoryData<string> TgaFiles => new()
    {
        TestImages.Tga.Bit24BottomLeft,
        TestImages.Tga.Bit32TopLeft,
        TestImages.Tga.Bit16BottomLeft,
        TestImages.Tga.Gray8BitTopLeft,
        TestImages.Tga.Bit24PalBottomLeft,
    };

    [Theory]
    [InlineData(1, 32, 32)]
    [InlineData(1, 17, 5)]
    [InlineData(4, 16, 16)]
    [InlineData(4, 33, 7)]
    [InlineData(8, 48, 48)]
    [InlineData(8, 13, 9)]
    [InlineData(24, 32, 32)]
    [InlineData(24, 41, 6)]
    [InlineData(32, 32, 32)]
    [InlineData(32, 9, 40)]
    public void Load_BmpEntry_MatchesMagick(int bitsPerPixel, int width, int height)
    {
        byte[] file = new IconBuilder().Add(width, height, Gradient(width, height, bitsPerPixel), 1, bitsPerPixel).Build();

        AssertMatchesMagick(file);
    }

    /// <summary>
    /// Magick.NET 15.0.0 rejects 16 bit icons ("insufficient image data"). Windows loads this 16x16 file with
    /// these pixels.
    /// </summary>
    [Theory]
    [InlineData(16, 16)]
    [InlineData(35, 3)]
    public void Load_16BitEntry_Reads555ColorsAndMask(int width, int height)
    {
        byte[] file = new IconBuilder().Add(width, height, Gradient(width, height, 16), 1, 16).Build();

        using Image<Rgba32> image = Load(file);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int value = GradientValue(x, y);
                Rgba32 actual = image[x, y];
                if (IsGradientMasked(x, y))
                {
                    Assert.Equal(Transparent, actual);
                    continue;
                }

                Assert.Equal(255, actual.A);
                Assert.InRange(actual.R - (((value >> 10) & 31) * 255 / 31), -1, 1);
                Assert.InRange(actual.G - (((value >> 5) & 31) * 255 / 31), -1, 1);
                Assert.InRange(actual.B - ((value & 31) * 255 / 31), -1, 1);
            }
        }
    }

    [Fact]
    public void Load_IconWrittenByMagick_MatchesMagick()
    {
        using var source = new MagickImage(MagickColors.Transparent, 48, 32);
        source.Settings.FillColor = MagickColors.Orange;
        source.Draw(new ImageMagick.Drawing.DrawableCircle(20, 16, 30, 16));

        AssertMatchesMagick(source.ToByteArray(MagickFormat.Ico));
    }

    [Fact]
    public void Load_PngEntry_KeepsPixels()
    {
        using var expected = new Image<Rgba32>(256, 256, new Rgba32(10, 200, 30, 90));
        expected[3, 200] = new Rgba32(255, 0, 0, 255);
        byte[] file = new IconBuilder().Add(0, 0, Png(expected)).Build();

        using Image<Rgba32> image = Load(file);

        AssertSamePixels(expected, image);
        Assert.Equal(IconEntryEncoding.Png, image.Metadata.GetIcoMetadata().Encoding);
    }

    [Fact]
    public void Load_PngEntryWithoutEndChunk_DoesNotReadTheNextEntry()
    {
        using var expected = new Image<Rgba32>(20, 20, new Rgba32(10, 200, 30, 90));
        using var other = new Image<Rgba32>(9, 9);
        byte[] png = Png(expected);
        byte[] file = new IconBuilder().Add(20, 20, png.AsSpan(0, png.Length - 12).ToArray()).Add(9, 9, Png(other)).Build();

        using Image<Rgba32> image = Load(file);
        using IconFile iconFile = IconFile.Load(new MemoryStream(file));

        AssertSamePixels(expected, image);
        AssertSamePixels(expected, (Image<Rgba32>)iconFile.Entries[0].Image);
        Assert.Equal(new Size(20, 20), Image.Identify(file).Size());
    }

    [Fact]
    public void Load_LargestEntryIsNotFirst_ReturnsLargest()
    {
        byte[] file = new IconBuilder()
            .Add(16, 16, Solid(16, 16, Red))
            .Add(48, 48, Solid(48, 48, 0xFF00FF00))
            .Add(32, 32, Solid(32, 32, Red))
            .Build();

        using Image<Rgba32> image = Load(file);

        Assert.Equal(new Size(48, 48), image.Size());
        Assert.Equal(new Rgba32(0, 255, 0, 255), image[5, 5]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Load_EntriesOfOneSize_ReturnsHighestColorDepth(bool deepestFirst)
    {
        byte[] deep = Solid(16, 16, Red);
        byte[] shallow = Gradient(16, 16, 8);
        var builder = new IconBuilder();
        if (deepestFirst)
        {
            builder.Add(16, 16, deep).Add(16, 16, shallow, 1, 8);
        }
        else
        {
            builder.Add(16, 16, shallow, 1, 8).Add(16, 16, deep);
        }

        using Image<Rgba32> image = Load(builder.Build());

        Assert.Equal(new Rgba32(255, 0, 0, 255), image[7, 7]);
    }

    [Fact]
    public void Load_DirectorySizeIsWrong_TrustsImageHeader()
    {
        // The first entry claims to be 256x256, but is the smaller one.
        byte[] file = new IconBuilder()
            .Add(0, 0, Solid(16, 16, Red))
            .Add(8, 8, Solid(32, 24, 0xFF0000FF))
            .Build();

        using Image<Rgba32> image = Load(file);

        Assert.Equal(new Size(32, 24), image.Size());
        Assert.Equal(new Rgba32(0, 0, 255, 255), image[0, 0]);
    }

    [Fact]
    public void Load_32BitWithAlpha_IgnoresMask()
    {
        byte[] data = IconBuilder.Bmp(8, 8, 32, (x, _) => x == 0 ? 0x80FF0000 : 0x00112233, (_, _) => true);

        using Image<Rgba32> image = Load(new IconBuilder().Add(8, 8, data).Build());

        Assert.Equal(new Rgba32(255, 0, 0, 128), image[0, 3]);
        Assert.Equal(0, image[1, 3].A);
    }

    [Fact]
    public void Load_32BitWithAlphaAndNoMask_IsRead()
    {
        byte[] data = IconBuilder.Bmp(8, 8, 32, (_, _) => Red, null);

        using Image<Rgba32> image = Load(new IconBuilder().Add(8, 8, data).Build());

        Assert.Equal(new Rgba32(255, 0, 0, 255), image[7, 7]);
    }

    [Theory]
    [InlineData(40, false)]
    [InlineData(124, false)]
    [InlineData(124, true)]
    public void Load_32BitWithoutAlpha_IsOpaqueWithMask(int headerSize, bool useBitFields)
    {
        uint[] bitFields = useBitFields ? new[] { 0xFF0000U, 0xFF00U, 0xFFU, 0xFF000000U } : null;
        byte[] data = IconBuilder.Bmp(8, 8, 32, (_, _) => 0x00FF0000, (x, y) => x == 2 && y == 1, headerSize: headerSize, bitFields: bitFields);

        using Image<Rgba32> image = Load(new IconBuilder().Add(8, 8, data).Build());

        Assert.Equal(new Rgba32(255, 0, 0, 255), image[0, 0]);
        Assert.Equal(new Rgba32(255, 0, 0, 255), image[2, 6]);
        Assert.Equal(Transparent, image[2, 1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_Version5Header_UsesAlpha(bool useBitFields)
    {
        uint[] bitFields = useBitFields ? new[] { 0xFF0000U, 0xFF00U, 0xFFU, 0xFF000000U } : null;
        byte[] data = IconBuilder.Bmp(8, 8, 32, (_, _) => 0x40FF0000, (_, _) => true, headerSize: 124, bitFields: bitFields);

        using Image<Rgba32> image = Load(new IconBuilder().Add(8, 8, data).Build());

        Assert.Equal(new Rgba32(255, 0, 0, 64), image[4, 4]);
    }

    [Fact]
    public void Load_16BitWithBitFields_ReadsMasksAfterHeader()
    {
        byte[] data = IconBuilder.Bmp(8, 8, 16, (_, _) => 0x07E0, (x, _) => x == 7, bitFields: new[] { 0xF800U, 0x07E0U, 0x001FU });

        using Image<Rgba32> image = Load(new IconBuilder().Add(8, 8, data, 1, 16).Build());

        Assert.Equal(new Rgba32(0, 255, 0, 255), image[0, 0]);
        Assert.Equal(Transparent, image[7, 0]);
    }

    [Fact]
    public void Load_TopDownEntry_KeepsRowOrderOfImageAndMask()
    {
        byte[] data = IconBuilder.Bmp(8, 8, 24, (_, y) => y == 0 ? 0xFF0000U : 0xFFU, (_, y) => y == 1, topDown: true);

        using Image<Rgba32> image = Load(new IconBuilder().Add(8, 8, data, 1, 24).Build());

        Assert.Equal(new Rgba32(255, 0, 0, 255), image[0, 0]);
        Assert.Equal(Transparent, image[0, 1]);
        Assert.Equal(new Rgba32(0, 0, 255, 255), image[0, 7]);
    }

    [Fact]
    public void Load_ShortPalette_ReadsPixelsAfterIt()
    {
        byte[] data = IconBuilder.Bmp(8, 8, 8, (x, _) => (uint)(x % 3), (_, _) => false, new[] { 0xFF0000U, 0x00FF00U, 0x0000FFU }, 3);

        using Image<Rgba32> image = Load(new IconBuilder().Add(8, 8, data, 1, 8).Build());

        Assert.Equal(new Rgba32(255, 0, 0, 255), image[0, 0]);
        Assert.Equal(new Rgba32(0, 255, 0, 255), image[1, 0]);
        Assert.Equal(new Rgba32(0, 0, 255, 255), image[2, 7]);
    }

    [Fact]
    public void Load_PixelThatInvertsScreen_IsTransparent()
    {
        byte[] data = IconBuilder.Bmp(8, 8, 1, (_, _) => 1, (x, _) => x == 0, new[] { 0U, 0xFFFFFFU });

        using Image<Rgba32> image = Load(new IconBuilder().Add(8, 8, data, 1, 1).Build());

        Assert.Equal(Transparent, image[0, 0]);
        Assert.Equal(new Rgba32(255, 255, 255, 255), image[1, 0]);
    }

    [Fact]
    public void Load_Cursor_ReadsHotspot()
    {
        byte[] file = Cursor(5, 9);

        using var image = Image.Load<Rgba32>(file, out IImageFormat format);

        Assert.Same(CurFormat.Instance, format);
        Assert.Equal(new Point(5, 9), image.Metadata.GetCurMetadata().Hotspot);
        Assert.Equal(new Point(5, 9), Image.Identify(file).Metadata.GetCurMetadata().Hotspot);
        Assert.Equal(new Point(5, 9), image.Clone().Metadata.GetCurMetadata().Hotspot);
    }

    [Fact]
    public void Load_Cursor_HotspotMatchesWindows()
    {
        Assert.SkipUnless(RuntimeInformation.IsOSPlatform(OSPlatform.Windows), "Needs the Windows cursor loader.");

        byte[] file = Cursor(5, 9);
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, file);
            IntPtr cursor = LoadImage(IntPtr.Zero, path, 2, 0, 0, 0x10);
            Assert.NotEqual(IntPtr.Zero, cursor);
            try
            {
                Assert.True(GetIconInfo(cursor, out IconInfo info));
                DeleteObject(info.Mask);
                DeleteObject(info.Color);

                Assert.Equal(new Point(info.HotspotX, info.HotspotY), Image.Identify(file).Metadata.GetCurMetadata().Hotspot);
            }
            finally
            {
                DestroyCursor(cursor);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    public void Identify_BmpEntry_GivesSizeWithoutMask(int bitsPerPixel)
    {
        byte[] file = new IconBuilder().Add(20, 12, Gradient(20, 12, bitsPerPixel)).Build();

        IImageInfo info = Image.Identify(file, out IImageFormat format);

        Assert.Same(IcoFormat.Instance, format);
        Assert.Equal(new Size(20, 12), info.Size());
        Assert.Equal(bitsPerPixel, info.PixelType.BitsPerPixel);
        Assert.Equal(IconEntryEncoding.Bmp, info.Metadata.GetIcoMetadata().Encoding);
    }

    [Fact]
    public void Load_StreamDoesNotStartAtZero_CountsOffsetsFromStart()
    {
        byte[] file = new IconBuilder().Add(16, 16, Solid(16, 16, Red)).Build();
        using var stream = new MemoryStream(new byte[7].Concat(file).ToArray()) { Position = 7 };

        using var image = Image.Load<Rgba32>(stream);

        Assert.Equal(new Rgba32(255, 0, 0, 255), image[8, 8]);
    }

    [Theory]
    [InlineData("data past the end")]
    [InlineData("offset past the end")]
    [InlineData("entry shorter than its pixels")]
    [InlineData("no mask")]
    [InlineData("palette too large")]
    public void Load_LargestEntryIsDamaged_Throws(string damage)
    {
        byte[] large = Gradient(32, 32, 8);
        if (damage == "no mask")
        {
            large = large.AsSpan(0, large.Length - (32 * 4)).ToArray();
        }
        else if (damage == "palette too large")
        {
            BinaryPrimitives.WriteInt32LittleEndian(large.AsSpan(32), -1);
        }

        byte[] file = new IconBuilder().Add(32, 32, large, 1, 8).Add(16, 16, Solid(16, 16, Red)).Build();
        Span<byte> record = file.AsSpan(IconBuilder.DirectoryRecordOffset);
        switch (damage)
        {
            case "data past the end":
                BinaryPrimitives.WriteUInt32LittleEndian(record.Slice(8), uint.MaxValue);
                break;
            case "offset past the end":
                BinaryPrimitives.WriteUInt32LittleEndian(record.Slice(12), uint.MaxValue);
                break;
            case "entry shorter than its pixels":
                BinaryPrimitives.WriteUInt32LittleEndian(record.Slice(8), 1200);
                break;
        }

        Assert.Throws<InvalidImageContentException>(() => Load(file));
    }

    [Fact]
    public void Load_MissingEntries_Throws()
    {
        byte[] file = new IconBuilder().Add(16, 16, Solid(16, 16, Red)).Build();
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(4), ushort.MaxValue);

        using var stream = new MemoryStream(file);
        Assert.Throws<InvalidImageContentException>(() => new IcoDecoder().Decode<Rgba32>(Configuration.Default, stream, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Load_HugeBitmapSize_ThrowsBeforeAllocating()
    {
        byte[] data = Solid(16, 16, Red);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), int.MaxValue);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), int.MinValue);

        Assert.Throws<InvalidImageContentException>(() => Load(new IconBuilder().Add(16, 16, data).Build()));
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(32, false)]
    [InlineData(32, true)]
    public void Load_TruncatedOrChangedFile_ThrowsOnlyImageExceptions(int bitsPerPixel, bool png)
    {
        byte[] data = Gradient(8, 8, bitsPerPixel);
        if (png)
        {
            using var image = new Image<Rgba32>(8, 8, new Rgba32(1, 2, 3, 4));
            data = Png(image);
        }

        byte[] file = new IconBuilder().Add(8, 8, data, 1, bitsPerPixel).Build();
        for (int length = 0; length < file.Length; length++)
        {
            AssertDecodesOrFailsCleanly(file.AsSpan(0, length).ToArray());
        }

        // The directory and the header of the image.
        for (int i = 0; i < Math.Min(file.Length, 22 + 60); i++)
        {
            foreach (byte value in new byte[] { 0, 1, 0x7F, 0x80, 0xFF })
            {
                byte[] changed = (byte[])file.Clone();
                changed[i] = value;
                AssertDecodesOrFailsCleanly(changed);
            }
        }
    }

    [Theory]
    [MemberData(nameof(TgaFiles))]
    public void DetectFormat_TgaFile_IsStillTga(string file)
        => Assert.Same(TgaFormat.Instance, Image.DetectFormat(TestFile.Create(file).Bytes));

    [Theory]
    [InlineData(0, 1)] // The reserved field is not zero.
    [InlineData(2, 3)] // The file type is unknown.
    [InlineData(4, 0)] // There are no entries.
    [InlineData(18, 21)] // The first entry lies inside the directory.
    public void DetectFormat_InvalidHeader_IsNotAnIcon(int position, byte value)
    {
        byte[] file = new IconBuilder().Add(16, 16, Solid(16, 16, Red)).Build();
        Assert.Same(IcoFormat.Instance, new IcoImageFormatDetector().DetectFormat(file));

        file[position] = value;

        Assert.Null(new IcoImageFormatDetector().DetectFormat(file));
        Assert.Null(new IcoImageFormatDetector().DetectFormat(file.AsSpan(0, 21)));
    }

    private static byte[] Cursor(int x, int y) => new IconBuilder(2).Add(32, 32, Solid(32, 32, Red), x, y).Build();

    private static byte[] Solid(int width, int height, uint bgra) => IconBuilder.Bmp(width, height, 32, (_, _) => bgra, (_, _) => false);

    /// <summary>
    /// Creates an entry with many colors and a mask with a pattern that is not symmetric.
    /// </summary>
    private static byte[] Gradient(int width, int height, int bitsPerPixel)
    {
        uint[] palette = bitsPerPixel > 8
            ? null
            : Enumerable.Range(0, 1 << bitsPerPixel).Select(i => (uint)((i * 0x3B1D07) + 0x204060) & 0xFFFFFF).ToArray();

        uint limit = bitsPerPixel == 32 ? uint.MaxValue : (1U << bitsPerPixel) - 1;
        return IconBuilder.Bmp(
            width,
            height,
            bitsPerPixel,
            (x, y) => (uint)GradientValue(x, y) & limit,
            (x, y) => bitsPerPixel != 32 && IsGradientMasked(x, y),
            palette);
    }

    private static int GradientValue(int x, int y) => (x * 0x07050301) + (y * 0x110D0B09);

    private static bool IsGradientMasked(int x, int y) => ((x * 3) + y) % 7 == 0;

    private static byte[] Png(Image<Rgba32> image)
    {
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder { ColorType = PngColorType.RgbWithAlpha, TransparentColorMode = PngTransparentColorMode.Preserve });
        return stream.ToArray();
    }

    private static Image<Rgba32> Load(byte[] file) => Image.Load<Rgba32>(file);

    private static void AssertDecodesOrFailsCleanly(byte[] file)
    {
        // The decoder is called directly, because the detector rejects some of these files.
        try
        {
            using var stream = new MemoryStream(file);
            using Image<Rgba32> image = new IcoDecoder().Decode<Rgba32>(Configuration.Default, stream, default);
        }
        catch (Exception ex) when (ex is ImageFormatException or NotSupportedException)
        {
        }
    }

    private static void AssertMatchesMagick(byte[] file)
    {
        using Image<Rgba32> actual = Load(file);
        using var reference = new MagickImage(file, MagickFormat.Ico);
        Assert.Equal(new Size((int)reference.Width, (int)reference.Height), actual.Size());

        using IPixelCollection<ushort> pixels = reference.GetPixels();
        using var expected = Image.LoadPixelData<Rgba32>(pixels.ToByteArray(PixelMapping.RGBA), actual.Width, actual.Height);
        AssertSamePixels(expected, actual);
    }

    private static void AssertSamePixels(Image<Rgba32> expected, Image<Rgba32> actual)
    {
        Assert.Equal(expected.Size(), actual.Size());
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                // The color of a fully transparent pixel cannot be seen, and decoders differ in it.
                Rgba32 e = expected[x, y];
                Rgba32 a = actual[x, y];
                Assert.True(e == a || (e.A == 0 && a.A == 0), $"Pixel {x},{y}: expected {e}, got {a}.");
            }
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadImageW")]
    private static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyCursor(IntPtr cursor);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public int HotspotX;
        public int HotspotY;
        public IntPtr Mask;
        public IntPtr Color;
    }
}
