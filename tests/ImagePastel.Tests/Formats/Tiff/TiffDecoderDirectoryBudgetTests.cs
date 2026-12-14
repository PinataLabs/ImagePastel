// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Reads TIFF files whose directories are read many times over, and checks that one budget for the whole
/// file stops the reading (#430).
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderDirectoryBudgetTests
{
    // The budget is 64 MiB plus the file length, and the reader allocates up to about four times what it
    // charges.
    private const long MaxAllocatedBytes = 512L << 20;

    // The allocation bound detects a regression. The timeout only guards against a hang: these tests take
    // well under a second, and a loaded machine can make them take many times longer.
    private const int HangTimeout = 30_000;

    // A thousand GPS directories that each start 12 bytes after the one before declare about 65 million
    // entries. Before #430 Identify took about 55 s and allocated about 27 GB.
    [Theory(Timeout = HangTimeout)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThousandOverlappingSubDirectories_ThrowsWithBoundedMemory(bool decode)
    {
        byte[] block = OverlappingDirectories.Build(8, 1000, ushort.MaxValue);
        byte[] tiff = AddImageTags(new TiffTestFileBuilder().AddPage(block))
            .AddLong(ExifTagValue.GPSIFDOffset, 8)
            .Build();

        await AssertThrowsWithBoundedMemory(tiff, decode, TestContext.Current.CancellationToken);
    }

    // A thousand directories in the chain that each point at one shared directory of 65,534 entries. Each
    // directory reads the shared one again. Before #430 Identify took about 55 s and allocated about 26 GB.
    [Theory(Timeout = HangTimeout)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThousandDirectoriesSharingOneSubDirectory_ThrowsWithBoundedMemory(bool decode)
    {
        const ushort entries = 65534;
        byte[] shared = new byte[2 + (entries * 12) + 4];
        BinaryPrimitives.WriteUInt16LittleEndian(shared, entries);
        for (int i = 0; i < entries; i++)
        {
            // A private tag of two SHORTs, stored in the entry.
            Span<byte> entry = shared.AsSpan(2 + (i * 12), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, 0xC000);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(2), 3);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(4), 2);
        }

        // The first page's strip is the shared directory, at offset 8.
        TiffTestFileBuilder builder = new();
        for (int page = 0; page < 1000; page++)
        {
            AddImageTags(builder.AddPage(page == 0 ? shared : new byte[1]))
                .AddLong(ExifTagValue.GPSIFDOffset, 8);
        }

        await AssertThrowsWithBoundedMemory(builder.Build(), decode, TestContext.Current.CancellationToken);
    }

    // 1,000 directories in the chain that each start one entry after the one before and declare 60,000
    // entries: 60 million entries from a file of about 61,000. Before #430 Identify took about 55 s and
    // allocated about 24 GB.
    [Theory(Timeout = HangTimeout)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OverlappingDirectoryChain_ThrowsWithBoundedMemory(bool bigTiff, bool decode)
    {
        byte[] tiff = OverlappingDirectoryChain.Build(bigTiff, 1000, 60_000);

        await AssertThrowsWithBoundedMemory(tiff, decode, TestContext.Current.CancellationToken);
    }

    // The budget grows with the file, so a value larger than its fixed part is read.
    [Fact]
    public void Decode_ValueLargerThanFixedBudget_ReadsIt()
    {
        byte[] large = new byte[(64 << 20) + 1];
        large[^1] = 7;
        byte[] tiff = AddImageTags(new TiffTestFileBuilder().AddPage(new byte[1]))
            .AddEntry(ExifTagValue.ImageSourceData, ExifDataType.Undefined, (uint)large.Length, large)
            .Build();

        using Image<L8> image = new TiffDecoder().Decode<L8>(Configuration.Default, new MemoryStream(tiff, false), TestContext.Current.CancellationToken);

        byte[] value = image.Frames.RootFrame.Metadata.ExifProfile.GetValue(ExifTag.ImageSourceData).Value;
        Assert.Equal(large.Length, value.Length);
        Assert.Equal(7, value[^1]);
    }

    // A stream that reports a length of long.MaxValue once made the budget overflow to a negative
    // number, which meant no limit. Forty values that declare 64 MiB each pass the offset checks against
    // that length. The stream holds none of them, so without a limit the file reads as a valid image.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StreamReportingHugeLength_ThrowsWithBoundedMemory(bool decode)
    {
        TiffTestFileBuilder builder = AddImageTags(new TiffTestFileBuilder().AddPage(new byte[1]));
        for (int i = 0; i < 40; i++)
        {
            builder.AddEntry((ExifTagValue)(0xC000 + i), ExifDataType.Undefined, 64u << 20, new byte[8]);
        }

        await AssertThrowsWithBoundedMemory(builder.Build(), decode, TestContext.Current.CancellationToken, reportHugeLength: true);
    }

    private static TiffTestFileBuilder AddImageTags(TiffTestFileBuilder builder)
        => builder
            .AddLong(ExifTagValue.ImageWidth, 1)
            .AddLong(ExifTagValue.ImageLength, 1)
            .AddShort(ExifTagValue.BitsPerSample, 8)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)TiffPhotometricInterpretation.BlackIsZero);

    private static async Task AssertThrowsWithBoundedMemory(byte[] tiff, bool decode, CancellationToken cancellationToken, bool reportHugeLength = false)
    {
        long allocated = await Task.Run(
            () =>
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                Assert.Throws<InvalidImageContentException>(() =>
                {
                    using MemoryStream stream = reportHugeLength ? new HugeLengthStream(tiff) : new MemoryStream(tiff, false);
                    if (decode)
                    {
                        Image.Load<L8>(stream).Dispose();
                    }
                    else
                    {
                        Image.Identify(stream);
                    }
                });

                return GC.GetAllocatedBytesForCurrentThread() - before;
            },
            cancellationToken);

        Assert.True(allocated < MaxAllocatedBytes, $"Allocated {allocated} bytes.");
    }

    private sealed class HugeLengthStream : MemoryStream
    {
        public HugeLengthStream(byte[] buffer)
            : base(buffer, false)
        {
        }

        public override long Length => long.MaxValue;
    }
}
