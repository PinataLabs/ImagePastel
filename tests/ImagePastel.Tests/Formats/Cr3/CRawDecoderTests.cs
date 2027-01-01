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
/// The C-RAW form of the CRX decoder on small images that <see cref="CRawWriter"/> codes, and on damaged ones. They
/// reach the rules that no camera file reaches. The samples test the others against a reference. The numbers in the
/// comments are the entries of docs/cr3/crx.md.
/// </summary>
[Trait("Format", "Cr3")]
public class CRawDecoderTests
{
    private const int Zero = 8192;

    private const int Max = 16383;

    // A plane of this size has 2 columns and 2 rows in its LL band.
    private const int SmallSize = 32;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string, int, int, int, bool> Images
    {
        get
        {
            var data = new TheoryData<string, int, int, int, bool>();
            foreach (string pattern in new[] { "flat", "noise", "extremes", "bursts" })
            {
                foreach ((int width, int height) in new[] { (10, 10), (12, 14), (18, 22), (26, 34), (64, 48), (130, 94) })
                {
                    data.Add(pattern, width, height, 1, false);
                    data.Add(pattern, width, height, 1, true);
                }

                // The tiles have planes of 16, 18, 20 and 22 columns, which are odd on different levels.
                foreach (int width in new[] { 64, 72, 80, 88 })
                {
                    data.Add(pattern, width, 46, 2, false);
                }
            }

            return data;
        }
    }

    // Steps of 1 keep every coefficient, so the samples come back.
    [Theory]
    [MemberData(nameof(Images))]
    public void Decode_ImageWrittenWithStepsOfOne_GivesItsSamples(string pattern, int width, int height, int tileCount, bool hasMap)
    {
        ushort[] samples = Create(pattern, width, height);
        CRawQuantizer quantizer = hasMap
            ? new(null, Enumerable.Repeat((8, 0), 10).ToArray(), CRawQuantizer.CreateMap(width, height, (x, y) => 0))
            : CRawQuantizer.None;

        Assert.Equal(samples, Decode(CRawWriter.Write(samples, width, tileCount, quantizer), width, height, tileCount, hasMap));
    }

    public static TheoryData<string, int, int> Quantizers
    {
        get
        {
            var data = new TheoryData<string, int, int>();
            foreach (string name in new[] { "camera", "low band", "camera map", "map of large steps", "scales", "steps below one" })
            {
                // The planes have 45 and 47 rows, and 24 and 23 rows of the finest level: the map's last row stands for two.
                data.Add(name, 100, 90);
                data.Add(name, 74, 94);
            }

            return data;
        }
    }

    // The expected mosaic comes from a second, simple inverse of the wavelet and the steps of CRawQuantizer.
    [Theory]
    [MemberData(nameof(Quantizers))]
    public void Decode_QuantizedCoefficients_GivesTheirSamples(string name, int width, int height)
    {
        var random = new Random(703);
        int limit = name switch { "map of large steps" => 76, "steps below one" => 10, _ => 30 };
        int[][] map = CRawQuantizer.CreateMap(width, height, (_, _) => random.Next(limit));
        CRawQuantizer quantizer = name switch
        {
            "camera" => CRawQuantizer.Camera,
            "low band" => CRawQuantizer.Fixed(13, 8, 9, 10, 11, 12, 14, 15, 17, 79),
            "scales" => new(null, [(5, 0), (3, 5), (7, 0), (40, 100), (0, 300), (0, 0), (256, 0), (1, 1), (9, 2), (1, 0)], map),
            _ => CRawQuantizer.CameraWithMap(map),
        };
        int[][][] bands = RandomBands(random, width / 2, height / 2, 4);

        AssertDecodes(bands, quantizer, width, height);
    }

    // Entry 48. Coefficients of 19 bits raise K to its limit, and the writer stops there too.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Decode_CoefficientsOf19Bits_LimitsK(bool inLowBand)
    {
        var random = new Random(703);
        int[][][] bands = RandomBands(random, 100, 100, 2);
        foreach (int[] row in bands[inLowBand ? 0 : 9])
        {
            for (int x = 0; x < row.Length; x++)
            {
                row[x] = random.Next(-250_000, 250_001);
            }
        }

        AssertDecodes(bands, CRawQuantizer.None, 200, 200);
    }

    // Entry 50. A coefficient of 1 in HL1 makes a pixel of the step less a quarter of it, which the low-pass samples take.
    [Theory]
    [InlineData(4, 1)]
    [InlineData(10, 2)]
    [InlineData(16, 4)]
    [InlineData(22, 8)]
    [InlineData(26, 12)]
    [InlineData(32, 25)]
    [InlineData(36, 40)]
    [InlineData(37, 45)]
    [InlineData(38, 51)]
    [InlineData(39, 57)]
    [InlineData(40, 64)]
    [InlineData(41, 72)]
    [InlineData(42, 80)]
    [InlineData(77, 9216 / 2)]
    [InlineData(79, 5760)]
    public void Decode_QuantizerParameter_GivesItsStep(int parameter, int step)
    {
        int[][][] bands = EmptyBands(SmallSize / 2, SmallSize / 2);
        bands[7][4][3] = 1;
        int[] parameters = [4, 4, 4, 4, 4, 4, 4, parameter, 4, 4];

        ushort[] mosaic = DecodeFirstPlane(bands, CRawQuantizer.Fixed(parameters));

        Assert.Equal(Zero + step - ((step + 2) >> 2), mosaic[(4 * 2 * 2 * SmallSize) + (((2 * 3) + 1) * 2)]);
    }

    // Entry 65.
    [Theory]
    [InlineData(-8192, 0)]
    [InlineData(-8193, 0)]
    [InlineData(-20000, 0)]
    [InlineData(8191, Max)]
    [InlineData(8192, Max)]
    [InlineData(70000, Max)]
    public void Decode_SampleOutside14Bits_IsClamped(int coefficient, int expected)
    {
        int[][][] bands = EmptyBands(SmallSize / 2, SmallSize / 2);
        foreach (int[] row in bands[0])
        {
            row.AsSpan().Fill(coefficient);
        }

        ushort[] mosaic = DecodeFirstPlane(bands, CRawQuantizer.None);

        Assert.All(Enumerable.Range(0, SmallSize * SmallSize / 4), i => Assert.Equal(expected, mosaic[(i / 16 * 2 * SmallSize) + ((i % 16) * 2)]));
    }

    // Entry 66. The sixth case does not fit in 32 bits, and its low bits alone would be a small number.
    [Theory]
    [InlineData(9, 1 << 19, 8, false)]
    [InlineData(9, (1 << 19) + 1, 8, true)]
    [InlineData(9, -(1 << 19), 8, false)]
    [InlineData(9, -(1 << 19) - 1, 8, true)]
    [InlineData(9, 1 << 20, 1, false)]
    [InlineData(9, 1 << 16, 65535, true)]
    [InlineData(1, 1 << 20, 65535, true)]
    [InlineData(0, 1 << 20, 65535, true)]
    public void Decode_CoefficientTimesStep_IsLimited(int band, int coefficient, int step, bool isInvalid)
    {
        int[][][] bands = EmptyBands(SmallSize / 2, SmallSize / 2);
        bands[band][0][0] = coefficient;
        (int, int)[] scales = Enumerable.Repeat((0, 1), 10).ToArray();
        scales[band] = (0, step);
        byte[] image = Write(bands, new CRawQuantizer(null, scales, CRawQuantizer.CreateMap(SmallSize, SmallSize, (_, _) => 20)));

        if (isInvalid)
        {
            AssertInvalid(image, SmallSize, SmallSize, hasMap: true);
        }
        else
        {
            Assert.Equal(SmallSize * SmallSize, Decode(image, SmallSize, SmallSize, hasMap: true).Length);
        }
    }

    // Each row of the LL band can go above the one before it, so the sum needs a limit too.
    [Fact]
    public void Decode_LowBandThatGrowsWithEachRow_Throws()
    {
        int[][] growing = Enumerable.Range(1, 8).Select(y => Enumerable.Repeat(y * 1_000_000, 8).ToArray()).ToArray();
        int[][][] bands = EmptyBands(64, 64);

        bands[0] = growing.Select((row, y) => y < 4 ? row : growing[3]).ToArray();
        Assert.Equal(128 * 128, Decode(Write(bands, CRawQuantizer.None), 128, 128).Length);

        bands[0] = growing;
        AssertInvalid(Write(bands, CRawQuantizer.None), 128, 128);
    }

    // The largest coefficients in every band. The writer throws if one of its sums overflows.
    [Fact]
    public void Decode_LargestCoefficientsInEveryBand_DoesNotOverflow()
    {
        var random = new Random(703);
        int[][][] bands = EmptyBands(40, 40);
        foreach (int[] row in bands.SelectMany(b => b))
        {
            for (int x = 0; x < row.Length; x++)
            {
                row[x] = random.Next(2) == 0 ? 1 << 18 : -(1 << 18);
            }
        }

        AssertDecodes(bands, CRawQuantizer.Fixed(28, 28, 28, 28, 28, 28, 28, 28, 28, 28), 80, 80);
    }

    // Entry 54: up to 22 zeros are a plain code, and 23 start an escape of 8 bits. K is 0 after a row of equal values.
    [Theory]
    [InlineData(15)]
    [InlineData(22)]
    [InlineData(23)]
    [InlineData(24)]
    [InlineData(40)]
    public void Decode_MapWithALargeDifference_GivesItsSteps(int symbol)
    {
        const int Size = 96;
        int change = symbol % 2 == 0 ? symbol / 2 : -(symbol + 1) / 2;
        int[][] map = CRawQuantizer.CreateMap(Size, Size, (x, y) => y >= 6 && x >= 3 ? 24 + change : 24);

        AssertDecodes(RandomBands(new Random(703), Size / 2, Size / 2, 3), CRawQuantizer.CameraWithMap(map), Size, Size);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(76)]
    [InlineData(127)]
    public void Decode_MapWithAParameterOutsideTheKnownOnes_Throws(int value)
    {
        int[][] map = CRawQuantizer.CreateMap(SmallSize, SmallSize, (x, y) => x == 1 && y == 3 ? value : 20);

        AssertInvalid(Write(EmptyBands(SmallSize / 2, SmallSize / 2), CRawQuantizer.CameraWithMap(map)), SmallSize, SmallSize, hasMap: true);
    }

    [Theory]
    [InlineData(24)]
    [InlineData(64)]
    public void Decode_MapWithMoreZerosThanAnEscape_Throws(int zeros)
    {
        var bits = new CrxWriter.BitWriter();
        bits.Write(1, zeros + 1);
        bits.Write(-1, 32);

        AssertInvalid(ImageOfMap(bits.ToArray()), SmallSize, SmallSize, hasMap: true);
    }

    [Fact]
    public void Decode_MapCutShortOrTooLong_Throws()
    {
        var random = new Random(703);
        byte[] map = CRawWriter.WriteMap(CRawQuantizer.CreateMap(SmallSize, SmallSize, (_, _) => random.Next(70)));
        for (int length = 1; length < map.Length; length++)
        {
            AssertInvalid(ImageOfMap(map[..length]), SmallSize, SmallSize, hasMap: true);
        }

        Assert.Equal(SmallSize * SmallSize, Decode(ImageOfMap(map), SmallSize, SmallSize, hasMap: true).Length);
        AssertInvalid(ImageOfMap([.. map, 0]), SmallSize, SmallSize, hasMap: true);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(9)]
    public void Decode_BandCutShortOrTooLong_Throws(int band)
    {
        int[][][] bands = RandomBands(new Random(703), SmallSize / 2, SmallSize / 2, 9);
        byte[] coded = CRawWriter.WriteBand(bands[band], band == 0);
        for (int length = 1; length < coded.Length; length++)
        {
            AssertInvalid(WithBand(coded[..length]), SmallSize, SmallSize);
        }

        Assert.Equal(SmallSize * SmallSize, Decode(WithBand(coded), SmallSize, SmallSize).Length);
        AssertInvalid(WithBand([.. coded, 0]), SmallSize, SmallSize);

        byte[] WithBand(byte[] data)
        {
            byte[][][] planes = Enumerable.Range(0, 4).Select(_ => bands.Select((b, i) => CRawWriter.WriteBand(b, i == 0)).ToArray()).ToArray();
            planes[2][band] = data;
            return CRawWriter.Assemble(planes, CRawQuantizer.None, null);
        }
    }

    // Entries 32, 36 and 37, and "What is refused".
    [Theory]
    [InlineData(8, 32, 1, false)]
    [InlineData(32, 8, 1, false)]
    [InlineData(8, 32, 1, true)]
    [InlineData(60, 32, 2, false)]
    [InlineData(64, 32, 2, true)]
    [InlineData(96, 32, 3, false)]
    public void Decode_LayoutThatNoSampleHas_IsNotSupported(int width, int height, int tileCount, bool hasMap)
    {
        byte[] image = new byte[1 << 16];

        Assert.Throws<NotSupportedException>(() => Decode(image, width, height, tileCount, hasMap));
    }

    // Entries 34, 35 and 51. The offsets are of a field in the first tile, plane or subband header.
    [Theory]
    [InlineData(false, 9, 0x01)] // The number of the tile.
    [InlineData(false, 20, 0x40)] // The number of the plane.
    [InlineData(false, 32, 0x10)] // The number of the subband.
    [InlineData(false, 33, 0x20)] // The quantizer parameter: 4 becomes 0.
    [InlineData(false, 32, 0x04)] // The quantizer parameter: 4 becomes 132.
    [InlineData(true, 10, 0x80)] // The flags of the tile.
    [InlineData(true, 19, 0x01)] // The low half of the padding field of the map.
    [InlineData(true, 28, 0x08)] // The flags of the plane.
    [InlineData(true, 40, 0x10)] // The number of the subband.
    [InlineData(true, 41, 0x01)] // The scale of the step: 65536.
    [InlineData(true, 45, 0x01)] // The offset of the step: 65536 and more.
    [InlineData(true, 51, 0x01)] // The low half of the padding field of the subband.
    public void Decode_HeaderWithUnknownFlags_IsNotSupported(bool hasMap, int offset, int bits)
    {
        byte[] image = WriteNoise(SmallSize, SmallSize, hasMap);
        image[offset] ^= (byte)bits;

        Assert.Throws<NotSupportedException>(() => Decode(image, SmallSize, SmallSize, hasMap: hasMap));
    }

    // Entries 50 and 51.
    [Theory]
    [InlineData(3)]
    [InlineData(80)]
    public void Decode_QuantizerParameterWithoutAKnownStep_IsNotSupported(int parameter)
    {
        byte[] image = Write(EmptyBands(SmallSize / 2, SmallSize / 2), CRawQuantizer.Fixed([.. Enumerable.Repeat(parameter, CRawWriter.BandCount)]));

        Assert.Throws<NotSupportedException>(() => Decode(image, SmallSize, SmallSize));
    }

    [Theory]
    [InlineData(false, 0)] // A marker.
    [InlineData(false, 7)] // The length of the tile.
    [InlineData(false, 19)] // The length of a plane.
    [InlineData(false, 31)] // The length of a subband.
    [InlineData(false, 543)] // The padding after the headers.
    [InlineData(true, 0)]
    [InlineData(true, 7)]
    [InlineData(true, 15)] // The length of the map.
    [InlineData(true, 27)]
    [InlineData(true, 39)]
    [InlineData(true, 871)]
    public void Decode_HeadersThatDisagree_Throws(bool hasMap, int offset)
    {
        byte[] image = WriteNoise(SmallSize, SmallSize, hasMap);
        image[offset] ^= 8;

        AssertInvalid(image, SmallSize, SmallSize, hasMap: hasMap);
    }

    // Lengths near 2^32 in the headers of a small file.
    [Theory]
    [InlineData(false, 28)]
    [InlineData(true, 36)]
    [InlineData(true, 12)]
    public void Decode_HugeLengthInAHeader_ThrowsBeforeAnythingIsAllocated(bool hasMap, int offset)
    {
        byte[] image = WriteNoise(SmallSize, SmallSize, hasMap);
        image.AsSpan(offset, 4).Fill(0xFF);

        AssertAllocatesNothing(image, SmallSize, SmallSize, hasMap);
    }

    // A few hundred bytes cannot make a large buffer unless they can hold that many rows.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_BandsTooShortForTheirRows_ThrowsBeforeAnythingIsAllocated(bool hasMap)
        => AssertAllocatesNothing(Write(EmptyBands(16, 16), hasMap ? FlatMap(SmallSize, SmallSize) : CRawQuantizer.None), 4096, 65534, hasMap);

    // A row of zeros takes two bits. So these bands fill 4096 rows, and have more than one bit for each of 7000.
    [Fact]
    public void Decode_FlatBands_DecodeOnlyForTheRowsThatTheyCanHold()
    {
        int[][][] bands = EmptyBands(16, 2048);
        byte[] image = Write(bands, CRawQuantizer.None);

        Assert.Equal(bands[0].Length * 2 / 8, CRawWriter.WriteBand(bands[0], isLow: true).Length);
        Assert.Equal(32 * 4096, Decode(image, 32, 4096).Length);
        AssertAllocatesNothing(image, 32, 7000, hasMap: false);
    }

    // Every value of the map takes at least one bit.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Decode_MapTooShortForItsValues_ThrowsBeforeAnythingIsAllocated(int length)
        => AssertAllocatesNothing(ImageOfMap(new byte[length]), SmallSize, SmallSize, hasMap: true);

    // Beyond the file, its map and the mosaic, a plane needs some rows and not its area.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_TallImage_KeepsAFewRowsOnly(bool hasMap)
    {
        const int Width = 64;
        const int Height = 4096;
        byte[] image = Write(EmptyBands(Width / 2, Height / 2), hasMap ? FlatMap(Width, Height) : CRawQuantizer.None);
        var allocator = new TestMemoryAllocator();
        allocator.EnableNonThreadSafeLogging();

        Decode(image, Width, Height, 1, hasMap, new Configuration { MemoryAllocator = allocator, MaxDegreeOfParallelism = 1 });

        long rows = allocator.AllocationLog.Where(a => a.ElementType == typeof(int)).Sum(a => (long)a.Length);
        Assert.InRange(rows, 1, 4 * 20 * Width);
        long others = allocator.AllocationLog.Where(a => a.ElementType != typeof(int)).Sum(a => (long)a.LengthInBytes);
        Assert.InRange(others, 1, image.Length + (Width * Height * (2 + (1 / 32.0))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_CanceledWhileItRuns_Throws(bool hasMap)
    {
        byte[] image = WriteNoise(64, 256, hasMap);
        using var source = new CancellationTokenSource();
        var allocator = new CancelingAllocator(source);
        var configuration = new Configuration { MemoryAllocator = allocator, MaxDegreeOfParallelism = 1 };

        Assert.ThrowsAny<OperationCanceledException>(
            () => CrxDecoder.Decode(configuration, new MemoryStream(image), Image(image.Length, 64, 256, 1, hasMap), source.Token));
    }

    // Damage at any place gives samples or one of the exceptions that broken input may give.
    [Theory]
    [InlineData("noise", 1, false)]
    [InlineData("bursts", 1, true)]
    [InlineData("flat", 2, false)]
    public void Decode_AnyBitChanged_DecodesOrThrowsAnAllowedException(string pattern, int tileCount, bool hasMap)
    {
        int width = 32 * tileCount;
        ushort[] samples = Create(pattern, width, 20);
        byte[] image = CRawWriter.Write(samples, width, tileCount, hasMap ? FlatMap(width, 20) : CRawQuantizer.Camera);
        int headers = CRawWriter.HeadersLength(tileCount, hasMap);
        for (int bit = 0; bit < image.Length * 8; bit++)
        {
            byte[] changed = (byte[])image.Clone();
            changed[bit / 8] ^= (byte)(0x80 >> (bit % 8));

            Exception exception = Record.Exception(() => Decode(changed, width, 20, tileCount, hasMap));

            Assert.True(exception is null or InvalidImageContentException || (exception is NotSupportedException && bit / 8 < headers), $"Bit {bit}: {exception}");
        }
    }

    private static CRawQuantizer FlatMap(int width, int height)
        => CRawQuantizer.CameraWithMap(CRawQuantizer.CreateMap(width, height, (_, _) => 24));

    private static byte[] WriteNoise(int width, int height, bool hasMap)
        => CRawWriter.Write(Create("noise", width, height), width, 1, hasMap ? FlatMap(width, height) : CRawQuantizer.None);

    private static ushort[] Create(string pattern, int width, int height)
    {
        var random = new Random(703);
        ushort[] samples = new ushort[width * height];
        for (int i = 0; i < samples.Length; i++)
        {
            int x = (i % width) / 2;
            int y = i / width / 2;
            samples[i] = (ushort)(pattern switch
            {
                "flat" => 512,
                "noise" => random.Next(Max + 1),
                "extremes" => random.Next(2) * Max,
                _ => ((x / 9) + (y / 7)) % 2 == 0 ? 512 : random.Next(500, 3000),
            });
        }

        return samples;
    }

    private static int[][][] EmptyBands(int width, int height)
        => CRawWriter.GetBandSizes(width, height).Select(s => Enumerable.Range(0, s.Height).Select(_ => new int[s.Width]).ToArray()).ToArray();

    // Long runs of zeros and dense parts, as the bands of a photo have.
    private static int[][][] RandomBands(Random random, int width, int height, int size)
    {
        int[][][] bands = EmptyBands(width, height);
        for (int band = 0; band < bands.Length; band++)
        {
            for (int y = 0; y < bands[band].Length; y++)
            {
                int[] row = bands[band][y];
                for (int x = 0; x < row.Length; x++)
                {
                    bool isDense = ((x / 12) + (y / 5)) % 2 == 0;
                    row[x] = band switch
                    {
                        0 => random.Next(-2000, 2000),
                        _ when random.Next(isDense ? 2 : 30) == 0 => random.Next(-size, size + 1),
                        _ => 0,
                    };
                }
            }
        }

        return bands;
    }

    private static byte[] Write(int[][][] bands, CRawQuantizer quantizer) => CRawWriter.Write([bands, bands, bands, bands], quantizer);

    private static byte[] ImageOfMap(byte[] map)
    {
        byte[][] bands = EmptyBands(SmallSize / 2, SmallSize / 2).Select((b, i) => CRawWriter.WriteBand(b, i == 0)).ToArray();
        return CRawWriter.Assemble([bands, bands, bands, bands], FlatMap(SmallSize, SmallSize), map);
    }

    private static ushort[] DecodeFirstPlane(int[][][] bands, CRawQuantizer quantizer)
    {
        int[][][] empty = EmptyBands(SmallSize / 2, SmallSize / 2);
        return Decode(CRawWriter.Write([bands, empty, empty, empty], quantizer), SmallSize, SmallSize, hasMap: quantizer.HasMap);
    }

    private static void AssertDecodes(int[][][] bands, CRawQuantizer quantizer, int width, int height)
    {
        int[][] plane = CRawWriter.Synthesize(bands.Select((rows, band) => rows.Select((row, y) => row.Select((v, x) => v * quantizer.GetStep(band, x, y)).ToArray()).ToArray()).ToArray());
        ushort[] expected = new ushort[width * height];
        for (int i = 0; i < expected.Length; i++)
        {
            expected[i] = (ushort)Math.Clamp(plane[i / width / 2][(i % width) / 2] + Zero, 0, Max);
        }

        Assert.Equal(expected, Decode(Write(bands, quantizer), width, height, hasMap: quantizer.HasMap));
    }

    private static Cr3RawImage Image(int length, int width, int height, int tileCount, bool hasMap)
        => new(
            new Size(width, height),
            new Size(width / tileCount, height),
            14,
            CfaPattern.Rggb,
            3,
            hasMap ? CrxForm.QuantizerMap : CrxForm.FixedQuantizer,
            CRawWriter.HeadersLength(tileCount, hasMap),
            new Cr3Range(0, length));

    private static ushort[] Decode(byte[] image, int width, int height, int tileCount = 1, bool hasMap = false, Configuration configuration = null)
    {
        using Buffer2D<ushort> mosaic = CrxDecoder.Decode(
            configuration ?? Configuration.Default,
            new MemoryStream(image),
            Image(image.Length, width, height, tileCount, hasMap),
            CancellationToken);
        return Enumerable.Range(0, height).SelectMany(y => mosaic.DangerousGetRowSpan(y).ToArray()).ToArray();
    }

    private static void AssertInvalid(byte[] image, int width, int height, bool hasMap = false)
        => Assert.Throws<InvalidImageContentException>(() => Decode(image, width, height, hasMap: hasMap));

    private static void AssertAllocatesNothing(byte[] image, int width, int height, bool hasMap)
    {
        var allocator = new TestMemoryAllocator();
        allocator.EnableNonThreadSafeLogging();

        Assert.Throws<InvalidImageContentException>(() => Decode(image, width, height, 1, hasMap, new Configuration { MemoryAllocator = allocator }));

        Assert.Empty(allocator.AllocationLog);
    }

    /// <summary>
    /// Cancels when the rows of the map or of a plane are allocated, after the first check of the token.
    /// </summary>
    private sealed class CancelingAllocator(CancellationTokenSource source) : TestMemoryAllocator
    {
        public override System.Buffers.IMemoryOwner<T> Allocate<T>(int length, AllocationOptions options = AllocationOptions.None)
        {
            if (typeof(T) == typeof(int))
            {
                source.Cancel();
            }

            return base.Allocate<T>(length, options);
        }
    }
}
