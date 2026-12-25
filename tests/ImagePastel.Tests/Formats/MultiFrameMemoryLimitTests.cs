// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Gif;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Tests.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats;

/// <summary>
/// Loads files of several frames with an allocator whose limit holds only some of them. The limit applies to
/// the pixels of all the frames together.
/// </summary>
public abstract class MultiFrameMemoryLimitTests
{
    private const int Width = 7;
    private const int Height = 5;

    protected abstract IImageDecoder Decoder { get; }

    protected abstract IImageDecoder FirstFrameDecoder { get; }

    protected abstract byte[] CreateFile(int width, int height, int frames);

    [Fact]
    public void FramesUpToTheLimit_LoadInEveryPixelFormat()
    {
        this.AssertLastFrameNeedsTheWholeLimit<L8>(bytesPerPixel: 1);
        this.AssertLastFrameNeedsTheWholeLimit<Rgb24>(bytesPerPixel: 3);
        this.AssertLastFrameNeedsTheWholeLimit<Rgba32>(bytesPerPixel: 4);
        this.AssertLastFrameNeedsTheWholeLimit<Rgba64>(bytesPerPixel: 8);
        this.AssertLastFrameNeedsTheWholeLimit<RgbaVector>(bytesPerPixel: 16);
    }

    [Fact]
    public void AllocationLimitMegabytes_LimitsTheFramesTogether()
    {
        // 256 x 256 Rgba32 pixels are 256 KiB.
        byte[] four = this.CreateFile(256, 256, 4);
        byte[] five = this.CreateFile(256, 256, 5);

        this.Load<Rgba32>(four, CreateAllocator(megabytes: 1), 4);
        AssertRefused(() => Image.Load<Rgba32>(CreateConfiguration(CreateAllocator(megabytes: 1)), new MemoryStream(five), this.Decoder));
        this.Load<Rgba32>(five, CreateAllocator(megabytes: 2), 5);
    }

    // The platform default limits each frame alone, so that long scans and animations keep loading.
    [Fact]
    public void WithoutAConfiguredLimit_TheFramesTogetherCanPassTheDefault()
    {
        TestMemoryAllocator allocator = new();
        SetProperty(allocator, nameof(MemoryAllocator.MemoryGroupAllocationLimitBytes), Width * Height * 4L);

        this.Load<Rgba32>(this.CreateFile(Width, Height, 10), allocator, 10);
        Assert.False(MemoryAllocator.Create().HasConfiguredAllocationLimit);
        Assert.False(MemoryAllocator.Create(new MemoryAllocatorOptions { MaximumPoolSizeMegabytes = 1 }).HasConfiguredAllocationLimit);
    }

    [Fact]
    public void FirstFrame_LoadsFromAFileOverTheLimit()
    {
        byte[] file = this.CreateFile(Width, Height, 10);
        TestMemoryAllocator allocator = CreateAllocator(Width * Height * 4L);

        using Image<Rgba32> image = Image.Load<Rgba32>(CreateConfiguration(allocator), new MemoryStream(file), this.FirstFrameDecoder);

        Assert.Equal(1, image.Frames.Count);
    }

    [Fact]
    public void FirstFrameOverTheLimit_IsRefused()
    {
        byte[] file = this.CreateFile(Width, Height, 10);
        TestMemoryAllocator allocator = CreateAllocator((Width * Height * 4L) - 1);

        AssertRefused(() => Image.Load<Rgba32>(CreateConfiguration(allocator), new MemoryStream(file), this.FirstFrameDecoder));
    }

    [Fact]
    public void Identify_ReadsAFileOverTheLimit()
    {
        byte[] file = this.CreateFile(Width, Height, 10);

        IImageInfo info = Image.Identify(CreateConfiguration(CreateAllocator(limit: 1)), new MemoryStream(file));

        Assert.Equal(new Size(Width, Height), info.Size());
    }

    private static void AssertRefused(Func<Image> load)
    {
        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => load().Dispose());
        Assert.IsType<InvalidMemoryOperationException>(ex.InnerException);

        // The message gives the reason and the setting to change, not only the size of the frame.
        Assert.Contains(nameof(MemoryAllocatorOptions.AllocationLimitMegabytes), ex.Message);
    }

    private static Configuration CreateConfiguration(MemoryAllocator allocator)
    {
        Configuration configuration = Configuration.Default.Clone();
        configuration.MemoryAllocator = allocator;
        return configuration;
    }

    // MemoryAllocatorOptions counts in megabytes. The tests at a boundary need a limit in bytes.
    private static TestMemoryAllocator CreateAllocator(long limit)
    {
        TestMemoryAllocator allocator = new();
        allocator.EnableNonThreadSafeLogging();
        SetProperty(allocator, nameof(MemoryAllocator.MemoryGroupAllocationLimitBytes), limit);
        SetProperty(allocator, nameof(MemoryAllocator.HasConfiguredAllocationLimit), true);
        return allocator;
    }

    private static void SetProperty(MemoryAllocator allocator, string name, object value)
        => typeof(MemoryAllocator).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(allocator, value);

    private static MemoryAllocator CreateAllocator(int megabytes)
        => MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = megabytes });

    private void AssertLastFrameNeedsTheWholeLimit<TPixel>(int bytesPerPixel)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        const int frames = 3;
        byte[] file = this.CreateFile(Width, Height, frames);
        long bytes = (long)Width * Height * bytesPerPixel * frames;

        this.Load<TPixel>(file, CreateAllocator(bytes), frames);

        TestMemoryAllocator allocator = CreateAllocator(bytes - 1);
        AssertRefused(() => Image.Load<TPixel>(CreateConfiguration(allocator), new MemoryStream(file), this.Decoder));

        // The refused frame is not allocated, and the buffers of the frames before it are returned.
        Assert.Equal(frames - 1, allocator.AllocationLog.Count(x => x.ElementType == typeof(TPixel) && x.Length == Width * Height));
        Assert.Equal(
            allocator.AllocationLog.Select(x => x.HashCodeOfBuffer).Order(),
            allocator.ReturnLog.Select(x => x.HashCodeOfBuffer).Order());
    }

    private void Load<TPixel>(byte[] file, MemoryAllocator allocator, int expectedFrames)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> image = Image.Load<TPixel>(CreateConfiguration(allocator), new MemoryStream(file), this.Decoder);

        Assert.Equal(expectedFrames, image.Frames.Count);
    }

    [Trait("Format", "Gif")]
    public class Gif : MultiFrameMemoryLimitTests
    {
        protected override IImageDecoder Decoder => new GifDecoder();

        protected override IImageDecoder FirstFrameDecoder => new GifDecoder { DecodingMode = FrameDecodingMode.First };

        [Fact]
        public void MaxFrames_LoadsTheFramesWithinTheLimit()
        {
            byte[] file = this.CreateFile(Width, Height, 10);
            long limit = Width * Height * 4L * 3;

            using Image<Rgba32> image = Image.Load<Rgba32>(CreateConfiguration(CreateAllocator(limit)), new MemoryStream(file), new GifDecoder { MaxFrames = 3 });

            Assert.Equal(3, image.Frames.Count);
            AssertRefused(() => Image.Load<Rgba32>(CreateConfiguration(CreateAllocator(limit)), new MemoryStream(file), new GifDecoder { MaxFrames = 4 }));
        }

        // Each frame is one pixel on a logical screen of the given size.
        protected override byte[] CreateFile(int width, int height, int frames)
        {
            using MemoryStream stream = new();
            using BinaryWriter writer = new(stream);
            writer.Write("GIF89a"u8);
            writer.Write((ushort)width);
            writer.Write((ushort)height);

            // A global color table of two colors.
            writer.Write([0x80, 0, 0, 0, 0, 0, 255, 255, 255]);
            for (int i = 0; i < frames; i++)
            {
                // An image descriptor of 1 x 1 pixel, then the LZW codes clear, 1 and end.
                writer.Write([0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x4C, 0x01, 0]);
            }

            writer.Write((byte)0x3B);
            return stream.ToArray();
        }
    }

    [Trait("Format", "Tiff")]
    public class Tiff : MultiFrameMemoryLimitTests
    {
        protected override IImageDecoder Decoder => new TiffDecoder();

        protected override IImageDecoder FirstFrameDecoder => new TiffDecoder { DecodingMode = FrameDecodingMode.First };

        [Fact]
        public void PagesOfDifferentSizes_CountAtTheirOwnSize()
        {
            TiffTestFileBuilder builder = new();
            AddPage(builder, 8, 10);
            AddPage(builder, 16, 10);
            byte[] file = builder.Build();

            // Both pages fit, so the decoder reaches the check of their sizes.
            Assert.Throws<NotSupportedException>(() => Image.Load<L8>(CreateConfiguration(CreateAllocator(limit: 240)), new MemoryStream(file), this.Decoder));
            AssertRefused(() => Image.Load<L8>(CreateConfiguration(CreateAllocator(limit: 239)), new MemoryStream(file), this.Decoder));
        }

        // 2^60 pixels of 16 bytes are 2^64 bytes, which is 0 in 64 bits.
        [Fact]
        public void PageOfMoreBytesThan64BitsHold_IsRefused()
        {
            byte[] file = AddImageTags(new TiffTestFileBuilder().AddPage(new byte[1]), 1 << 30, 1 << 30).Build();

            AssertRefused(() => Image.Load<RgbaVector>(CreateConfiguration(CreateAllocator(limit: 1000)), new MemoryStream(file), this.Decoder));

            // Without a configured limit, the allocator refuses the page.
            InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Image.Load<RgbaVector>(new MemoryStream(file), this.Decoder));
            Assert.IsType<InvalidMemoryOperationException>(ex.InnerException);
        }

        protected override byte[] CreateFile(int width, int height, int frames)
        {
            TiffTestFileBuilder builder = new();
            for (int i = 0; i < frames; i++)
            {
                AddPage(builder, width, height);
            }

            return builder.Build();
        }

        private static void AddPage(TiffTestFileBuilder builder, int width, int height)
            => AddImageTags(builder.AddPage(new byte[(width + 7) / 8 * height]), width, height);

        private static TiffTestFileBuilder AddImageTags(TiffTestFileBuilder builder, int width, int height)
            => builder
                .AddLong(ExifTagValue.ImageWidth, (uint)width)
                .AddLong(ExifTagValue.ImageLength, (uint)height)
                .AddShort(ExifTagValue.BitsPerSample, 1)
                .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)TiffPhotometricInterpretation.BlackIsZero);
    }
}
