// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

[Trait("Format", "Cr2")]
public class Cr2MosaicTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> CommittedMosaicIds => MosaicIds(Cr2Tier.Committed);

    public static TheoryData<string> FetchedMosaicIds => MosaicIds(Cr2Tier.Fetched);

    public static TheoryData<string> CommittedIds => Cr2Corpus.Ids(Cr2Tier.Committed);

    public static TheoryData<string> FetchedIds => Cr2Corpus.Ids(Cr2Tier.Fetched);

    [Theory]
    [MemberData(nameof(CommittedMosaicIds))]
    public Task RawMosaic_CommittedSample_MatchesExpectedHashAndSpots(string id) => AssertMosaicMatchesExpectedAsync(id);

    [Theory]
    [MemberData(nameof(FetchedMosaicIds))]
    public Task RawMosaic_FetchedSample_MatchesExpectedHashAndSpots(string id) => AssertMosaicMatchesExpectedAsync(id);

    [Theory]
    [MemberData(nameof(CommittedIds))]
    public Task Identify_CommittedSample_GivesTheSensorSize(string id) => AssertIdentifyGivesSensorSizeAsync(id);

    [Theory]
    [MemberData(nameof(FetchedIds))]
    public Task Identify_FetchedSample_GivesTheSensorSize(string id) => AssertIdentifyGivesSensorSizeAsync(id);

    [Theory]
    [InlineData("eos-40d-sraw2")]
    [InlineData("eos-50d-mraw")]
    public async Task RawMosaic_SRawOrMRawSample_IsNotSupportedAndNamesTheTargetsThatAre(string id)
    {
        string path = await Cr2Corpus.GetFileAsync(Cr2Corpus.Get(id), CancellationToken);
        using FileStream stream = File.OpenRead(path);

        NotSupportedException exception = Assert.Throws<NotSupportedException>(
            () => new Cr2Decoder { Target = Cr2DecodeTarget.RawMosaic }.Decode<L16>(Configuration.Default, stream, CancellationToken));

        Assert.Contains(nameof(Cr2DecodeTarget.Developed), exception.Message);
        Assert.Contains(nameof(Cr2DecodeTarget.EmbeddedPreview), exception.Message);
        Assert.DoesNotContain("yet", exception.Message);
    }

    // The CFA pattern is named from the active area's top-left photosite. The tag in these four files is
    // [Red,Green][Green,Blue] from the sensor's top-left photosite, and each active area starts on an odd
    // row and an even column, so the block there reads green, blue, red, green.
    [Theory]
    [InlineData("eos-20d", 12)]
    [InlineData("eos-350d", 12)]
    [InlineData("eos-1000d", 12)]
    [InlineData("eos-40d", 14)]
    public void RawMosaic_CommittedSample_HasTheActiveAreaPatternAndWhiteLevel(string id, int bits)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);
        JsonElement exif = Cr2Corpus.LoadExpected(sample).Exif;
        using FileStream file = File.OpenRead(Cr2Corpus.GetCommittedPath(sample));
        using var stream = new BufferedReadStream(Configuration.Default, file);

        using RawMosaic mosaic = new Cr2DecoderCore(Configuration.Default).DecodeMosaic(stream, CancellationToken);

        Assert.Equal(new Size(SensorInfo(exif, "SensorWidth"), SensorInfo(exif, "SensorHeight")), new Size(mosaic.Samples.Width, mosaic.Samples.Height));
        Assert.Equal(SensorInfo(exif, "SensorLeftBorder"), mosaic.ActiveArea.Left);
        Assert.Equal(SensorInfo(exif, "SensorTopBorder"), mosaic.ActiveArea.Top);
        Assert.Equal(SensorInfo(exif, "SensorRightBorder"), mosaic.ActiveArea.Right - 1);
        Assert.Equal(SensorInfo(exif, "SensorBottomBorder"), mosaic.ActiveArea.Bottom - 1);
        Assert.Equal(1, mosaic.ActiveArea.Top & 1);
        Assert.Equal(0, mosaic.ActiveArea.Left & 1);
        Assert.Equal(CfaPattern.Gbrg, mosaic.Pattern);
        Assert.Equal((1 << bits) - 1, mosaic.WhiteLevel);
    }

    // The fetched samples whose active area clips below the bit depth: the lowest of the per-place spikes.
    // The others show no spike and keep 2^bits - 1.
    [Theory]
    [InlineData("eos-450d", 16086)]
    [InlineData("eos-50d", 13141)]
    [InlineData("eos-5d-mark-iii", 15463)]
    [InlineData("eos-7d-mark-ii", 13583)]
    [InlineData("eos-1d-mark-iii", 16383)]
    [InlineData("eos-800d", 16383)]
    [InlineData("eos-5d-mark-iv", 16383)]
    [InlineData("eos-5d-mark-iv-dpr", 16383)]
    [InlineData("powershot-g12", 4095)]
    public async Task RawMosaic_FetchedSample_HasTheDetectedWhiteLevel(string id, int whiteLevel)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);
        string path = await Cr2Corpus.GetFileAsync(sample, CancellationToken);
        using FileStream file = File.OpenRead(path);
        using var stream = new BufferedReadStream(Configuration.Default, file);

        using RawMosaic mosaic = new Cr2DecoderCore(Configuration.Default).DecodeMosaic(stream, CancellationToken);

        Assert.Equal(whiteLevel, mosaic.WhiteLevel);
    }

    // eos-40d never clips in its active area, so the level is the bit depth. 2^bits - 1 is also what the
    // metadata says when the mosaic is not read.
    [Theory]
    [InlineData("eos-20d", 4095)]
    [InlineData("eos-350d", 4095)]
    [InlineData("eos-1000d", 4095)]
    [InlineData("eos-40d", 16383)]
    public void RawMosaic_CommittedSampleWithoutClipping_KeepsTheBitDepthLimitInTheMetadata(string id, int whiteLevel)
    {
        using Image<L16> image = new Cr2Decoder { Target = Cr2DecodeTarget.RawMosaic }.Decode<L16>(Configuration.Default, new MemoryStream(Cr2FileEditor.Load(id).Bytes), CancellationToken);

        Assert.Equal(whiteLevel, image.Metadata.GetCr2Metadata().WhiteLevel);
    }

    [Fact]
    public async Task RawMosaic_ClippedFetchedSample_HasTheDetectedWhiteLevelInTheMetadata()
    {
        string path = await Cr2Corpus.GetFileAsync(Cr2Corpus.Get("eos-50d"), CancellationToken);
        using FileStream stream = File.OpenRead(path);

        using Image<L16> image = new Cr2Decoder { Target = Cr2DecodeTarget.RawMosaic }.Decode<L16>(Configuration.Default, stream, CancellationToken);

        Assert.Equal(13141, image.Metadata.GetCr2Metadata().WhiteLevel);
    }

    private static TheoryData<string> MosaicIds(Cr2Tier tier)
        => new(Cr2Corpus.Samples.Where(s => s.Tier == tier && s.Variant.Kind == Cr2Kind.Raw).Select(s => s.Id));

    private static async Task AssertMosaicMatchesExpectedAsync(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);
        Cr2Mosaic expected = Cr2Corpus.LoadExpected(sample).Mosaic;
        string path = await Cr2Corpus.GetFileAsync(sample, CancellationToken);

        using FileStream stream = File.OpenRead(path);
        using Image<L16> image = new Cr2Decoder { Target = Cr2DecodeTarget.RawMosaic }.Decode<L16>(Configuration.Default, stream, CancellationToken);

        Assert.Equal(expected.Width, image.Width);
        Assert.Equal(expected.Height, image.Height);
        Assert.All(expected.Spots, spot => Assert.Equal(spot.Value, image[spot.X, spot.Y].PackedValue));
        Assert.Equal(expected.Sha256, Sha256OfLittleEndianSamples(image));
    }

    private static async Task AssertIdentifyGivesSensorSizeAsync(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);
        JsonElement exif = Cr2Corpus.LoadExpected(sample).Exif;
        string path = await Cr2Corpus.GetFileAsync(sample, CancellationToken);

        using var stream = new StripGuardStream(File.OpenRead(path), RawStripOffset(exif));
        IImageInfo info = new Cr2Decoder { Target = Cr2DecodeTarget.RawMosaic }.Identify(Configuration.Default, stream, CancellationToken);

        Assert.Equal(SensorInfo(exif, "SensorWidth"), info.Width);
        Assert.Equal(SensorInfo(exif, "SensorHeight"), info.Height);

        stream.Position = 0;
        IImageInfo developed = new Cr2Decoder().Identify(Configuration.Default, stream, CancellationToken);

        Assert.Equal(SensorInfo(exif, "SensorRightBorder") - SensorInfo(exif, "SensorLeftBorder") + 1, developed.Width);
        Assert.Equal(SensorInfo(exif, "SensorBottomBorder") - SensorInfo(exif, "SensorTopBorder") + 1, developed.Height);
        Assert.Equal(48, developed.PixelType.BitsPerPixel);
    }

    private static int SensorInfo(JsonElement exif, string name) => exif.GetProperty("Canon:" + name).GetInt32();

    // ExifTool numbers the directories as the file chains them, so IFD3 is the raw image. A Dual Pixel RAW
    // file has a second raw strip, which lies after the first.
    private static long RawStripOffset(JsonElement exif) => exif.GetProperty("IFD3:StripOffsets").GetInt64();

    private static string Sha256OfLittleEndianSamples(Image<L16> image)
    {
        Assert.True(BitConverter.IsLittleEndian);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                hash.AppendData(MemoryMarshal.AsBytes(accessor.GetRowSpan(y)));
            }
        });

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>
    /// A read-only stream that fails the test when a read reaches the raw strip.
    /// </summary>
    private sealed class StripGuardStream : Stream
    {
        private readonly Stream inner;

        private readonly long stripOffset;

        public StripGuardStream(Stream inner, long stripOffset)
        {
            this.inner = inner;
            this.stripOffset = stripOffset;
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => this.inner.Length;

        public override long Position
        {
            get => this.inner.Position;
            set => this.inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            // A buffered reader may read ahead of what it was asked for, so only the strip's interior counts.
            Assert.False(this.inner.Position >= this.stripOffset + (1 << 16), "Identify read the raw strip.");
            return this.inner.Read(buffer, offset, count);
        }

        public override long Seek(long offset, SeekOrigin origin) => this.inner.Seek(offset, origin);

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this.inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
