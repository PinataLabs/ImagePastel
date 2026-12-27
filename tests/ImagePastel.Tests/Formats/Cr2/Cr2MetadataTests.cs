// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// Compares what the decoder reads with the exiftool JSON that <c>build/cr2-corpus.py</c> committed.
/// </summary>
[Trait("Format", "Cr2")]
public class Cr2MetadataTests
{
    // The black levels are measured on the masked photosites, and exiftool's AverageBlackLevel is the
    // camera's own figure: the two differ by up to 2.5 counts on the samples.
    private const float BlackLevelTolerance = 3;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> CommittedIds => Cr2Corpus.Ids(Cr2Tier.Committed);

    public static TheoryData<string> FetchedIds => Cr2Corpus.Ids(Cr2Tier.Fetched);

    public static TheoryData<string> CommittedMosaicIds => MosaicIds(Cr2Tier.Committed);

    public static TheoryData<string> FetchedMosaicIds => MosaicIds(Cr2Tier.Fetched);

    [Theory]
    [MemberData(nameof(CommittedIds))]
    public Task Identify_CommittedSample_MatchesExiftool(string id) => AssertIdentifyMatchesExiftoolAsync(id);

    [Theory]
    [MemberData(nameof(FetchedIds))]
    public Task Identify_FetchedSample_MatchesExiftool(string id) => AssertIdentifyMatchesExiftoolAsync(id);

    [Theory]
    [MemberData(nameof(CommittedMosaicIds))]
    public Task Decode_CommittedSample_MeasuresTheBlackLevelExiftoolReports(string id) => AssertBlackLevelMatchesExiftoolAsync(id);

    [Theory]
    [MemberData(nameof(FetchedMosaicIds))]
    public Task Decode_FetchedSample_MeasuresTheBlackLevelExiftoolReports(string id) => AssertBlackLevelMatchesExiftoolAsync(id);

    [Theory]
    [MemberData(nameof(CommittedIds))]
    public Task EmbeddedPreview_CommittedSample_MatchesExpectedHashAndSize(string id) => AssertPreviewMatchesExpectedAsync(id);

    [Theory]
    [MemberData(nameof(FetchedIds))]
    public Task EmbeddedPreview_FetchedSample_MatchesExpectedHashAndSize(string id) => AssertPreviewMatchesExpectedAsync(id);

    [Theory]
    [MemberData(nameof(CommittedIds))]
    public async Task Decode_IgnoreMetadata_DropsExifAndXmpButFillsCr2Metadata(string id)
    {
        string path = await Cr2Corpus.GetFileAsync(Cr2Corpus.Get(id), CancellationToken);
        byte[] bytes = await File.ReadAllBytesAsync(path, CancellationToken);

        foreach (Cr2DecodeTarget target in Enum.GetValues<Cr2DecodeTarget>())
        {
            if (target != Cr2DecodeTarget.EmbeddedPreview && Cr2Corpus.Get(id).Variant.Kind != Cr2Kind.Raw)
            {
                continue;
            }

            var decoder = new Cr2Decoder { Target = target, IgnoreMetadata = true };
            IImageInfo info = decoder.Identify(Configuration.Default, new MemoryStream(bytes), CancellationToken);
            using Image image = decoder.Decode(Configuration.Default, new MemoryStream(bytes), CancellationToken);

            foreach (ImageMetadata metadata in new[] { info.Metadata, image.Metadata })
            {
                Assert.Null(metadata.ExifProfile);
                Assert.Null(metadata.XmpProfile);
                Assert.NotEqual(default, metadata.GetCr2Metadata().SensorSize);
                Assert.Equal(Cr2WhiteBalanceSource.AsShot, metadata.GetCr2Metadata().WhiteBalanceSource);
            }
        }
    }

    [Fact]
    public void Decode_ExifProfile_HoldsTheRawMakerNoteAndMakeAndModel()
    {
        using Image<L16> image = Decode("eos-40d");

        ExifProfile exif = image.Metadata.ExifProfile;

        Assert.Equal("Canon", exif.GetValue(ExifTag.Make).Value);
        Assert.Equal("Canon EOS 40D", exif.GetValue(ExifTag.Model).Value);
        Assert.NotEmpty(exif.GetValue(ExifTag.MakerNote).Value);
    }

    [Theory]
    [InlineData(Cr2DecodeTarget.Developed)]
    [InlineData(Cr2DecodeTarget.EmbeddedPreview)]
    [InlineData(Cr2DecodeTarget.RawMosaic)]
    public void ExifProfile_DoesNotSayHowTheFileStoresThePreview(Cr2DecodeTarget target)
    {
        byte[] bytes = Cr2FileEditor.Load("eos-350d").Bytes;
        var decoder = new Cr2Decoder { Target = target };

        IImageInfo info = decoder.Identify(Configuration.Default, new MemoryStream(bytes), CancellationToken);
        using Image image = decoder.Decode(Configuration.Default, new MemoryStream(bytes), CancellationToken);

        ExifTag[] storage = { ExifTag.ImageWidth, ExifTag.ImageLength, ExifTag.BitsPerSample, ExifTag.Compression, ExifTag.StripOffsets, ExifTag.StripByteCounts };
        Assert.All(new[] { info.Metadata, image.Metadata }, metadata =>
        {
            Assert.DoesNotContain(metadata.ExifProfile.Values, value => storage.Contains(value.Tag));
            Assert.NotNull(metadata.ExifProfile.GetValue(ExifTag.Orientation));
        });
    }

    // The 40D's ExifVersion is four bytes in its entry. Giving it the XMP tag makes a tag the XMP
    // profile reads: the decoder keeps the bytes whatever they hold.
    [Fact]
    public void Decode_XmpTag_GivesAnXmpProfileUnlessMetadataIsIgnored()
    {
        Cr2FileEditor file = Cr2FileEditor.Load("eos-40d");
        int exifDirectory = (int)file.ReadUInt32(file.EntryOffset(file.DirectoryOffset(0), 0x8769) + 8);
        file.SetUInt16(file.EntryOffset(exifDirectory, 0x9000), 0x02BC);

        using Image kept = new Cr2Decoder { Target = Cr2DecodeTarget.EmbeddedPreview }.Decode(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);
        using Image ignored = new Cr2Decoder { Target = Cr2DecodeTarget.EmbeddedPreview, IgnoreMetadata = true }.Decode(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);

        Assert.NotNull(kept.Metadata.XmpProfile);
        Assert.Null(ignored.Metadata.XmpProfile);
    }

    [Fact]
    public void Decode_ColorDataOfAnUnknownVersion_FallsBackWithoutAnException()
    {
        Cr2FileEditor file = Cr2FileEditor.Load("eos-40d");
        file.SetUInt16(file.ColorData, 99);

        using Image<L16> image = Decode(file);

        Cr2Metadata metadata = image.Metadata.GetCr2Metadata();
        Assert.Equal(Cr2WhiteBalanceSource.Fallback, metadata.WhiteBalanceSource);
        Assert.Equal(Vector3.One, metadata.AsShotWhiteBalance);
    }

    // The 350D's ColorData has no version, and is told apart by its 582 values.
    [Fact]
    public void Decode_ColorDataOfAnUnknownLength_FallsBackWithoutAnException()
    {
        Cr2FileEditor file = Cr2FileEditor.Load("eos-350d");
        file.SetUInt32(file.ColorDataEntry + 4, 100);

        using Image<L16> image = Decode(file);

        Assert.Equal(Cr2WhiteBalanceSource.Fallback, image.Metadata.GetCr2Metadata().WhiteBalanceSource);
    }

    [Fact]
    public void Decode_ColorDataTagOfAnotherType_FallsBack()
    {
        Cr2FileEditor file = Cr2FileEditor.Load("eos-40d");
        file.SetUInt16(file.ColorDataEntry + 2, 4);

        using Image<L16> image = Decode(file);

        Assert.Equal(Cr2WhiteBalanceSource.Fallback, image.Metadata.GetCr2Metadata().WhiteBalanceSource);
    }

    [Fact]
    public void Decode_NoColorData_FallsBack()
    {
        Cr2FileEditor file = Cr2FileEditor.Load("eos-40d");
        file.SetUInt16(file.ColorDataEntry, 0x4002);

        using Image<L16> image = Decode(file);

        Assert.Equal(Cr2WhiteBalanceSource.Fallback, image.Metadata.GetCr2Metadata().WhiteBalanceSource);
    }

    [Fact]
    public void Decode_ColorDataWithAZeroLevel_FallsBack()
    {
        Cr2FileEditor file = Cr2FileEditor.Load("eos-40d");
        file.SetUInt16(file.ColorData + (63 * sizeof(ushort)), 0);

        using Image<L16> image = Decode(file);

        Assert.Equal(Cr2WhiteBalanceSource.Fallback, image.Metadata.GetCr2Metadata().WhiteBalanceSource);
    }

    [Fact]
    public void Cr2Metadata_DeepClone_CopiesEveryField()
    {
        using Image<L16> image = Decode("eos-40d");
        Cr2Metadata original = image.Metadata.GetCr2Metadata();

        var clone = (Cr2Metadata)original.DeepClone();

        Assert.NotSame(original, clone);
        Assert.Equal(original.RawKind, clone.RawKind);
        Assert.Equal(original.SensorSize, clone.SensorSize);
        Assert.Equal(original.ActiveArea, clone.ActiveArea);
        Assert.Equal(original.CfaPattern, clone.CfaPattern);
        Assert.Equal(original.BlackLevels, clone.BlackLevels);
        Assert.Equal(original.WhiteLevel, clone.WhiteLevel);
        Assert.Equal(original.BitsPerSample, clone.BitsPerSample);
        Assert.Equal(original.AsShotWhiteBalance, clone.AsShotWhiteBalance);
        Assert.Equal(original.WhiteBalanceSource, clone.WhiteBalanceSource);
        Assert.Equal(original.ColorMatrixSource, clone.ColorMatrixSource);
    }

    [Theory]
    [MemberData(nameof(CommittedIds))]
    public async Task Identify_EveryTarget_ReportsTheSizeAndPixelTypeThatDecodeReturns(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);
        byte[] bytes = await File.ReadAllBytesAsync(await Cr2Corpus.GetFileAsync(sample, CancellationToken), CancellationToken);

        foreach (Cr2DecodeTarget target in Enum.GetValues<Cr2DecodeTarget>())
        {
            var decoder = new Cr2Decoder { Target = target };
            IImageInfo info = decoder.Identify(Configuration.Default, new MemoryStream(bytes), CancellationToken);

            if (target == Cr2DecodeTarget.RawMosaic && sample.Variant.Kind != Cr2Kind.Raw)
            {
                Assert.Throws<NotSupportedException>(() => decoder.Decode(Configuration.Default, new MemoryStream(bytes), CancellationToken));
                continue;
            }

            using Image image = decoder.Decode(Configuration.Default, new MemoryStream(bytes), CancellationToken);

            Assert.Equal(new Size(image.Width, image.Height), new Size(info.Width, info.Height));
            Assert.Equal(image.PixelType.BitsPerPixel, info.PixelType.BitsPerPixel);
        }
    }

    [Theory]
    [MemberData(nameof(CommittedIds))]
    public async Task EveryTarget_ReportsTheLevelsOnlyWhenItReadsTheRawImage(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);
        byte[] bytes = await File.ReadAllBytesAsync(await Cr2Corpus.GetFileAsync(sample, CancellationToken), CancellationToken);
        Cr2Metadata reference = new Cr2Decoder { Target = Cr2DecodeTarget.EmbeddedPreview }.Identify(Configuration.Default, new MemoryStream(bytes), CancellationToken).Metadata.GetCr2Metadata();

        foreach (Cr2DecodeTarget target in Enum.GetValues<Cr2DecodeTarget>())
        {
            var decoder = new Cr2Decoder { Target = target };
            bool readsRawImage = target != Cr2DecodeTarget.EmbeddedPreview;
            if (target == Cr2DecodeTarget.RawMosaic && sample.Variant.Kind != Cr2Kind.Raw)
            {
                continue;
            }

            using Image image = decoder.Decode(Configuration.Default, new MemoryStream(bytes), CancellationToken);
            IImageInfo info = decoder.Identify(Configuration.Default, new MemoryStream(bytes), CancellationToken);

            foreach (Cr2Metadata metadata in new[] { info.Metadata.GetCr2Metadata(), image.Metadata.GetCr2Metadata() })
            {
                Assert.Equal(reference.RawKind, metadata.RawKind);
                Assert.Equal(reference.SensorSize, metadata.SensorSize);
                Assert.Equal(reference.ActiveArea, metadata.ActiveArea);
                Assert.Equal(reference.CfaPattern, metadata.CfaPattern);
                Assert.Equal(reference.BitsPerSample, metadata.BitsPerSample);
                Assert.Equal(reference.AsShotWhiteBalance, metadata.AsShotWhiteBalance);
                Assert.Equal(reference.WhiteBalanceSource, metadata.WhiteBalanceSource);
                Assert.NotEqual(default, metadata.SensorSize);
                Assert.NotEqual(default, metadata.ActiveArea);
                Assert.NotEqual(0, metadata.BitsPerSample);
            }

            // Identify never reads the raw image, so it leaves the levels unmeasured whatever the target.
            Assert.Null(info.Metadata.GetCr2Metadata().BlackLevels);
            Assert.Null(info.Metadata.GetCr2Metadata().WhiteLevel);
            Assert.Equal(readsRawImage, image.Metadata.GetCr2Metadata().BlackLevels.HasValue);
            Assert.Equal(readsRawImage, image.Metadata.GetCr2Metadata().WhiteLevel.HasValue);
        }
    }

    [Fact]
    public void Cr2Metadata_DeepClone_KeepsUnmeasuredLevelsNull()
    {
        var clone = (Cr2Metadata)new Cr2Metadata().DeepClone();

        Assert.Null(clone.BlackLevels);
        Assert.Null(clone.WhiteLevel);
    }

    [Fact]
    public void EmbeddedPreview_Identify_ReportsThePreviewSize()
    {
        Cr2FileEditor file = Cr2FileEditor.Load("eos-40d");

        IImageInfo info = new Cr2Decoder { Target = Cr2DecodeTarget.EmbeddedPreview }.Identify(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);

        Assert.Equal(new Size(1936, 1288), new Size(info.Width, info.Height));
    }

    private static TheoryData<string> MosaicIds(Cr2Tier tier)
        => new(Cr2Corpus.Samples.Where(s => s.Tier == tier && s.Variant.Kind == Cr2Kind.Raw).Select(s => s.Id));

    private static Image<L16> Decode(string id) => Decode(Cr2FileEditor.Load(id));

    private static Image<L16> Decode(Cr2FileEditor file)
        => new Cr2Decoder { Target = Cr2DecodeTarget.RawMosaic }.Decode<L16>(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);

    private static async Task AssertIdentifyMatchesExiftoolAsync(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);
        JsonElement exif = Cr2Corpus.LoadExpected(sample).Exif;
        string path = await Cr2Corpus.GetFileAsync(sample, CancellationToken);

        using FileStream stream = File.OpenRead(path);
        IImageInfo info = new Cr2Decoder { Target = Cr2DecodeTarget.RawMosaic }.Identify(Configuration.Default, stream, CancellationToken);

        Cr2Metadata metadata = info.Metadata.GetCr2Metadata();
        Cr2RawKind expectedKind = sample.Variant.Kind switch
        {
            Cr2Kind.SRaw => Cr2RawKind.SRaw,
            Cr2Kind.MRaw => Cr2RawKind.MRaw,
            _ => Cr2RawKind.Raw,
        };
        Assert.Equal(expectedKind, metadata.RawKind);
        Assert.Equal(new Size(Int(exif, "Canon:SensorWidth"), Int(exif, "Canon:SensorHeight")), metadata.SensorSize);
        Assert.Equal(
            Rectangle.FromLTRB(Int(exif, "Canon:SensorLeftBorder"), Int(exif, "Canon:SensorTopBorder"), Int(exif, "Canon:SensorRightBorder") + 1, Int(exif, "Canon:SensorBottomBorder") + 1),
            metadata.ActiveArea);
        Assert.Equal(sample.Header.Bits, metadata.BitsPerSample);
        Assert.Null(metadata.BlackLevels);
        Assert.Null(metadata.WhiteLevel);

        // The levels are red, green, green and blue; Canon's multipliers are relative to the greens.
        int[] levels = exif.GetProperty("Canon:WB_RGGBLevelsAsShot").GetString().Split(' ').Select(int.Parse).ToArray();
        float green = (levels[1] + levels[2]) / 2f;
        Assert.Equal(Cr2WhiteBalanceSource.AsShot, metadata.WhiteBalanceSource);
        Assert.Equal(levels[0] / green, metadata.AsShotWhiteBalance.X, 1e-4f);
        Assert.Equal(1f, metadata.AsShotWhiteBalance.Y);
        Assert.Equal(levels[3] / green, metadata.AsShotWhiteBalance.Z, 1e-4f);
        Assert.Equal(Cr2ColorMatrixSource.None, metadata.ColorMatrixSource);

        ExifProfile profile = info.Metadata.ExifProfile;
        Assert.Equal(exif.GetProperty("IFD0:Make").GetString(), profile.GetValue(ExifTag.Make).Value);
        Assert.Equal(exif.GetProperty("IFD0:Model").GetString(), profile.GetValue(ExifTag.Model).Value);
        Assert.Equal(Orientation(exif.GetProperty("IFD0:Orientation").GetString()), profile.GetValue(ExifTag.Orientation).Value);
        Assert.Equal(Int(exif, "ExifIFD:ISO"), profile.GetValue(ExifTag.ISOSpeedRatings).Value[0]);
        Assert.Equal(Double(exif, "ExifIFD:FNumber"), profile.GetValue(ExifTag.FNumber).Value.ToDouble(), 1e-2);
        Assert.Equal(Double(exif, "ExifIFD:ExposureTime"), profile.GetValue(ExifTag.ExposureTime).Value.ToDouble(), 1e-3);
        Assert.Equal(Double(exif, "ExifIFD:FocalLength"), profile.GetValue(ExifTag.FocalLength).Value.ToDouble(), 0.1);
        Assert.Equal(exif.GetProperty("ExifIFD:DateTimeOriginal").GetString(), profile.GetValue(ExifTag.DateTimeOriginal).Value);
    }

    private static async Task AssertBlackLevelMatchesExiftoolAsync(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);
        JsonElement exif = Cr2Corpus.LoadExpected(sample).Exif;
        string path = await Cr2Corpus.GetFileAsync(sample, CancellationToken);

        using FileStream stream = File.OpenRead(path);
        using Image<L16> image = new Cr2Decoder { Target = Cr2DecodeTarget.RawMosaic }.Decode<L16>(Configuration.Default, stream, CancellationToken);

        Vector4 measured = image.Metadata.GetCr2Metadata().BlackLevels.Value;

        // The 20D and 350D name no black level, so the committed JSON has nothing to compare for them.
        string expected = exif.TryGetProperty("Canon:AverageBlackLevel", out JsonElement average) ? average.GetString()
            : exif.TryGetProperty("Canon:PerChannelBlackLevel", out JsonElement perChannel) ? perChannel.GetString()
            : null;
        if (expected is null)
        {
            Assert.InRange(measured.X, 1, 1 << sample.Header.Bits);
            return;
        }

        // The 1000D samples 12 bits, and the 1023 that exiftool reports for it is the 14-bit scale of the camera's
        // table: the masked photosites measure 256, which is 1023 divided by 4.
        float level = expected.Split(' ').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).Average() / (id == "eos-1000d" ? 4 : 1);
        Assert.All(new[] { measured.X, measured.Y, measured.Z, measured.W }, value => Assert.InRange(value, level - BlackLevelTolerance, level + BlackLevelTolerance));
    }

    private static async Task AssertPreviewMatchesExpectedAsync(string id)
    {
        Cr2Sample sample = Cr2Corpus.Get(id);
        Cr2Expected expected = Cr2Corpus.LoadExpected(sample);
        string path = await Cr2Corpus.GetFileAsync(sample, CancellationToken);

        using FileStream file = File.OpenRead(path);
        using var stream = new BufferedReadStream(Configuration.Default, file);
        using (IMemoryOwner<byte> jpeg = Cr2Container.Read(stream, Configuration.Default.MemoryAllocator).ReadPreview(stream, Configuration.Default.MemoryAllocator))
        {
            Assert.Equal(expected.PreviewSha256, Convert.ToHexStringLower(SHA256.HashData(jpeg.Memory.Span)));
        }

        var decoder = new Cr2Decoder { Target = Cr2DecodeTarget.EmbeddedPreview };
        file.Position = 0;
        using Image<Rgb24> image = decoder.Decode<Rgb24>(Configuration.Default, file, CancellationToken);

        Assert.Equal(Int(expected.Exif, "IFD0:ImageWidth"), image.Width);
        Assert.Equal(Int(expected.Exif, "IFD0:ImageHeight"), image.Height);
        Assert.Equal(Cr2WhiteBalanceSource.AsShot, image.Metadata.GetCr2Metadata().WhiteBalanceSource);

        file.Position = 0;
        IImageInfo info = decoder.Identify(Configuration.Default, file, CancellationToken);
        Assert.Equal(new Size(image.Width, image.Height), new Size(info.Width, info.Height));
    }

    private static int Int(JsonElement exif, string name) => exif.GetProperty(name).GetInt32();

    // Numbers are numbers in exiftool's JSON, and fractions and values with units are strings.
    private static double Double(JsonElement exif, string name)
    {
        JsonElement value = exif.GetProperty(name);
        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.GetDouble();
        }

        string text = value.GetString().Split(' ')[0];
        string[] fraction = text.Split('/');
        return fraction.Length == 2
            ? double.Parse(fraction[0], CultureInfo.InvariantCulture) / double.Parse(fraction[1], CultureInfo.InvariantCulture)
            : double.Parse(text, CultureInfo.InvariantCulture);
    }

    // TIFF 6.0 Orientation, as exiftool prints it.
    private static ushort Orientation(string text) => text switch
    {
        "Horizontal (normal)" => 1,
        "Mirror horizontal" => 2,
        "Rotate 180" => 3,
        "Mirror vertical" => 4,
        "Mirror horizontal and rotate 270 CW" => 5,
        "Rotate 90 CW" => 6,
        "Mirror horizontal and rotate 90 CW" => 7,
        "Rotate 270 CW" => 8,
        _ => throw new ArgumentOutOfRangeException(nameof(text), text, null),
    };
}
