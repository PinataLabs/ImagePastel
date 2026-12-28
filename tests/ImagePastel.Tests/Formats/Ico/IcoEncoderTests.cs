// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ImageMagick;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Ico;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Ico;

[Trait("Format", "Ico")]
public class IcoEncoderTests
{
    public static TheoryData<int, int, IconEntryEncoding?, IconEntryEncoding> Entries => new()
    {
        { 1, 1, null, IconEntryEncoding.Bmp },
        { 16, 16, null, IconEntryEncoding.Bmp },
        { 33, 7, null, IconEntryEncoding.Bmp },
        { 256, 255, null, IconEntryEncoding.Bmp },
        { 256, 256, null, IconEntryEncoding.Png },
        { 256, 256, IconEntryEncoding.Bmp, IconEntryEncoding.Bmp },
        { 33, 7, IconEntryEncoding.Png, IconEntryEncoding.Png },
    };

    [Theory]
    [MemberData(nameof(Entries))]
    public void SaveAsIco_KeepsPixelsAndStoredForm(int width, int height, IconEntryEncoding? option, IconEntryEncoding expected)
    {
        using Image<Rgba32> image = Pattern(width, height);
        byte[] data = Save(s => image.SaveAsIco(s, new IcoEncoder { EntryEncoding = option }));

        using var loaded = Image.Load<Rgba32>(data, out IImageFormat format);

        Assert.Same(IcoFormat.Instance, format);
        Assert.Equal(expected, loaded.Metadata.GetIcoMetadata().Encoding);
        AssertSamePixels(image, loaded);
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public void SaveAsIco_MagickReadsTheSamePixels(int width, int height, IconEntryEncoding? option, IconEntryEncoding expected)
    {
        using Image<Rgba32> image = Pattern(width, height);
        byte[] data = Save(s => image.SaveAsIco(s, new IcoEncoder { EntryEncoding = option }));

        using var reference = new MagickImage(data, MagickFormat.Ico);
        using IPixelCollection<ushort> pixels = reference.GetPixels();
        using var loaded = Image.LoadPixelData<Rgba32>(pixels.ToByteArray(PixelMapping.RGBA), (int)reference.Width, (int)reference.Height);

        AssertSamePixels(image, loaded);
        Assert.Equal(expected == IconEntryEncoding.Png, data.AsSpan(22).StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47 }));
    }

    [Theory]
    [InlineData(16, null)]
    [InlineData(48, IconEntryEncoding.Png)]
    [InlineData(256, null)]
    [InlineData(256, IconEntryEncoding.Bmp)]
    public void SaveAsIco_WindowsReadsTheSamePixels(int size, IconEntryEncoding? option)
    {
        Assert.SkipUnless(RuntimeInformation.IsOSPlatform(OSPlatform.Windows), "Needs the Windows icon loader.");

        using Image<Rgba32> image = Pattern(size, size);
        byte[] data = Save(s => image.SaveAsIco(s, new IcoEncoder { EntryEncoding = option }));

        using Image<Rgba32> loaded = LoadWithWindows(data, isCursor: false, size, out _);

        AssertSamePixels(image, loaded);
    }

    [Fact]
    public void SaveAsCur_WindowsReadsPixelsAndHotspot()
    {
        Assert.SkipUnless(RuntimeInformation.IsOSPlatform(OSPlatform.Windows), "Needs the Windows cursor loader.");

        using Image<Rgba32> image = Pattern(32, 32);
        image.Metadata.GetCurMetadata().Hotspot = new Point(5, 9);
        byte[] data = Save(s => image.SaveAsCur(s));

        using Image<Rgba32> loaded = LoadWithWindows(data, isCursor: true, 32, out Point hotspot);

        Assert.Equal(new Point(5, 9), hotspot);
        AssertSamePixels(image, loaded);
    }

    [Fact]
    public void SaveAsIco_FullyTransparentImage_StaysTransparent()
    {
        using var image = new Image<Rgba32>(9, 9, new Rgba32(200, 100, 50, 0));
        byte[] data = Save(s => image.SaveAsIco(s));

        using var loaded = Image.Load<Rgba32>(data);

        AssertSamePixels(image, loaded);

        // The colors are black. Otherwise Windows inverts the screen at these pixels.
        Assert.All(data.Skip(22 + 40).Take(9 * 9 * 4), b => Assert.Equal(0, b));
    }

    [Fact]
    public void SaveAsIco_Sizes_AddsResizedEntriesOnce()
    {
        using var image = new Image<Rgb24>(256, 256, new Rgb24(10, 20, 30));
        var encoder = new IcoEncoder { Sizes = new[] { new Size(48, 48), new Size(256, 256), new Size(16, 8), new Size(48, 48) } };

        using IconFile file = IconFile.Load(new MemoryStream(Save(s => image.SaveAsIco(s, encoder))));

        Assert.Equal(new[] { new Size(256, 256), new Size(48, 48), new Size(16, 8) }, file.Entries.Select(e => e.Image.Size()));
        Assert.All(file.Entries, e => Assert.Equal(new Rgba32(10, 20, 30, 255), ((Image<Rgba32>)e.Image)[4, 4]));
        Assert.Equal(new Size(256, 256), image.Size());
    }

    [Fact]
    public void SaveAsCur_Sizes_ScalesHotspot()
    {
        using var image = new Image<Rgba32>(32, 32, new Rgba32(1, 2, 3, 255));
        image.Metadata.GetCurMetadata().Hotspot = new Point(31, 8);
        var encoder = new CurEncoder { Sizes = new[] { new Size(64, 64), new Size(16, 16) } };

        using IconFile file = IconFile.Load(new MemoryStream(Save(s => image.SaveAsCur(s, encoder))));

        Assert.Same(CurFormat.Instance, file.Format);
        Assert.Equal(new[] { new Point(31, 8), new Point(62, 16), new Point(15, 4) }, file.Entries.Select(e => e.Hotspot));
    }

    [Theory]
    [InlineData(257, 16)]
    [InlineData(16, 257)]
    public void SaveAsIco_ImageIsTooLarge_Throws(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height);
        using var stream = new MemoryStream();

        Assert.Throws<ImageFormatException>(() => image.SaveAsIco(stream));
        Assert.Throws<ImageFormatException>(() => image.SaveAsCur(stream));
        Assert.Equal(0, stream.Length);
    }

    [Theory]
    [InlineData(0, 16)]
    [InlineData(16, 257)]
    [InlineData(-1, 16)]
    public void SaveAsIco_InvalidSizeOption_Throws(int width, int height)
    {
        using var image = new Image<Rgba32>(16, 16);

        Assert.Throws<ImageFormatException>(() => image.SaveAsIco(new MemoryStream(), new IcoEncoder { Sizes = new[] { new Size(width, height) } }));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 65536)]
    public void SaveAsCur_HotspotDoesNotFit_Throws(int x, int y)
    {
        using var image = new Image<Rgba32>(16, 16);
        image.Metadata.GetCurMetadata().Hotspot = new Point(x, y);

        Assert.Throws<ImageFormatException>(() => image.SaveAsCur(new MemoryStream()));
    }

    [Fact]
    public async Task Save_EveryTarget_WritesTheSameFile()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using Image<Rgba32> image = Pattern(20, 20);
        byte[] expected = Save(s => image.SaveAsIco(s));
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".ico");
        try
        {
            image.Save(path);
            Assert.Equal(expected, File.ReadAllBytes(path));

            await image.SaveAsIcoAsync(path, token);
            Assert.Equal(expected, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }

        using var stream = new MemoryStream();
        await image.SaveAsIcoAsync(new NonSeekableStream(stream), token);
        Assert.Equal(expected, stream.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IconFile_RoundTrip_KeepsSizesPixelsAndHotspots(bool isCursor)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var file = new IconFile(isCursor ? CurFormat.Instance : IcoFormat.Instance);
        file.Add(Pattern(16, 16), new Point(3, 4));
        file.Add(Pattern(256, 256), new Point(200, 100));
        file.Add(new Image<L8>(40, 30, new L8(77)));

        byte[] data = Save(s => file.Save(s));
        using IconFile loaded = IconFile.Load(new MemoryStream(data));
        byte[] again = Save(s => loaded.Save(s));

        Assert.Same(file.Format, loaded.Format);
        Assert.Equal(file.Entries.Select(e => e.Image.Size()), loaded.Entries.Select(e => e.Image.Size()));
        Assert.Equal(isCursor ? file.Entries.Select(e => e.Hotspot) : new Point[3], loaded.Entries.Select(e => e.Hotspot));
        foreach ((IconEntry e, IconEntry a) in file.Entries.Zip(loaded.Entries))
        {
            using Image<Rgba32> expected = e.Image.CloneAs<Rgba32>();
            AssertSamePixels(expected, (Image<Rgba32>)a.Image);
        }

        Assert.Equal(data, again);

        using var stream = new MemoryStream();
        await file.SaveAsync(stream, cancellationToken: token);
        Assert.Equal(data, stream.ToArray());

        string path = Path.GetTempFileName();
        try
        {
            file.Save(path);
            Assert.Equal(data, File.ReadAllBytes(path));
            await file.SaveAsync(path, IconEntryEncoding.Png, token);
            using IconFile png = IconFile.Load(path);
            Assert.Equal(3, png.Entries.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void IconFile_AddWithoutHotspot_UsesTheOneOfTheImage()
    {
        using var file = new IconFile(CurFormat.Instance);
        var image = new Image<Rgba32>(16, 16);
        image.Metadata.GetCurMetadata().Hotspot = new Point(5, 9);

        Assert.Equal(new Point(5, 9), file.Add(image).Hotspot);
        Assert.Equal(new Point(0, 0), file.Add(image.Clone(), new Point(0, 0)).Hotspot);
    }

    [Fact]
    public void SaveAsIco_SeveralFrames_WritesTheFirst()
    {
        using var image = new Image<Rgba32>(32, 32, new Rgba32(1, 2, 3, 255));
        image.Frames.CreateFrame(Color.Red);

        using IconFile file = IconFile.Load(new MemoryStream(Save(s => image.SaveAsIco(s, new IcoEncoder { Sizes = new[] { new Size(16, 16) } }))));

        Assert.Equal(2, file.Entries.Count);
        Assert.All(file.Entries, e => Assert.Equal(new Rgba32(1, 2, 3, 255), ((Image<Rgba32>)e.Image)[8, 8]));
    }

    [Fact]
    public void IconFile_CannotBeSaved_ThrowsAndLeavesTheFile()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "old");
            using var file = new IconFile(IcoFormat.Instance);
            Assert.Throws<ImageFormatException>(() => file.Save(path));

            file.Add(new Image<Rgba32>(300, 16));
            Assert.Throws<ImageFormatException>(() => file.Save(path));
            Assert.Equal("old", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void IconFile_OtherFormat_Throws()
    {
        Assert.Throws<ArgumentException>(() => new IconFile(PngFormat.Instance));
        Assert.Throws<ArgumentNullException>(() => new IconFile(null));
    }

    /// <summary>
    /// Creates an image without symmetry, with opaque, half transparent and transparent pixels.
    /// </summary>
    private static Image<Rgba32> Pattern(int width, int height)
    {
        var image = new Image<Rgba32>(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byte alpha = (((x * 3) + y) % 5) switch { 1 => 0, 2 => 128, _ => 255 };
                image[x, y] = new Rgba32((byte)(x * 7), (byte)(y * 5), (byte)((x * y) + 40), alpha);
            }
        }

        return image;
    }

    private static byte[] Save(Action<Stream> save)
    {
        using var stream = new MemoryStream();
        save(stream);
        return stream.ToArray();
    }

    private static void AssertSamePixels(Image<Rgba32> expected, Image<Rgba32> actual)
    {
        Assert.Equal(expected.Size(), actual.Size());
        var differences = new List<string>();
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                Rgba32 e = expected[x, y];
                Rgba32 a = actual[x, y];
                if (e != a && (e.A != 0 || a.A != 0))
                {
                    differences.Add($"{x},{y}: expected {e}, got {a}");
                }
            }
        }

        Assert.True(differences.Count == 0, $"{differences.Count} pixels differ. {string.Join("; ", differences.Take(3))}");
    }

    private static Image<Rgba32> LoadWithWindows(byte[] data, bool isCursor, int size, out Point hotspot)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, data);
            IntPtr icon = LoadImage(IntPtr.Zero, path, isCursor ? 2U : 1U, size, size, 0x10);
            Assert.NotEqual(IntPtr.Zero, icon);
            Assert.True(GetIconInfo(icon, out IconInfo info));
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            try
            {
                hotspot = new Point(info.HotspotX, info.HotspotY);

                // A top-down 32 bit bitmap.
                int[] header = { 40, size, -size, 1 | (32 << 16), 0, 0, 0, 0, 0, 0, 0, 0 };
                byte[] pixels = new byte[size * size * 4];
                Assert.Equal(size, GetDIBits(dc, info.Color, 0, (uint)size, pixels, header, 0));
                using var image = Image.LoadPixelData<Bgra32>(pixels, size, size);
                return image.CloneAs<Rgba32>();
            }
            finally
            {
                DeleteDC(dc);
                DeleteObject(info.Mask);
                DeleteObject(info.Color);
                _ = isCursor ? DestroyCursor(icon) : DestroyIcon(icon);
            }
        }
        finally
        {
            File.Delete(path);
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

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, int[] info, uint usage);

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
