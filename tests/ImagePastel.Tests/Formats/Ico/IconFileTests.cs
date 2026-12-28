// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Ico;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Ico;

[Trait("Format", "Ico")]
public class IconFileTests
{
    private static readonly Rgba32 Red = new(255, 0, 0, 255);
    private static readonly Rgba32 Green = new(0, 255, 0, 255);
    private static readonly Rgba32 Blue = new(0, 0, 255, 128);

    [Fact]
    public void Load_Icon_ReturnsEveryEntryInFileOrder()
    {
        using var stream = new MemoryStream(ThreeEntries(1));

        using IconFile file = IconFile.Load(stream);

        Assert.Same(IcoFormat.Instance, file.Format);
        AssertThreeEntries(file);
        Assert.All(file.Entries, e => Assert.Equal(default, e.Hotspot));
        Assert.Equal(
            new[] { IconEntryEncoding.Bmp, IconEntryEncoding.Png, IconEntryEncoding.Bmp },
            file.Entries.Select(e => e.Image.Metadata.GetIcoMetadata().Encoding));
    }

    [Fact]
    public void Load_Cursor_ReturnsHotspotOfEachEntry()
    {
        using var stream = new MemoryStream(ThreeEntries(2));

        using IconFile file = IconFile.Load(stream);

        Assert.Same(CurFormat.Instance, file.Format);
        AssertThreeEntries(file);
        Assert.Equal(new[] { new Point(1, 2), new Point(30, 40), new Point(5, 6) }, file.Entries.Select(e => e.Hotspot));
    }

    [Fact]
    public async Task Load_EverySource_ReturnsTheSameEntries()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        byte[] data = ThreeEntries(1);
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, data);
            using (IconFile file = IconFile.Load(path))
            {
                AssertThreeEntries(file);
            }

            using (IconFile file = await IconFile.LoadAsync(path, token))
            {
                AssertThreeEntries(file);
            }
        }
        finally
        {
            File.Delete(path);
        }

        using (IconFile file = await IconFile.LoadAsync(new MemoryStream(data), token))
        {
            AssertThreeEntries(file);
        }

        using (IconFile file = IconFile.Load(new NonSeekableStream(new MemoryStream(data))))
        {
            AssertThreeEntries(file);
        }
    }

    [Fact]
    public void Load_StreamDoesNotStartAtZero_CountsOffsetsFromStart()
    {
        using var stream = new MemoryStream(new byte[7].Concat(ThreeEntries(1)).ToArray()) { Position = 7 };

        using IconFile file = IconFile.Load(stream);

        AssertThreeEntries(file);
    }

    [Fact]
    public void Load_SmallEntryIsDamaged_Throws()
    {
        // Image.Load does not read the damaged entry, so it still works.
        byte[] damaged = Bmp(16, 16, 0xFFFF0000).AsSpan(0, 200).ToArray();
        byte[] data = new IconBuilder().Add(32, 32, Bmp(32, 32, 0xFFFF0000)).Add(16, 16, damaged).Build();

        using var image = Image.Load<Rgba32>(data);

        Assert.Equal(Red, image[0, 0]);
        Assert.Throws<InvalidImageContentException>(() => IconFile.Load(new MemoryStream(data)));
    }

    [Fact]
    public void Load_EntriesShareData_Throws()
    {
        byte[] data = new IconBuilder().Add(16, 16, Bmp(16, 16, 0xFFFF0000)).Add(8, 8, Bmp(8, 8, 0xFFFF0000)).Build();
        data.AsSpan(IconBuilder.DirectoryRecordOffset, 16).CopyTo(data.AsSpan(IconBuilder.DirectoryRecordOffset + 16));

        Assert.Throws<InvalidImageContentException>(() => IconFile.Load(new MemoryStream(data)));
    }

    [Fact]
    public void Load_PngEntriesShareDataWithShortLengths_Throws()
    {
        // The lengths fit in the file, but each entry would read the whole PNG.
        using var image = new Image<Rgba32>(64, 64, Blue);
        byte[] data = new IconBuilder().Add(64, 64, Png(image)).Add(16, 16, Bmp(16, 16, 0xFFFF0000)).Build();
        Span<byte> records = data.AsSpan(IconBuilder.DirectoryRecordOffset);
        BinaryPrimitives.WriteInt32LittleEndian(records.Slice(8), 26);
        records.Slice(0, 16).CopyTo(records.Slice(16));

        Assert.Throws<InvalidImageContentException>(() => IconFile.Load(new MemoryStream(data)));
    }

    [Fact]
    public void Load_Icon_HotspotDoesNotChangeMetadata()
    {
        using IconFile file = IconFile.Load(new MemoryStream(ThreeEntries(1)));
        IconEntry entry = file.Entries[0];
        entry.Image.Metadata.GetCurMetadata().Hotspot = new Point(3, 4);

        Assert.Equal(default, entry.Hotspot);
    }

    [Fact]
    public void Load_NotAnIcon_Throws()
    {
        using var image = new Image<Rgba32>(4, 4);

        Assert.Throws<InvalidImageContentException>(() => IconFile.Load(new MemoryStream(Png(image))));
    }

    [Fact]
    public void Load_TruncatedOrChangedFile_ThrowsOnlyImageExceptions()
    {
        byte[] data = new IconBuilder().Add(8, 8, Bmp(8, 8, 0xFFFF0000)).Add(4, 4, Bmp(4, 4, 0xFFFF0000)).Build();
        for (int length = 0; length < data.Length; length++)
        {
            byte[] truncated = data.AsSpan(0, length).ToArray();
            Assert.Throws<InvalidImageContentException>(() => IconFile.Load(new MemoryStream(truncated)));
        }

        for (int i = 0; i < 6 + 32 + 40; i++)
        {
            foreach (byte value in new byte[] { 0, 1, 0x7F, 0x80, 0xFF })
            {
                byte[] changed = (byte[])data.Clone();
                changed[i] = value;
                try
                {
                    IconFile.Load(new MemoryStream(changed)).Dispose();
                }
                catch (Exception ex) when (ex is ImageFormatException or NotSupportedException)
                {
                }
            }
        }
    }

    [Fact]
    public async Task LoadAsync_Cancelled_Throws()
        => await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => IconFile.LoadAsync(new MemoryStream(ThreeEntries(1)), new CancellationToken(true)));

    [Fact]
    public void Dispose_DisposesEveryImage()
    {
        IconFile file = IconFile.Load(new MemoryStream(ThreeEntries(1)));

        file.Dispose();
        file.Dispose();

        Assert.All(file.Entries, e => Assert.Throws<ObjectDisposedException>(() => e.Image.CloneAs<Rgba32>()));
    }

    private static void AssertThreeEntries(IconFile file)
    {
        Assert.Equal(new[] { new Size(16, 16), new Size(64, 48), new Size(32, 32) }, file.Entries.Select(e => e.Image.Size()));
        Assert.Equal(
            new[] { Red, Blue, Green },
            file.Entries.Select(e => Assert.IsType<Image<Rgba32>>(e.Image)[3, 5]));
    }

    private static byte[] ThreeEntries(ushort fileType)
    {
        using var image = new Image<Rgba32>(64, 48, Blue);
        return new IconBuilder(fileType)
            .Add(16, 16, Bmp(16, 16, 0xFFFF0000), 1, 2)
            .Add(64, 48, Png(image), 30, 40)
            .Add(32, 32, Bmp(32, 32, 0xFF00FF00), 5, 6)
            .Build();
    }

    private static byte[] Bmp(int width, int height, uint bgra) => IconBuilder.Bmp(width, height, 32, (_, _) => bgra, (_, _) => false);

    private static byte[] Png(Image<Rgba32> image)
    {
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder { ColorType = PngColorType.RgbWithAlpha });
        return stream.ToArray();
    }
}
