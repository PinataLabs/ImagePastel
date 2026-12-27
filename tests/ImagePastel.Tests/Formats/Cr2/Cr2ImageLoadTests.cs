// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// What a user of the library sees when loading a CR2 file.
/// </summary>
[Trait("Format", "Cr2")]
public class Cr2ImageLoadTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> CommittedRawIds => CommittedIds(raw: true);

    public static TheoryData<string> CommittedSmallRawIds => CommittedIds(raw: false);

    public static TheoryData<string> FetchedSmallRawIds
        => new(Cr2Corpus.Samples.Where(s => s.Tier == Cr2Tier.Fetched && s.Variant.Kind != Cr2Kind.Raw).Select(s => s.Id));

    [Theory]
    [MemberData(nameof(CommittedRawIds))]
    public void Load_DefaultConfiguration_GivesTheDevelopedPhoto(string id)
    {
        using Image image = Image.Load(CommittedPath(id), out IImageFormat format);

        Assert.Same(Cr2Format.Instance, format);
        Image<Rgb48> photo = Assert.IsType<Image<Rgb48>>(image);
        Size area = ActiveAreaSize(id);
        Assert.Equal(area, photo.Size());

        IImageInfo info = Image.Identify(CommittedPath(id));
        Assert.Equal(area, new Size(info.Width, info.Height));
        Assert.Equal(48, info.PixelType.BitsPerPixel);
    }

    [Theory]
    [MemberData(nameof(CommittedSmallRawIds))]
    public void Load_SRawOrMRaw_GivesTheDevelopedPhotoAndStillThePreview(string id)
    {
        using Image image = Image.Load(CommittedPath(id), out IImageFormat format);

        Assert.Same(Cr2Format.Instance, format);
        Assert.IsType<Image<Rgb48>>(image);
        Assert.Equal(ActiveAreaSize(id), image.Size());
        Assert.NotEqual(Cr2RawKind.Raw, image.Metadata.GetCr2Metadata().RawKind);

        IImageInfo info = Image.Identify(CommittedPath(id));
        Assert.Equal(ActiveAreaSize(id), new Size(info.Width, info.Height));
        Assert.Equal(48, info.PixelType.BitsPerPixel);

        using Image preview = Image.Load(CommittedPath(id), new Cr2Decoder { Target = Cr2DecodeTarget.EmbeddedPreview });
        Assert.IsType<Image<Rgb24>>(preview);
    }

    [Theory]
    [MemberData(nameof(FetchedSmallRawIds))]
    public async Task Load_FetchedSRawOrMRaw_GivesTheDevelopedPhotoOfTheIdentifiedSize(string id)
    {
        string path = await Cr2Corpus.GetFileAsync(Cr2Corpus.Get(id), CancellationToken);

        using Image image = Image.Load(path);
        IImageInfo info = Image.Identify(path);

        Assert.Equal(ActiveAreaSize(id), image.Size());
        Assert.Equal(image.Size(), new Size(info.Width, info.Height));
        Assert.Equal(Cr2WhiteBalanceSource.AsShot, image.Metadata.GetCr2Metadata().WhiteBalanceSource);
    }

    // The decoder's table and the script's copy of it must not drift apart: the report holds what the script used.
    [Fact]
    public void SRawLayouts_AreThoseThatTheFitReportChecked()
    {
        using JsonDocument report = JsonDocument.Parse(File.ReadAllText(Path.Combine(Cr2Corpus.DirectoryPath, "SRaw", "fit-report.json")));
        JsonElement samples = report.RootElement.GetProperty("samples");

        Assert.Equal(
            Cr2Corpus.Samples.Where(s => s.Variant.Kind != Cr2Kind.Raw).Select(s => s.Id).Order(),
            samples.EnumerateObject().Select(s => s.Name).Order());
        Assert.All(samples.EnumerateObject(), sample =>
        {
            JsonElement conversion = sample.Value.GetProperty("libRawConversion");
            int lumaRows = Cr2Corpus.Get(sample.Name).Variant.Kind == Cr2Kind.MRaw ? 2 : 1;

            Assert.True(Cr2SRawLayout.TryGet(sample.Value.GetProperty("colorDataVersion").GetInt32(), out Cr2SRawLayout layout));
            Assert.Equal(sample.Value.GetProperty("levelsIndex").GetInt32(), layout.LevelsIndex);
            Assert.Equal(conversion.GetProperty("shippedLumaBlack").GetInt32(), layout.LumaBlack);
            Assert.Equal(conversion.GetProperty("shippedChromaZero").GetInt32(), Cr2SRawColor.ChromaMidpoint - (layout.ChromaZeroDropPerLumaRow * lumaRows));
            Assert.Equal(conversion.GetProperty("shippedMatrix").GetString(), layout.Matrix.ToString());
            Assert.Equal(sample.Value.GetProperty("shippedUnclippedWhite").GetInt32(), layout.UnclippedWhite);

            // The report gives the coefficients of the colour differences. That of luma is 1.
            float Shipped(string channel, string difference) => conversion.GetProperty(channel).GetProperty(difference).GetSingle();
            Assert.Equal(
                new[] { "red", "green", "blue" }.SelectMany(channel => new[] { 1, Shipped(channel, "shippedCb"), Shipped(channel, "shippedCr") }),
                Cr2SRawConverter.GetCoefficients(layout.Matrix).ToArray());
        });
    }

    // An sRAW or mRAW file has no mosaic. Its levels are those of its luma: black, and the value at which the
    // camera clipped the highlights, or the reference white above black when it clipped none.
    [Theory]
    [InlineData("eos-40d-sraw2", 512, 512 + 14348)]
    [InlineData("eos-50d-mraw", 0, 12930)]
    public void Developed_LevelsOfSRawOrMRaw_AreThoseOfItsLuma(string id, int black, int white)
    {
        Cr2Metadata metadata = Decode(new Cr2Decoder(), File.ReadAllBytes(CommittedPath(id))).GetCr2Metadata();

        Assert.Equal(new Vector4(black), metadata.BlackLevels);
        Assert.Equal(white, metadata.WhiteLevel);
    }

    [Theory]
    [InlineData(Cr2DecodeTarget.Developed, typeof(Image<Rgb48>))]
    [InlineData(Cr2DecodeTarget.EmbeddedPreview, typeof(Image<Rgb24>))]
    [InlineData(Cr2DecodeTarget.RawMosaic, typeof(Image<L16>))]
    public void Load_WithoutAPixelType_GivesTheTargetsType(Cr2DecodeTarget target, Type expected)
    {
        using Image image = Image.Load(CommittedPath("eos-350d"), new Cr2Decoder { Target = target });

        Assert.IsType(expected, image);
    }

    [Fact]
    public void Save_AsCr2_Throws()
    {
        using var image = new Image<Rgb48>(2, 2);
        using var directory = new TemporaryDirectory();

        Assert.Throws<NotSupportedException>(() => image.Save(Path.Combine(directory.Path, "photo.cr2")));
    }

    [Theory]
    [InlineData("eos-20d", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-350d", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-1000d", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-40d", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-450d", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-50d", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-1d-mark-iii", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-7d-mark-ii", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-5d-mark-iii", Cr2ColorMatrixSource.Model)]
    [InlineData("eos-5d-mark-iv", Cr2ColorMatrixSource.Model)]
    [InlineData("eos-5d-mark-iv-dpr", Cr2ColorMatrixSource.Model)]
    [InlineData("eos-800d", Cr2ColorMatrixSource.SensorSibling)]
    [InlineData("powershot-g12", Cr2ColorMatrixSource.SensorSibling)]
    [InlineData("eos-40d-sraw2", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-50d-mraw", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-50d-sraw2", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-5d-mark-iii-sraw2", Cr2ColorMatrixSource.Model)]
    [InlineData("eos-7d-sraw2", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-60d-sraw2", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-7d-mark-ii-mraw", Cr2ColorMatrixSource.CanonAverage)]
    [InlineData("eos-5ds-sraw2", Cr2ColorMatrixSource.Model)]
    [InlineData("eos-5d-mark-iv-mraw", Cr2ColorMatrixSource.Model)]
    [InlineData("eos-6d-mark-ii-sraw2", Cr2ColorMatrixSource.CanonAverage)]
    public async Task Developed_ColorMatrixSource_IsTheCamerasAndNoneForCameraRgb(string id, Cr2ColorMatrixSource expected)
    {
        byte[] bytes = await File.ReadAllBytesAsync(await Cr2Corpus.GetFileAsync(Cr2Corpus.Get(id), CancellationToken), CancellationToken);
        var cameraRgb = new Cr2Decoder
        {
            Development = new RawDevelopmentOptions { OutputColorSpace = RawOutputColorSpace.CameraRgb, Demosaic = RawDemosaicQuality.Fast },
        };
        var srgb = new Cr2Decoder { Development = new RawDevelopmentOptions { Demosaic = RawDemosaicQuality.Fast } };

        Assert.Equal(expected, Identify(srgb, bytes).GetCr2Metadata().ColorMatrixSource);
        Assert.Equal(expected, Decode(srgb, bytes).GetCr2Metadata().ColorMatrixSource);
        Assert.Equal(Cr2ColorMatrixSource.None, Identify(cameraRgb, bytes).GetCr2Metadata().ColorMatrixSource);
        Assert.Equal(Cr2ColorMatrixSource.None, Decode(cameraRgb, bytes).GetCr2Metadata().ColorMatrixSource);
    }

    // Every committed sample uses the Canon average, which a lost model would give too. So the 40D's Model
    // becomes one with its own matrix, in the same 13 characters.
    [Fact]
    public void Developed_IgnoreMetadata_StillChoosesTheMatrixOfTheModel()
    {
        byte[] bytes = Cr2FileEditor.Load("eos-40d").Bytes;
        int model = bytes.AsSpan().IndexOf("Canon EOS 40D\0"u8);
        Encoding.ASCII.GetBytes("Canon EOS 5DS", bytes.AsSpan(model));

        ImageMetadata metadata = Decode(new Cr2Decoder { IgnoreMetadata = true }, bytes);

        Assert.Null(metadata.ExifProfile);
        Assert.Equal(Cr2ColorMatrixSource.Model, metadata.GetCr2Metadata().ColorMatrixSource);
    }

    [Theory]
    [MemberData(nameof(CommittedRawIds))]
    public void Developed_Levels_AreThoseOfTheRawMosaic(string id)
    {
        byte[] bytes = File.ReadAllBytes(CommittedPath(id));

        Cr2Metadata developed = Decode(new Cr2Decoder(), bytes).GetCr2Metadata();
        Cr2Metadata mosaic = Decode(new Cr2Decoder { Target = Cr2DecodeTarget.RawMosaic }, bytes).GetCr2Metadata();

        Assert.NotNull(developed.BlackLevels);
        Assert.NotNull(developed.WhiteLevel);
        Assert.Equal(mosaic.BlackLevels, developed.BlackLevels);
        Assert.Equal(mosaic.WhiteLevel, developed.WhiteLevel);
    }

    [Theory]
    [InlineData(RawOutputColorSpace.Srgb, false)]
    [InlineData(RawOutputColorSpace.DisplayP3, true)]
    [InlineData(RawOutputColorSpace.CameraRgb, false)]
    public void Developed_IccProfile_IsThereForSpacesThatNeedOne(RawOutputColorSpace space, bool expected)
    {
        var decoder = new Cr2Decoder { Development = new RawDevelopmentOptions { OutputColorSpace = space } };

        ImageMetadata metadata = Decode(decoder, File.ReadAllBytes(CommittedPath("eos-350d")));

        Assert.Equal(expected, metadata.IccProfile is not null);
        Assert.NotNull(metadata.ExifProfile);
    }

    private static ImageMetadata Decode(Cr2Decoder decoder, byte[] bytes)
    {
        using Image image = decoder.Decode(Configuration.Default, new MemoryStream(bytes), CancellationToken);
        return image.Metadata;
    }

    private static ImageMetadata Identify(Cr2Decoder decoder, byte[] bytes)
        => decoder.Identify(Configuration.Default, new MemoryStream(bytes), CancellationToken).Metadata;

    private static string CommittedPath(string id) => Cr2Corpus.GetCommittedPath(Cr2Corpus.Get(id));

    // Canon's SensorInfo borders, as ExifTool read them.
    private static Size ActiveAreaSize(string id)
    {
        JsonElement exif = Cr2Corpus.LoadExpected(Cr2Corpus.Get(id)).Exif;
        int Border(string name) => exif.GetProperty($"Canon:Sensor{name}Border").GetInt32();
        return new Size(Border("Right") - Border("Left") + 1, Border("Bottom") - Border("Top") + 1);
    }

    private static TheoryData<string> CommittedIds(bool raw)
        => new(Cr2Corpus.Samples.Where(s => s.Tier == Cr2Tier.Committed && (s.Variant.Kind == Cr2Kind.Raw) == raw).Select(s => s.Id));

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("cr2").FullName;

        public void Dispose() => Directory.Delete(this.Path, true);
    }
}
