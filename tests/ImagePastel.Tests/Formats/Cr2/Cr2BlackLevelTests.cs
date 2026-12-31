// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Canon;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

[Trait("Format", "Cr2")]
public class Cr2BlackLevelTests
{
    // A 40x24 sensor with the active area from (12, 5) to (35, 20).
    private const int Width = 40;
    private const int Height = 24;
    private const int Left = 12;
    private const int Top = 5;
    private const ushort Lit = 5000;

    private static readonly ushort[] BlackByPlace = { 100, 110, 120, 130 };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> FetchedMosaicIds
        => new(Cr2Corpus.Samples.Where(s => s.Tier == Cr2Tier.Fetched && s.Variant.Kind == Cr2Kind.Raw).Select(s => s.Id));

    // The top border of this sample is not all black: rows 0 to 2 have means near 8200, 3265 and 1049.
    [Fact]
    public void RawMosaic_Eos40d_BlackLevelIsNear1024AtEveryCfaPlace()
    {
        using RawMosaic mosaic = DecodeMosaic(Cr2Corpus.GetCommittedPath(Cr2Corpus.Get("eos-40d")));

        AssertBlackLevel(1024, mosaic.BlackLevel);
    }

    // The 20D and 1000D levels are the border means in tests/Images/Input/Cr2/README.md. The 350D's is the
    // mean of its masked columns.
    [Theory]
    [InlineData("eos-20d", 128)]
    [InlineData("eos-350d", 257)]
    [InlineData("eos-1000d", 256)]
    public void RawMosaic_CommittedSample_BlackLevelIsTheMaskedBorderLevel(string id, int expected)
    {
        using RawMosaic mosaic = DecodeMosaic(Cr2Corpus.GetCommittedPath(Cr2Corpus.Get(id)));

        AssertBlackLevel(expected, mosaic.BlackLevel);
    }

    // The camera records its own black level on these bodies, which ExifTool reads from ColorData.
    [Theory]
    [MemberData(nameof(FetchedMosaicIds))]
    public async Task RawMosaic_FetchedSample_BlackLevelAgreesWithTheCamera(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);
        JsonElement exif = Cr2Corpus.LoadExpected(sample).Exif;
        string recorded = exif.TryGetProperty("Canon:PerChannelBlackLevel", out JsonElement perChannel)
            ? perChannel.GetString()
            : exif.GetProperty("Canon:AverageBlackLevel").GetString();
        string path = await Cr2Corpus.GetFileAsync(sample, CancellationToken);

        using RawMosaic mosaic = DecodeMosaic(path);

        AssertBlackLevel(recorded.Split(' ').Average(int.Parse), mosaic.BlackLevel);
    }

    [Fact]
    public void Measure_BorderWithLitColumnsAndBrightRows_GivesTheMaskedLevelOfEachCfaPlace()
    {
        CanonSensorInfo sensorInfo = SensorInfo();
        using Buffer2D<ushort> samples = CreateSensor(sensorInfo.ActiveArea);

        // The two columns next to the active area receive light, and so do the rows above it.
        Fill(samples, new Rectangle(Left - 4, 0, 4, Height), Lit);
        Fill(samples, new Rectangle(0, 0, Width, 3), 9000);

        CfaBlackLevel blackLevel = CanonBlackLevel.Measure(samples, sensorInfo);

        Assert.Equal(new float[] { 100, 110, 120, 130 }, new[] { blackLevel.TopLeft, blackLevel.TopRight, blackLevel.BottomLeft, blackLevel.BottomRight });
    }

    [Fact]
    public void Measure_BlackMaskNamedByTheCamera_UsesOnlyTheMask()
    {
        CanonSensorInfo sensorInfo = SensorInfo(blackMask: new Rectangle(4, Top, 4, 16));
        using Buffer2D<ushort> samples = CreateSensor(sensorInfo.ActiveArea);
        Fill(samples, new Rectangle(0, 0, 4, Height), Lit);
        Fill(samples, new Rectangle(8, 0, 4, Height), Lit);

        CfaBlackLevel blackLevel = CanonBlackLevel.Measure(samples, sensorInfo);

        Assert.Equal(new float[] { 100, 110, 120, 130 }, new[] { blackLevel.TopLeft, blackLevel.TopRight, blackLevel.BottomLeft, blackLevel.BottomRight });
    }

    [Fact]
    public void Measure_NoMaskedColumns_IsZero()
    {
        CanonSensorInfo sensorInfo = SensorInfo(left: 0);
        using Buffer2D<ushort> samples = CreateSensor(sensorInfo.ActiveArea);

        CfaBlackLevel blackLevel = CanonBlackLevel.Measure(samples, sensorInfo);

        Assert.Equal(new float[4], new[] { blackLevel.TopLeft, blackLevel.TopRight, blackLevel.BottomLeft, blackLevel.BottomRight });
    }

    private static void AssertBlackLevel(double expected, CfaBlackLevel actual)
    {
        const double Tolerance = 2;
        Assert.InRange(actual.TopLeft, expected - Tolerance, expected + Tolerance);
        Assert.InRange(actual.TopRight, expected - Tolerance, expected + Tolerance);
        Assert.InRange(actual.BottomLeft, expected - Tolerance, expected + Tolerance);
        Assert.InRange(actual.BottomRight, expected - Tolerance, expected + Tolerance);
    }

    private static RawMosaic DecodeMosaic(string path)
    {
        using FileStream file = File.OpenRead(path);
        using var stream = new BufferedReadStream(Configuration.Default, file);
        return new Cr2DecoderCore(Configuration.Default).DecodeMosaic(stream, CancellationToken);
    }

    private static CanonSensorInfo SensorInfo(int left = Left, Rectangle blackMask = default)
    {
        ushort[] values = new ushort[CanonSensorInfo.MaxValueCount];
        values[1] = Width;
        values[2] = Height;
        values[5] = (ushort)left;
        values[6] = Top;
        values[7] = 35;
        values[8] = 20;
        if (blackMask.Width > 0)
        {
            values[9] = (ushort)blackMask.Left;
            values[10] = (ushort)blackMask.Top;
            values[11] = (ushort)(blackMask.Right - 1);
            values[12] = (ushort)(blackMask.Bottom - 1);
        }

        return CanonSensorInfo.Parse(values);
    }

    /// <summary>
    /// Creates a sensor whose every photosite outside the active area holds the black level of its place in
    /// the CFA block, counted from the active area's top-left.
    /// </summary>
    private static Buffer2D<ushort> CreateSensor(Rectangle activeArea)
    {
        Buffer2D<ushort> samples = Configuration.Default.MemoryAllocator.Allocate2D<ushort>(Width, Height);
        for (int y = 0; y < Height; y++)
        {
            Span<ushort> row = samples.DangerousGetRowSpan(y);
            for (int x = 0; x < Width; x++)
            {
                row[x] = BlackByPlace[CfaPosition.IndexOf(y - activeArea.Top, x - activeArea.Left)];
            }
        }

        Fill(samples, activeArea, 3000);
        return samples;
    }

    private static void Fill(Buffer2D<ushort> samples, Rectangle area, ushort value)
    {
        for (int y = area.Top; y < area.Bottom; y++)
        {
            samples.DangerousGetRowSpan(y).Slice(area.Left, area.Width).Fill(value);
        }
    }
}
