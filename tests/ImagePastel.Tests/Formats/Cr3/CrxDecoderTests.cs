// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Tests.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

/// <summary>
/// The CRX decoder on small images that <see cref="CrxWriter"/> codes, and on damaged ones. The samples test it
/// against a reference.
/// </summary>
[Trait("Format", "Cr3")]
public class CrxDecoderTests
{
    private const int Zero = 8192;

    private const int Max = 16383;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string, int, int, int> Images
    {
        get
        {
            var data = new TheoryData<string, int, int, int>();
            foreach (string pattern in new[] { "flat", "flat dark", "noise", "low noise", "extremes", "row ends", "bursts" })
            {
                data.Add(pattern, 2, 2, 1);
                data.Add(pattern, 4, 6, 1);
                data.Add(pattern, 4, 6, 2);
                data.Add(pattern, 66, 50, 1);
                data.Add(pattern, 300, 34, 2);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Images))]
    public void Decode_WrittenImage_GivesItsSamples(string pattern, int width, int height, int tileCount)
    {
        ushort[] samples = Create(pattern, width, height);

        Assert.Equal(samples, Decode(CrxWriter.Write(samples, width, tileCount), width, height, tileCount));
    }

    // The run index goes up by one for each whole step of a run. Only a row this long takes it to 31, the last entry of
    // the table, and no camera file has one. The run then stops, so that its remainder is read with 15 bits.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5000)]
    public void Decode_RunsThatReachTheEndOfTheRunTable_GivesTheSamples(int samplesAfterTheRun)
    {
        const int Width = 65534;
        const int Height = 8;
        ushort[] samples = Create("flat", Width, Height);
        for (int i = 0; i < samples.Length; i++)
        {
            if (i % Width >= Width - (2 * samplesAfterTheRun))
            {
                samples[i] = (ushort)(Zero + (i % 7) - 3);
            }
        }

        Assert.Equal(samples, Decode(CrxWriter.Write(samples, Width), Width, Height));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(-1)]
    public void Decode_AnyDegreeOfParallelism_GivesTheSameSamples(int degree)
    {
        ushort[] samples = Create("bursts", 200, 40);
        var configuration = new Configuration { MaxDegreeOfParallelism = degree };

        Assert.Equal(samples, Decode(CrxWriter.Write(samples, 200, 2), 200, 40, 2, configuration));
    }

    [Fact]
    public void Decode_PlaneCutShort_Throws()
    {
        byte[] plane = CrxWriter.WritePlane(Rows("low noise", 16, 16));
        for (int length = 1; length < plane.Length; length++)
        {
            AssertInvalid(ImageOfPlane(plane.AsSpan(0, length).ToArray(), 16, 16), 32, 32);
        }

        Assert.Equal(32 * 32, Decode(ImageOfPlane(plane, 16, 16), 32, 32).Length);
    }

    [Fact]
    public void Decode_PlaneWithOneByteTooMany_Throws()
        => AssertInvalid(ImageOfPlane([.. CrxWriter.WritePlane(Rows("low noise", 16, 16)), 0], 16, 16), 32, 32);

    // Entry 10: 41 zeros start an escape. The first bit is the flag that says that there is no run.
    [Theory]
    [InlineData(42)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(200)]
    public void Decode_CodeWithMoreZerosThanAnEscape_Throws(int zeros)
    {
        var bits = new CrxWriter.BitWriter();
        bits.Write(0, 1);
        bits.Write(1, zeros + 1);
        bits.Write(-1, 32);

        AssertInvalid(ImageOfPlane(bits.ToArray(), 16, 16), 32, 32);
    }

    [Theory]
    [InlineData(2 * (Max - Zero), Max)]
    [InlineData((2 * Zero) - 1, 0)]
    [InlineData((2 * (Max - Zero)) + 2, -1)]
    [InlineData((2 * Zero) + 1, -1)]
    [InlineData((1 << 21) - 1, -1)]
    public void Decode_EscapedValue_IsASampleOrThrows(int symbol, int expected)
    {
        // A plane of two samples in one row: the escape, then a zero difference in the K of 2 that follows it.
        var bits = new CrxWriter.BitWriter();
        bits.Write(0, 1);
        bits.Write(1, 42);
        bits.Write(symbol, 21);
        bits.Write(0b100, 3);
        byte[] image = ImageOfPlane(bits.ToArray(), 2, 1);

        if (expected < 0)
        {
            AssertInvalid(image, 4, 2);
        }
        else
        {
            Assert.Equal([(ushort)expected, Zero, (ushort)expected, Zero], Decode(image, 4, 2).Take(4).Select((v, x) => x % 2 == 0 ? v : (ushort)Zero));
        }
    }

    // A run of 1 + 3 samples and a stop, in a row of four: the stop says that another sample follows in the row.
    [Fact]
    public void Decode_RunPastTheEndOfItsRow_Throws()
    {
        var bits = new CrxWriter.BitWriter();
        bits.Write(0b11111, 5);
        bits.Write(0b01, 2);
        bits.Write(-1, 32);

        AssertInvalid(ImageOfPlane(bits.ToArray(), 6, 1), 12, 2);
    }

    [Theory]
    [InlineData(4)] // The length of the tile.
    [InlineData(16)] // The length of a plane.
    [InlineData(28)] // The length of a subband.
    [InlineData(0)] // A marker.
    [InlineData(108)] // The padding after the headers.
    public void Decode_HeadersThatDisagree_Throws(int offset)
    {
        byte[] image = CrxWriter.Write(Create("noise", 32, 32), 32);
        image[offset + 3] ^= 8;

        AssertInvalid(image, 32, 32);
    }

    [Theory]
    [InlineData(9)] // The number of the tile.
    [InlineData(20)] // The number and flags of a plane.
    [InlineData(21)]
    [InlineData(32)] // The number and flags of a subband.
    [InlineData(33)]
    public void Decode_HeaderWithUnknownFlags_IsNotSupported(int offset)
    {
        byte[] image = CrxWriter.Write(Create("noise", 32, 32), 32);
        image[offset] ^= 0x40;

        Assert.Throws<NotSupportedException>(() => Decode(image, 32, 32));
    }

    [Fact]
    public void Decode_PaddingLongerThanThePlane_Throws()
    {
        byte[] image = CrxWriter.Write(Create("noise", 32, 32), 32);
        image[34] = 0xFF;

        AssertInvalid(image, 32, 32);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(-8)]
    [InlineData(-10000)]
    public void Decode_TrackLongerOrShorterThanItsPlanes_Throws(int change)
    {
        byte[] image = CrxWriter.Write(Create("noise", 32, 32), 32);
        Array.Resize(ref image, Math.Max(image.Length + change, 8));

        AssertInvalid(image, 32, 32);
    }

    // A few hundred bytes cannot make a large buffer unless they can hold that many rows.
    // A flat row takes two bits, so planes of 2048 rows have more than one bit for each of 3500.
    [Theory]
    [InlineData(32, 4096, 65534)]
    [InlineData(4096, 32, 7000)]
    public void Decode_PlanesTooShortForTheirRows_ThrowsBeforeTheMosaicIsAllocated(int height, int statedWidth, int statedHeight)
    {
        ushort[] samples = Create("flat", 32, height);
        byte[] image = CrxWriter.Write(samples, 32);
        Assert.Equal(samples, Decode(image, 32, height));
        var allocator = new TestMemoryAllocator();
        allocator.EnableNonThreadSafeLogging();

        Assert.Throws<InvalidImageContentException>(() => Decode(image, statedWidth, statedHeight, 1, new Configuration { MemoryAllocator = allocator }));

        Assert.Empty(allocator.AllocationLog);
    }

    [Fact]
    public void Decode_MosaicAboveTheAllocationLimit_ThrowsInvalidMemoryOperation()
    {
        byte[] image = CrxWriter.Write(Create("flat", 32, 32), 32);
        var configuration = new Configuration { MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 1 }) };

        Assert.Throws<InvalidMemoryOperationException>(() => Decode(image, 65534, 32, 1, configuration));
    }

    [Fact]
    public void Decode_Canceled_Throws()
    {
        byte[] image = CrxWriter.Write(Create("noise", 32, 32), 32);

        Assert.ThrowsAny<OperationCanceledException>(
            () => CrxDecoder.Decode(Configuration.Default, new MemoryStream(image), Image(image.Length, 32, 32), new CancellationToken(true)));
    }

    [Fact]
    public void DecodePlane_CanceledWhileItRuns_Throws()
    {
        byte[] coded = CrxWriter.WritePlane(Rows("noise", 16, 16));
        var plane = new CrxPlane(Point.Empty, new Size(16, 16), [new CrxSubband(0, coded.Length)]);
        using Buffer2D<ushort> mosaic = Configuration.Default.MemoryAllocator.Allocate2D<ushort>(32, 32);

        Assert.ThrowsAny<OperationCanceledException>(
            () => CrxPlaneDecoder.Decode(coded, plane, mosaic, Configuration.Default.MemoryAllocator, new CancellationToken(true)));
    }

    // Damage at any place gives samples or one of the exceptions that broken input may give.
    [Theory]
    [InlineData("noise")]
    [InlineData("bursts")]
    [InlineData("flat")]
    public void Decode_AnyBitChanged_DecodesOrThrowsAnAllowedException(string pattern)
    {
        byte[] image = CrxWriter.Write(Create(pattern, 24, 16), 24, 2);
        for (int bit = 0; bit < image.Length * 8; bit++)
        {
            byte[] changed = (byte[])image.Clone();
            changed[bit / 8] ^= (byte)(0x80 >> (bit % 8));

            Exception exception = Record.Exception(() => Decode(changed, 24, 16, 2));

            Assert.True(exception is null or InvalidImageContentException || (exception is NotSupportedException && bit / 8 < 216), $"Bit {bit}: {exception}");
        }
    }

    private static ushort[] Create(string pattern, int width, int height)
    {
        var random = new Random(684);
        ushort[] samples = new ushort[width * height];
        for (int i = 0; i < samples.Length; i++)
        {
            int x = (i % width) / 2;
            int y = i / width / 2;
            samples[i] = (ushort)(pattern switch
            {
                "flat" => Zero,
                "flat dark" => 512,
                "noise" => random.Next(Max + 1),
                "low noise" => 512 + random.Next(4),
                "extremes" => random.Next(2) * Max,
                "row ends" => (width / 2) - x < 2 + (y % 3) ? 700 + y : 600,
                _ => ((x / 9) + (y / 3)) % 2 == 0 ? 512 : random.Next(Max + 1),
            });
        }

        return samples;
    }

    private static int[][] Rows(string pattern, int width, int height)
        => Create(pattern, width, height).Select(v => (int)v).Chunk(width).ToArray();

    // The other planes hold samples that a flat image has.
    private static byte[] ImageOfPlane(byte[] plane, int width, int height)
    {
        byte[] flat = CrxWriter.WritePlane(Enumerable.Repeat(Enumerable.Repeat(Zero, width).ToArray(), height).ToArray());
        return CrxWriter.Assemble(new List<byte[]> { plane, flat, flat, flat });
    }

    private static Cr3RawImage Image(int length, int width, int height, int tileCount = 1)
        => new(
            new Size(width, height),
            new Size(width / tileCount, height),
            14,
            CfaPattern.Rggb,
            0,
            CrxForm.Lossless,
            CrxWriter.HeadersLength(tileCount),
            new Cr3Range(0, length));

    private static ushort[] Decode(byte[] image, int width, int height, int tileCount = 1, Configuration configuration = null)
    {
        using Buffer2D<ushort> mosaic = CrxDecoder.Decode(
            configuration ?? Configuration.Default,
            new MemoryStream(image),
            Image(image.Length, width, height, tileCount),
            CancellationToken);
        return Enumerable.Range(0, height).SelectMany(y => mosaic.DangerousGetRowSpan(y).ToArray()).ToArray();
    }

    private static void AssertInvalid(byte[] image, int width, int height)
        => Assert.Throws<InvalidImageContentException>(() => Decode(image, width, height));
}
