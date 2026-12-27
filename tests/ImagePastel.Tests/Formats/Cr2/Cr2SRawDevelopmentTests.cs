// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using PinataLabs.ImagePastel.Advanced;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// Every development option on an sRAW file: the 40D sample, a 1936x1288 photo.
/// </summary>
[Trait("Format", "Cr2")]
public class Cr2SRawDevelopmentTests
{
    private static readonly Lazy<byte[]> Sample = new(() => File.ReadAllBytes(Cr2Corpus.GetCommittedPath(Cr2Corpus.Get("eos-40d-sraw2"))));

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<RawOutputColorSpace> ColorSpaces => new(Enum.GetValues<RawOutputColorSpace>());

    public static TheoryData<RawHighlightMode> HighlightModes => new(Enum.GetValues<RawHighlightMode>());

    [Theory]
    [MemberData(nameof(ColorSpaces))]
    public void EveryOutputColorSpace_GivesAPhotoThatIsNeitherBlackNorWhite(RawOutputColorSpace space)
    {
        Vector3 mean = MeanOf(new RawDevelopmentOptions { OutputColorSpace = space });

        Assert.InRange(mean.Y, 0.02F, 0.9F);
    }

    [Theory]
    [MemberData(nameof(HighlightModes))]
    public void EveryHighlightMode_GivesAPhotoThatIsNeitherBlackNorWhite(RawHighlightMode mode)
    {
        Vector3 mean = MeanOf(new RawDevelopmentOptions { Highlights = mode });

        Assert.InRange(mean.Y, 0.02F, 0.9F);
    }

    [Fact]
    public void WhiteBalance_AsShotDaylightAndCustom_EachBalanceTheChannelsTheirOwnWay()
    {
        Vector3 Develop(RawWhiteBalance balance, Vector3? custom = null)
            => MeanOf(new RawDevelopmentOptions { OutputColorSpace = RawOutputColorSpace.CameraRgb, WhiteBalance = balance, CustomWhiteBalance = custom });

        Vector3 asShot = Develop(RawWhiteBalance.AsShot);
        Vector3 daylight = Develop(RawWhiteBalance.Daylight);
        Vector3 red = Develop(RawWhiteBalance.Custom, new Vector3(2, 1, 1));
        Vector3 blue = Develop(RawWhiteBalance.Custom, new Vector3(1, 1, 2));

        Assert.NotEqual(asShot, daylight);
        Assert.True(red.X / red.Y > asShot.X / asShot.Y * 0.5F);
        Assert.True(red.X / red.Z > 2 * blue.X / blue.Z, $"{red} against {blue}");
    }

    [Fact]
    public void ExposureEv_BrightensAndDarkens()
    {
        float darker = MeanOf(new RawDevelopmentOptions { ExposureEv = -1 }).Y;
        float normal = MeanOf(new RawDevelopmentOptions()).Y;
        float brighter = MeanOf(new RawDevelopmentOptions { ExposureEv = 1 }).Y;

        Assert.True(darker < normal && normal < brighter, $"{darker}, {normal}, {brighter}");
    }

    // The file holds every colour for each pixel, so there is nothing to demosaic.
    [Fact]
    public void Demosaic_FastAndQuality_GiveTheSamePixels()
    {
        using Image<Rgb48> fast = Develop(new RawDevelopmentOptions { Demosaic = RawDemosaicQuality.Fast });
        using Image<Rgb48> quality = Develop(new RawDevelopmentOptions { Demosaic = RawDemosaicQuality.Quality });

        for (int y = 0; y < fast.Height; y += 7)
        {
            Assert.True(fast.DangerousGetPixelRowMemory(y).Span.SequenceEqual(quality.DangerousGetPixelRowMemory(y).Span), $"Row {y} differs.");
        }
    }

    [Fact]
    public void Demosaic_UnknownQuality_IsRefusedAsForARawMosaic()
        => Assert.Throws<ArgumentOutOfRangeException>(() => Develop(new RawDevelopmentOptions { Demosaic = (RawDemosaicQuality)99 }).Dispose());

    [Fact]
    public void AnotherPixelType_IsConvertedTo()
    {
        using Image<Rgba32> image = new Cr2Decoder().Decode<Rgba32>(Configuration.Default, new MemoryStream(Sample.Value), CancellationToken);

        Assert.Equal(new Size(1936, 1288), image.Size());
        Assert.Equal(byte.MaxValue, image[100, 100].A);
    }

    // A stored pixel takes 4 bytes of luma and colour differences, 12 bytes as camera RGB and 6 bytes in the photo.
    // Development needs the last two only, so the peak must stay below the sum of all three.
    [Fact]
    public void Decode_PeakMemory_HoldsNoStoredImageDuringDevelopment()
    {
        var allocator = new PeakMemoryAllocator();
        var configuration = new Configuration { MemoryAllocator = allocator };

        using (Image<Rgb48> image = new Cr2Decoder().Decode<Rgb48>(configuration, new MemoryStream(Sample.Value), CancellationToken))
        {
            const long storedPixels = 1944 * 1296;
            Assert.InRange(allocator.Peak, 0, 20 * storedPixels);
        }

        Assert.Equal(0, allocator.Live);
    }

    private static Image<Rgb48> Develop(RawDevelopmentOptions development)
        => new Cr2Decoder { Development = development }.Decode<Rgb48>(Configuration.Default, new MemoryStream(Sample.Value), CancellationToken);

    // The mean of each channel over the photo, with 1 as the highest value.
    private static Vector3 MeanOf(RawDevelopmentOptions development)
    {
        using Image<Rgb48> image = Develop(development);
        Vector3 sum = Vector3.Zero;
        int count = 0;
        for (int y = 0; y < image.Height; y += 5)
        {
            foreach (Rgb48 pixel in image.DangerousGetPixelRowMemory(y).Span)
            {
                sum += new Vector3(pixel.R, pixel.G, pixel.B);
                count++;
            }
        }

        return sum / (count * (float)ushort.MaxValue);
    }

    private sealed class PeakMemoryAllocator : MemoryAllocator
    {
        private long live;

        public long Live => Volatile.Read(ref this.live);

        public long Peak { get; private set; }

        public override IMemoryOwner<T> Allocate<T>(int length, AllocationOptions options = AllocationOptions.None)
        {
            long bytes = (long)length * Unsafe.SizeOf<T>();
            long now = Interlocked.Add(ref this.live, bytes);
            lock (this)
            {
                this.Peak = Math.Max(this.Peak, now);
            }

            return new Owner<T>(this, new T[length], bytes);
        }

        protected internal override int GetBufferCapacityInBytes() => int.MaxValue;

        private sealed class Owner<T> : IMemoryOwner<T>
        {
            private readonly PeakMemoryAllocator allocator;
            private long bytes;

            public Owner(PeakMemoryAllocator allocator, T[] array, long bytes)
            {
                this.allocator = allocator;
                this.Memory = array;
                this.bytes = bytes;
            }

            public Memory<T> Memory { get; }

            public void Dispose() => Interlocked.Add(ref this.allocator.live, -Interlocked.Exchange(ref this.bytes, 0));
        }
    }
}
