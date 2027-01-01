// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

/// <summary>
/// What a user of the library sees when loading a CR3 file.
/// </summary>
[Trait("Format", "Cr3")]
public class Cr3ImageLoadTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> SampleIds => Cr3Corpus.Ids();

    [Theory]
    [MemberData(nameof(SampleIds))]
    public async Task Load_Sample_GivesTheDevelopedPhotoWithTheMetadataOfIdentify(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);
        string path = await Cr3Corpus.GetFileAsync(sample, CancellationToken);
        Cr3Expected expected = Cr3Corpus.LoadExpected(sample);

        using Image image = Image.Load(path, out IImageFormat format);
        IImageInfo info = Image.Identify(path);

        Assert.Same(Cr3Format.Instance, format);
        Assert.IsType<Image<Rgb48>>(image);
        Assert.Equal(new Size(expected.ActiveArea.Width, expected.ActiveArea.Height), image.Size());
        Assert.Equal((image.Width, image.Height, 48), (info.Width, info.Height, info.PixelType.BitsPerPixel));
        Assert.Equal(info.Metadata.ExifProfile.ToByteArray(), image.Metadata.ExifProfile.ToByteArray());
        Assert.Equal(expected.Values.Orientation, image.Metadata.ExifProfile.GetValue(ExifTag.Orientation).Value);
        Assert.Equal(info.Metadata.XmpProfile.Data, image.Metadata.XmpProfile.Data);

        Cr3Metadata cr3 = image.Metadata.GetCr3Metadata();
        Cr3Metadata identified = info.Metadata.GetCr3Metadata();
        Cr3ColorMatrixSource source = id switch
        {
            _ when id.StartsWith("eos-r8-", StringComparison.Ordinal) => Cr3ColorMatrixSource.SensorSibling,
            _ when id.StartsWith("eos-r", StringComparison.Ordinal) => Cr3ColorMatrixSource.Model,
            _ => Cr3ColorMatrixSource.CanonAverage,
        };
        Assert.Equal(source, cr3.ColorMatrixSource);
        Assert.Equal(source, identified.ColorMatrixSource);
        Assert.Equal(Cr3WhiteBalanceSource.AsShot, cr3.WhiteBalanceSource);
        Assert.Equal(identified.BlackLevels, cr3.BlackLevels);
        Assert.Equal(16383, cr3.WhiteLevel);
        Assert.Null(identified.WhiteLevel);
    }

    // With steps of 1 a C-RAW image has the samples of the lossless one, so nothing in the photo may differ.
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    public void Load_CRawFileWithTheSamplesOfALosslessFile_GivesTheSamePhoto(int tileCount, bool hasMap)
    {
        ushort[] samples = Cr3TestFile.CreateSamples();
        byte[] craw = Cr3TestFile.CreateCRaw(samples, tileCount, hasMap).ToArray();
        byte[] lossless = Cr3TestFile.CreateLossless(samples, tileCount).ToArray();
        var fast = new RawDevelopmentOptions { Demosaic = RawDemosaicQuality.Fast, ExposureEv = 1, OutputColorSpace = RawOutputColorSpace.DisplayP3 };

        Assert.Equal(Pixels(lossless), Pixels(craw));
        Assert.Equal(Pixels(lossless, fast), Pixels(craw, fast));
        Cr3Metadata expected = DecodeMetadata(new Cr3Decoder(), lossless).GetCr3Metadata();
        Cr3Metadata actual = DecodeMetadata(new Cr3Decoder(), craw).GetCr3Metadata();
        Assert.Equal(Cr3RawKind.CRaw, actual.RawKind);
        actual.RawKind = expected.RawKind;
        Assert.Equivalent(expected, actual);
    }

    [Fact]
    public void Load_CRawFileWithAnHevcPreview_Develops()
    {
        ushort[] samples = Cr3TestFile.CreateSamples();
        Cr3TestFile file = Cr3TestFile.CreateCRaw(samples);
        Cr3TestFile.Table(file.PictureTrack, "stsd").Child("CRAW").Child("JPEG").Type = "HEVC";

        Assert.Equal(Pixels(Cr3TestFile.CreateLossless(samples).ToArray()), Pixels(file.ToArray()));
    }

    // docs/cr3/crx.md, entry 51.
    [Theory]
    [InlineData(3)]
    [InlineData(80)]
    public void Load_CRawFileWithAQuantizerParameterThatIsNotKnown_NamesIt(int parameter)
    {
        Cr3TestFile file = Cr3TestFile.CreateCRaw(Cr3TestFile.CreateSamples());
        Span<byte> field = file.Top[^2].Fields.AsSpan(32, 4);
        uint padding = BinaryPrimitives.ReadUInt32BigEndian(field) & 0x7FFFF;
        BinaryPrimitives.WriteUInt32BigEndian(field, ((uint)parameter << 19) | padding);

        NotSupportedException exception = Assert.Throws<NotSupportedException>(() => Image.Load(file.ToArray()));

        Assert.Contains($"quantizer parameter {parameter},", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Decode_CameraRgb_UsesNoColorMatrix()
    {
        var decoder = new Cr3Decoder { Development = new RawDevelopmentOptions { OutputColorSpace = RawOutputColorSpace.CameraRgb } };
        byte[] bytes = Lossless().ToArray();

        Assert.Equal(Cr3ColorMatrixSource.None, Identify(decoder, bytes).ColorMatrixSource);
        Assert.Equal(Cr3ColorMatrixSource.None, DecodeMetadata(decoder, bytes).GetCr3Metadata().ColorMatrixSource);
    }

    [Fact]
    public void Decode_Preview_HasNoWhiteLevelAndNoColorMatrix()
    {
        using var jpeg = new MemoryStream();
        using (var preview = new Image<Rgb24>(24, 16))
        {
            preview.SaveAsJpeg(jpeg);
        }

        Cr3TestFile file = Lossless();
        file.SetPreview(jpeg.ToArray());

        Cr3Metadata cr3 = DecodeMetadata(new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview }, file.ToArray()).GetCr3Metadata();

        Assert.Equal(Cr3ColorMatrixSource.None, cr3.ColorMatrixSource);
        Assert.Null(cr3.WhiteLevel);
        Assert.Equal(new Vector4(501, 502, 503, 504), cr3.BlackLevels);
    }

    // The EOS R has a matrix of its own, so a lost model shows as the average.
    [Theory]
    [InlineData(false, Cr3ColorMatrixSource.Model)]
    [InlineData(true, Cr3ColorMatrixSource.CanonAverage)]
    public void Decode_IgnoreMetadata_StillChoosesTheMatrixOfTheModelWhenItCanBeRead(bool broken, Cr3ColorMatrixSource expected)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(Cr3Corpus.DirectoryPath, Cr3Corpus.Get("eos-r-raw").FileName));
        if (broken)
        {
            bytes.AsSpan(bytes.AsSpan().IndexOf("CMT1"u8) + 4, 4).Fill(0xFF);
        }

        var decoder = new Cr3Decoder { IgnoreMetadata = true, Development = new RawDevelopmentOptions { Demosaic = RawDemosaicQuality.Fast } };
        ImageMetadata metadata = DecodeMetadata(decoder, bytes);

        Assert.Null(metadata.ExifProfile);
        Assert.Null(metadata.XmpProfile);
        Assert.Equal(expected, metadata.GetCr3Metadata().ColorMatrixSource);
        Assert.Equal(expected, Identify(decoder, bytes).ColorMatrixSource);
    }

    [Theory]
    [InlineData(RawOutputColorSpace.Srgb, false)]
    [InlineData(RawOutputColorSpace.DisplayP3, true)]
    [InlineData(RawOutputColorSpace.CameraRgb, false)]
    public void Decode_IccProfile_IsThereForSpacesThatNeedOne(RawOutputColorSpace space, bool expected)
    {
        ImageMetadata metadata = DecodeMetadata(new Cr3Decoder { Development = new RawDevelopmentOptions { OutputColorSpace = space } }, Lossless().ToArray());

        Assert.Equal(expected, metadata.IccProfile is not null);
        Assert.NotNull(metadata.ExifProfile);
    }

    public static TheoryData<string> ChangedOptions => ["exposure", "white balance", "highlights", "demosaic", "color space"];

    [Theory]
    [MemberData(nameof(ChangedOptions))]
    public void Decode_ChangedOption_ChangesTheImage(string option)
    {
        ushort[] samples = Cr3TestFile.CreateSamples();
        for (int i = 0; i < samples.Length; i++)
        {
            // A row block that clips in green only, for the highlight modes.
            int row = i / Cr3TestFile.SensorWidth;
            bool green = ((row ^ i) & 1) == 1;
            samples[i] = i % Cr3TestFile.SensorWidth >= 4 && row is > 20 and < 28 && green ? (ushort)16383 : samples[i];
        }

        byte[] bytes = Cr3TestFile.CreateLossless(samples).ToArray();
        RawDevelopmentOptions development = option switch
        {
            "exposure" => new RawDevelopmentOptions { ExposureEv = -1 },
            "white balance" => new RawDevelopmentOptions { WhiteBalance = RawWhiteBalance.Custom, CustomWhiteBalance = new Vector3(1, 1, 3) },
            "highlights" => new RawDevelopmentOptions { Highlights = RawHighlightMode.Preserve },
            "demosaic" => new RawDevelopmentOptions { Demosaic = RawDemosaicQuality.Fast },
            _ => new RawDevelopmentOptions { OutputColorSpace = RawOutputColorSpace.LinearSrgb },
        };

        Assert.Equal(Pixels(bytes), Pixels(bytes, null));
        Assert.NotEqual(Pixels(bytes), Pixels(bytes, development));
    }

    [Fact]
    public void Decode_CustomWhiteBalanceWithoutMultipliers_ThrowsArgumentException()
    {
        var decoder = new Cr3Decoder { Development = new RawDevelopmentOptions { WhiteBalance = RawWhiteBalance.Custom } };

        Assert.Throws<ArgumentException>(() => DecodeMetadata(decoder, Lossless().ToArray()));
    }

    // The samples lie as the sensor read them, and Exif says how to turn them, as for CR2.
    [Fact]
    public void Load_RotatedPhoto_KeepsTheSensorsOrientationUntilAutoOrient()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Canon.Child("CMT1").Fields = Cr3TestFile.InlineBlock((0x0112, 3, 1, 6));
        file.SetRawData(CrxWriter.Write(Cr3TestFile.CreateSamples(), Cr3TestFile.SensorWidth, 1));

        using Image image = Image.Load(file.ToArray());

        Assert.Equal((Cr3TestFile.ActiveWidth, Cr3TestFile.ActiveHeight), (image.Width, image.Height));
        image.Mutate(x => x.AutoOrient());
        Assert.Equal((Cr3TestFile.ActiveHeight, Cr3TestFile.ActiveWidth), (image.Width, image.Height));
    }

    [Fact]
    public void Load_DualPixelFile_DevelopsTheFirstImage()
    {
        ushort[] first = Cr3TestFile.CreateSamples();
        ushort[] second = first.Reverse().ToArray();

        byte[] dual = Pixels(Cr3TestFile.CreateDualPixel(first, second).ToArray());

        Assert.Equal(Pixels(Cr3TestFile.CreateLossless(first).ToArray()), dual);
        Assert.NotEqual(Pixels(Cr3TestFile.CreateLossless(second).ToArray()), dual);
    }

    [Fact]
    public void Decode_WithoutKnownColorData_ReportsTheMeasuredBlackLevel()
    {
        Cr3TestFile file = Lossless();
        file.TimedTrack.Child("mdia").Child("minf").Child("stbl").Child("stsd").Boxes.Single().Type = "free";
        byte[] bytes = file.ToArray();

        Assert.Null(Identify(new Cr3Decoder(), bytes).BlackLevels);
        Assert.Equal(new Vector4(511, 512, 513, 514), DecodeMetadata(new Cr3Decoder(), bytes).GetCr3Metadata().BlackLevels);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_CutOrChangedRawImage_ThrowsOnlyTheAllowedExceptions(bool isCRaw)
    {
        Cr3TestFile file = isCRaw ? Cr3TestFile.CreateCRaw(Cr3TestFile.CreateSamples(), 1, CRawQuantizer.Camera) : Lossless();
        byte[] bytes = file.ToArray();
        int length = file.Top[^2].Fields.Length;
        int start = bytes.Length - 8 - file.Top[^1].Fields.Length - length;
        var random = new Random(692);
        for (int i = 0; i < 400; i++)
        {
            byte[] broken = (byte[])bytes.Clone();
            int position = start + random.Next(length);
            if (i % 4 == 0)
            {
                Array.Resize(ref broken, position);
            }
            else
            {
                broken[position] ^= (byte)(1 << random.Next(8));
            }

            Exception exception = Record.Exception(() => DecodeMetadata(new Cr3Decoder(), broken));

            Assert.True(
                exception is null or InvalidImageContentException or InvalidMemoryOperationException or NotSupportedException,
                $"Byte {position}: {exception}");
            Assert.True(i % 4 != 0 || exception is InvalidImageContentException, $"Cut at {position}: {exception}");
        }
    }

    // One buffer above the limit is enough: the mosaic of the EOS R6 alone has 42 MB.
    [Theory]
    [InlineData("eos-r6-raw")]
    [InlineData("eos-r6-craw")]
    public void Load_OverTheAllocationLimit_ThrowsInvalidMemoryOperation(string id)
    {
        string path = Path.Combine(Cr3Corpus.DirectoryPath, Cr3Corpus.Get(id).FileName);
        Configuration configuration = Configuration.CreateDefaultInstance();
        configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 32 });

        Assert.Throws<InvalidMemoryOperationException>(() => Image.Load(configuration, path));
    }

    [Theory]
    [InlineData("eos-r6-raw")]
    [InlineData("eos-r6-craw")]
    public void Load_CanceledAfterTheRawDataIsRead_Throws(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);
        Cr3Track raw = Cr3Corpus.LoadExpected(sample).Boxes.Tracks.Single(t => t.Cmp1 is not null && t.Cmp1.Width > 2000);
        byte[] bytes = File.ReadAllBytes(Path.Combine(Cr3Corpus.DirectoryPath, sample.FileName));
        using var source = new CancellationTokenSource();
        using var stream = new CancelingStream(bytes, raw.SampleOffset + raw.SampleLength, source);

        Assert.ThrowsAny<OperationCanceledException>(() => new Cr3Decoder().Decode(Configuration.Default, stream, source.Token));
        Assert.True(source.IsCancellationRequested);
    }

    private static Cr3TestFile Lossless() => Cr3TestFile.CreateLossless(Cr3TestFile.CreateSamples());

    private static byte[] Pixels(byte[] bytes) => Pixels(bytes, new RawDevelopmentOptions());

    private static byte[] Pixels(byte[] bytes, RawDevelopmentOptions development)
    {
        using Image<Rgb48> image = new Cr3Decoder { Development = development }.Decode<Rgb48>(Configuration.Default, new MemoryStream(bytes), CancellationToken);
        byte[] pixels = new byte[image.Width * image.Height * 6];
        image.CopyPixelDataTo(pixels);
        return pixels;
    }

    private static ImageMetadata DecodeMetadata(Cr3Decoder decoder, byte[] bytes)
    {
        using Image image = decoder.Decode(Configuration.Default, new MemoryStream(bytes), CancellationToken);
        return image.Metadata;
    }

    private static Cr3Metadata Identify(Cr3Decoder decoder, byte[] bytes)
        => decoder.Identify(Configuration.Default, new MemoryStream(bytes), CancellationToken).Metadata.GetCr3Metadata();

    private sealed class CancelingStream(byte[] bytes, long position, CancellationTokenSource source) : MemoryStream(bytes, false)
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = base.Read(buffer, offset, count);
            if (this.Position >= position)
            {
                source.Cancel();
            }

            return read;
        }
    }
}
