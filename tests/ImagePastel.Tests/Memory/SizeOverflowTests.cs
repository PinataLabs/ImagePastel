// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Linq;
using PinataLabs.ImagePastel.Advanced;
using PinataLabs.ImagePastel.Compression.Zlib;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Processing.Processors.Convolution;
using PinataLabs.ImagePastel.Processing.Processors.Transforms;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Memory;

/// <summary>
/// Sizes whose product does not fit in 32 bits. A product that wraps gives a buffer that is too small for the
/// code that uses it without bounds checks.
/// </summary>
public class SizeOverflowTests
{
    // 226050911 x 19 is 2^32 + 13, and 65536 x 65537 is 2^32 + 65536.
    [Theory]
    [InlineData(19, 19, 1, 226050911)]
    [InlineData(19, 19, 226050911, 1)]
    [InlineData(65537, 1, 1, 65536)]
    [InlineData(1, 65537, 65536, 1)]
    public void KernelSamplingMap_ThrowsForMoreOffsetsThanABufferHolds(int kernelHeight, int kernelWidth, int width, int height)
    {
        using KernelSamplingMap map = new(new SimpleGcMemoryAllocator());

        Assert.Throws<InvalidMemoryOperationException>(() => map.BuildSamplingOffsetMap(kernelHeight, kernelWidth, new Rectangle(0, 0, width, height)));
    }

    // A row of 2^25 pixels of 64 bits has 2^31 bits, or 2^32 as the decoder counts them, and 2^28 bytes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PngRowOfMoreThan32Bits_IsRefusedByTheLimit(bool contiguous)
    {
        Configuration configuration = Configuration.Default.Clone();
        configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 100 });
        configuration.PreferContiguousImageBuffers = contiguous;
        byte[] file = CreatePng(1 << 25, 1, bitDepth: 16, colorType: 6);

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Image.Load<L8>(configuration, new MemoryStream(file)));

        Assert.IsType<InvalidMemoryOperationException>(ex.InnerException);
    }

    // 65536 x 65536 is 0 in 32 bits.
    [Fact]
    public unsafe void PixelMemorySmallerThanTheImage_Throws()
    {
        L8[] pixels = new L8[16];
        byte[] bytes = new byte[16];

        Assert.ThrowsAny<ArgumentException>(() => Image.LoadPixelData<L8>(pixels, 65536, 65536));
        Assert.ThrowsAny<ArgumentException>(() => Image.LoadPixelData<L8>(bytes, 65536, 65536));
        Assert.ThrowsAny<ArgumentException>(() => Image.WrapMemory<L8>(pixels.AsMemory(), 65536, 65536));
        Assert.ThrowsAny<ArgumentException>(() => Image.WrapMemory<L8>(bytes.AsMemory(), 65536, 65536));
        Assert.ThrowsAny<ArgumentException>(() =>
        {
            fixed (byte* pointer = bytes)
            {
                Image.WrapMemory<L8>(pointer, 65536, 65536);
            }
        });
    }

    [Fact]
    public void RectanglePastTheLargestCoordinate_IsNotContained()
    {
        Rectangle bounds = new(0, 0, 100, 100);

        Assert.False(bounds.Contains(new Rectangle(0, 90, 1, int.MaxValue)));
        Assert.False(bounds.Contains(new Rectangle(90, 0, int.MaxValue, 1)));
        Assert.True(bounds.Contains(new Rectangle(90, 90, 10, 10)));

        using Image<L8> image = new(1, 100);
        Assert.ThrowsAny<Exception>(() => image.Mutate(x => x.Crop(new Rectangle(0, 90, 1, 2147483640))));
        Assert.Equal(new Size(1, 100), image.Size());
    }

    [Fact]
    public void ResizeHelper_KeepsTheAspectRatioOfALargeTarget()
    {
        (Size size, _) = ResizeHelper.CalculateTargetLocationAndBounds(new Size(60000, 1000), new ResizeOptions { Size = new Size(0, 40000), Mode = ResizeMode.Max });
        Assert.Equal(new Size(2400000, 40000), size);

        (size, _) = ResizeHelper.CalculateTargetLocationAndBounds(new Size(1000, 60000), new ResizeOptions { Size = new Size(40000, 0), Mode = ResizeMode.Max });
        Assert.Equal(new Size(40000, 2400000), size);
    }

    // A band of 2^24 + 1 rows for 256 columns is 2^32 + 256 pixels.
    [Fact]
    public void ResizeHelper_TakesTwoBandsWhenTheyAreOverTheSizeHint()
        => Assert.Equal(2, ResizeHelper.CalculateResizeWorkerHeightInWindowBands((1 << 24) + 1, 256, 4 * 1024 * 1024));

    // The working buffer needs two bands of kernels that are as tall as the image, for 65536 columns.
    [Fact]
    public void Resize_WorkingBufferOverTheLimit_Throws()
    {
        using Image<L8> image = new(1, 1 << 16);

        Exception ex = Assert.ThrowsAny<Exception>(() => image.Mutate(x => x.Resize(1 << 16, 1)));

        Assert.IsType<InvalidMemoryOperationException>(ex is ImageProcessingException ? ex.InnerException : ex);
    }

    // Four bins for each level are 2^32.
    [Fact]
    public void OilPaint_MoreLevelsThanABufferHolds_Throws()
    {
        using Image<L8> image = new(2, 2);

        Exception ex = Assert.ThrowsAny<Exception>(() => image.Mutate(x => x.OilPaint(1 << 30, 1)));

        Assert.IsType<InvalidMemoryOperationException>(ex.GetBaseException());
    }

    // The end of the last interval is past the largest int. Each interval marks its last row.
    [Fact]
    public void ParallelRowIterator_VisitsTheRowsUpToTheLargestCoordinate()
    {
        const int top = int.MaxValue - 100;
        ConcurrentDictionary<int, int> visits = new();
        ParallelExecutionSettings settings = new(7, 1, Configuration.Default.MemoryAllocator);

        ParallelRowIterator.IterateRows(new Rectangle(0, top, 1, 100), in settings, new CountRows(visits));

        Assert.Equal(Enumerable.Range(top, 100), visits.Keys.Order());
        Assert.All(visits.Values, x => Assert.Equal(1, x));
    }

    private readonly struct CountRows : IRowOperation
    {
        private readonly ConcurrentDictionary<int, int> visits;

        public CountRows(ConcurrentDictionary<int, int> visits) => this.visits = visits;

        public void Invoke(int y) => this.visits.AddOrUpdate(y, 1, (_, count) => count + 1);
    }

    private static byte[] CreatePng(int width, int height, byte bitDepth, byte colorType)
    {
        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = bitDepth;
        header[9] = colorType;

        using MemoryStream data = new();
        using (ZLibStream zlib = new(data, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(new byte[200]);
        }

        using MemoryStream png = new();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(png, "IHDR"u8, header);
        WriteChunk(png, "IDAT"u8, data.ToArray());
        WriteChunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, byte[] data)
    {
        byte[] number = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        stream.Write(number);
        byte[] content = [.. type, .. data];
        stream.Write(content);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc32.Calculate(content));
        stream.Write(number);
    }
}
