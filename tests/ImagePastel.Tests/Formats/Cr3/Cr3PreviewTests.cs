// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

[Trait("Format", "Cr3")]
public class Cr3PreviewTests
{
    private const int PreviewWidth = 24;
    private const int PreviewHeight = 16;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> JpegIds => new(Cr3Corpus.Samples.Where(s => !s.Variant.HdrPq).Select(s => s.Id));

    public static TheoryData<string> HevcIds => new(Cr3Corpus.Samples.Where(s => s.Variant.HdrPq).Select(s => s.Id));

    [Theory]
    [MemberData(nameof(JpegIds))]
    public async Task Decode_Sample_GivesTheExtractedPreview(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);
        Cr3Preview expected = Cr3Corpus.LoadExpected(sample).Previews.FullSize;
        string path = await Cr3Corpus.GetFileAsync(sample, CancellationToken);
        Configuration configuration = Configuration.CreateDefaultInstance();

        using FileStream stream = File.OpenRead(path);
        Cr3Container container = Cr3Container.Read(stream, CancellationToken);
        using IMemoryOwner<byte> extracted = container.ReadPicture(stream, configuration.MemoryAllocator);
        byte[] bytes = extracted.Memory.ToArray();
        Assert.Equal(expected.Sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)));

        stream.Position = 0;
        using Image<Rgb24> image = new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview }.Decode<Rgb24>(configuration, stream, CancellationToken);
        using Image<Rgb24> jpeg = Image.Load<Rgb24>(configuration, bytes);

        Assert.Equal((expected.Width, expected.Height), (image.Width, image.Height));
        Assert.Equal(Hash(jpeg), Hash(image));
    }

    [Theory]
    [MemberData(nameof(JpegIds))]
    public async Task Preview_Sample_CarriesTheMetadataOfTheCr3(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);
        string path = await Cr3Corpus.GetFileAsync(sample, CancellationToken);
        Configuration configuration = Configuration.CreateDefaultInstance();
        var decoder = new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview };

        using FileStream stream = File.OpenRead(path);
        IImageInfo developed = new Cr3Decoder().Identify(configuration, stream, CancellationToken);
        stream.Position = 0;
        IImageInfo info = decoder.Identify(configuration, stream, CancellationToken);
        stream.Position = 0;
        using Image image = decoder.Decode(configuration, stream, CancellationToken);

        Assert.IsType<Image<Rgb24>>(image);
        Assert.Equal((image.Width, image.Height), (info.Width, info.Height));
        Assert.Equal(24, info.PixelType.BitsPerPixel);
        AssertSameMetadata(developed, image.Metadata);
        AssertSameMetadata(developed, info.Metadata);
    }

    [Theory]
    [MemberData(nameof(HevcIds))]
    public async Task HdrPqSample_PreviewThrowsNotSupported_AndIdentifyWorks(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);
        Cr3ActiveArea expected = Cr3Corpus.LoadExpected(sample).ActiveArea;
        string path = await Cr3Corpus.GetFileAsync(sample, CancellationToken);
        Configuration configuration = Configuration.CreateDefaultInstance();
        var decoder = new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview };

        using FileStream stream = File.OpenRead(path);
        NotSupportedException exception = Assert.Throws<NotSupportedException>(() => decoder.Decode(configuration, stream, CancellationToken));
        Assert.Contains("HEVC", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Cr3DecodeTarget.EmbeddedPreview", exception.Message, StringComparison.Ordinal);

        if (sample.Variant.Kind == Cr3Kind.CRaw)
        {
            stream.Position = 0;
            AssertHevcWithoutAdvice(Assert.Throws<NotSupportedException>(() => new Cr3Decoder().Decode(configuration, stream, CancellationToken)));
        }

        stream.Position = 0;
        IImageInfo info = decoder.Identify(configuration, stream, CancellationToken);
        Assert.Equal((expected.Width, expected.Height), (info.Width, info.Height));
        Assert.NotEmpty(info.Metadata.ExifProfile.Values);
    }

    [Fact]
    public void Decode_DefaultTargetOnACRawFile_ThrowsNotSupportedNamingItAndThePreviewTarget()
    {
        Cr3TestFile file = Cr3TestFile.CreateCRaw();
        file.SetPreview(Jpeg());
        byte[] bytes = file.ToArray();
        var decoder = new Cr3Decoder();

        Assert.Equal(Cr3DecodeTarget.Developed, decoder.Target);
        foreach (Action decode in new Action[]
        {
            () => decoder.Decode(Configuration.CreateDefaultInstance(), new MemoryStream(bytes), CancellationToken),
            () => decoder.Decode<Rgba32>(Configuration.CreateDefaultInstance(), new MemoryStream(bytes), CancellationToken),
        })
        {
            NotSupportedException exception = Assert.Throws<NotSupportedException>(decode);
            Assert.Contains("C-RAW", exception.Message, StringComparison.Ordinal);
            Assert.Contains("Cr3Decoder.Target", exception.Message, StringComparison.Ordinal);
            Assert.Contains("Cr3DecodeTarget.EmbeddedPreview", exception.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(200)]
    [InlineData(-1)]
    public void Decode_DefaultTargetOnACutFile_ThrowsInvalidContent(int length)
    {
        byte[] bytes = Build(Jpeg());
        byte[] cut = bytes.AsSpan(0, length < 0 ? bytes.Length + length : length).ToArray();

        Assert.Throws<InvalidImageContentException>(
            () => new Cr3Decoder().Decode(Configuration.CreateDefaultInstance(), new MemoryStream(cut), CancellationToken));
    }

    [Theory]
    [InlineData("CanonCRM0001/02.09.00/00.00.00", "movie")]
    [InlineData("CanonCR3_001/01.09.00/01.00.00", "burst")]
    public void Decode_MovieOrBurst_SaysWhichItIs(string version, string what)
    {
        var file = Cr3TestFile.Create();
        file.Canon.Child("CNCV").Fields = Encoding.ASCII.GetBytes(version);
        byte[] bytes = file.ToArray();

        foreach (Cr3DecodeTarget target in Enum.GetValues<Cr3DecodeTarget>())
        {
            NotSupportedException exception = Assert.Throws<NotSupportedException>(
                () => new Cr3Decoder { Target = target }.Decode(Configuration.CreateDefaultInstance(), new MemoryStream(bytes), CancellationToken));
            Assert.Contains(what, exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("EmbeddedPreview", exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Decode_DefaultTargetOnACRawFileWithAnHevcPreview_DoesNotAdviseThePreview()
    {
        Cr3TestFile file = Cr3TestFile.CreateCRaw();
        file.PictureTrack.Child("mdia").Child("minf").Child("stbl").Child("stsd").Child("CRAW").Child("JPEG").Type = "HEVC";
        byte[] bytes = file.ToArray();

        AssertHevcWithoutAdvice(Assert.Throws<NotSupportedException>(
            () => new Cr3Decoder().Decode(Configuration.CreateDefaultInstance(), new MemoryStream(bytes), CancellationToken)));
    }

    public static TheoryData<string, bool, bool, bool> DamageCases()
    {
        var cases = new TheoryData<string, bool, bool, bool>();
        foreach (string part in new[] { "CTMD", "CMT1", "CMT2", "CMT3", "CMT4", "XMP" })
        {
            foreach (bool preview in new[] { false, true })
            {
                foreach (bool ignoreMetadata in new[] { false, true })
                {
                    cases.Add(part, preview, ignoreMetadata, false);
                    cases.Add(part, preview, ignoreMetadata, true);
                }
            }
        }

        return cases;
    }

    // Whatever Identify calls invalid, no target may call unsupported.
    [Theory]
    [MemberData(nameof(DamageCases))]
    public void Decode_DamagedMetadata_AgreesWithIdentify(string part, bool preview, bool ignoreMetadata, bool hevc)
    {
        var file = Cr3TestFile.Create();
        Damage(file, part);
        if (hevc)
        {
            Cr3TestFile.Table(file.PictureTrack, "stsd").Child("CRAW").Child("JPEG").Type = "HEVC";
        }

        file.SetRawData(CrxWriter.Write(Cr3TestFile.CreateSamples(), Cr3TestFile.SensorWidth, 1));
        file.SetPreview(Jpeg());
        byte[] bytes = file.ToArray();
        var decoder = new Cr3Decoder { Target = Target(preview), IgnoreMetadata = ignoreMetadata };
        Configuration configuration = Configuration.CreateDefaultInstance();

        Exception identify = Record.Exception(() => decoder.Identify(configuration, new MemoryStream(bytes), CancellationToken));
        Exception decode = Record.Exception(() => decoder.Decode(configuration, new MemoryStream(bytes), CancellationToken).Dispose());

        // IgnoreMetadata leaves the Exif and XMP unread.
        bool invalid = part is "CTMD" or "CMT3" || !ignoreMetadata;
        if (invalid)
        {
            Assert.IsType<InvalidImageContentException>(identify);
            Assert.IsType<InvalidImageContentException>(decode);
        }
        else
        {
            Assert.Null(identify);
            Assert.Equal(preview && hevc ? typeof(NotSupportedException) : null, decode?.GetType());
        }
    }

    [Fact]
    public void Decode_PreviewWithItsOwnMetadata_TakesTheCr3Metadata()
    {
        using var inner = new Image<Rgb24>(PreviewWidth, PreviewHeight);
        inner.Metadata.ExifProfile = new ExifProfile();
        inner.Metadata.ExifProfile.SetValue(ExifTag.Artist, "from the JPEG");

        using Image<Rgb24> image = Decode(Build(Encode(inner)));
        using Image<Rgb24> ignored = Decode(Build(Encode(inner)), new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview, IgnoreMetadata = true });

        Assert.Null(image.Metadata.ExifProfile.GetValue(ExifTag.Artist));
        Assert.Equal(Cr3TestFile.ActiveWidth, image.Metadata.GetCr3Metadata().ActiveArea.Width);
        Assert.Null(ignored.Metadata.ExifProfile);
        Assert.Null(ignored.Metadata.XmpProfile);
        Assert.Equal(Cr3TestFile.ActiveWidth, ignored.Metadata.GetCr3Metadata().ActiveArea.Width);
    }

    [Theory]
    [InlineData(ulong.MaxValue, 16u)]
    [InlineData(1UL << 40, 16u)]
    [InlineData(64UL, uint.MaxValue)]
    [InlineData(64UL, 0u)]
    public void Preview_OutsideTheFile_ThrowsInvalidContent(ulong offset, uint length)
    {
        var file = Cr3TestFile.Create();
        file.SetPreview(Jpeg());
        Cr3TestFile.SetSample(file.PictureTrack, offset, length);
        byte[] bytes = file.ToArray();
        var decoder = new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview };

        Assert.Throws<InvalidImageContentException>(() => Decode(bytes));
        Assert.Throws<InvalidImageContentException>(() => decoder.Identify(Configuration.CreateDefaultInstance(), new MemoryStream(bytes), CancellationToken));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(100)]
    [InlineData(400)]
    public void Decode_PreviewCutShort_ThrowsOnlyTheAllowedExceptions(int length)
        => AssertAllowed(Build(Jpeg().AsSpan(0, length).ToArray()), $"cut to {length}");

    [Fact]
    public void Decode_PreviewThatIsNotAJpeg_ThrowsInvalidContent()
    {
        byte[] bytes = Build(new byte[64]);
        var decoder = new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview };

        Assert.Throws<InvalidImageContentException>(() => Decode(bytes));
        Assert.Throws<InvalidImageContentException>(() => decoder.Identify(Configuration.CreateDefaultInstance(), new MemoryStream(bytes), CancellationToken));
    }

    [Fact]
    public void Decode_AnyByteOfThePreviewChanged_ThrowsOnlyTheAllowedExceptions()
    {
        byte[] jpeg = Jpeg();
        for (int i = 0; i < jpeg.Length; i++)
        {
            foreach (byte value in new byte[] { 0, 0xFF, (byte)(jpeg[i] ^ 0x10) })
            {
                byte[] broken = (byte[])jpeg.Clone();
                broken[i] = value;
                AssertAllowed(Build(broken), $"byte {i} set to {value}");
            }
        }
    }

    [Fact]
    public void Decode_PreviewOverTheAllocationLimit_ThrowsInvalidMemoryOperation()
    {
        byte[] bytes = Build(Jpeg());
        Configuration configuration = Configuration.CreateDefaultInstance();
        configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 1 });
        var file = Cr3TestFile.Create();
        file.SetPreview(new byte[2 << 20]);
        var decoder = new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview };

        Assert.Throws<InvalidMemoryOperationException>(
            () => decoder.Decode(configuration, new MemoryStream(file.ToArray()), CancellationToken));
        decoder.Decode(configuration, new MemoryStream(bytes), CancellationToken).Dispose();
    }

    [Fact]
    public void Decode_PreviewPixelsOverTheAllocationLimit_ThrowsInvalidContentWrappingIt()
    {
        using var large = new Image<Rgb24>(1024, 1024);
        byte[] bytes = Build(Encode(large));
        Configuration configuration = Configuration.CreateDefaultInstance();
        configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 1 });
        var decoder = new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview };

        InvalidImageContentException exception = Assert.Throws<InvalidImageContentException>(
            () => decoder.Decode(configuration, new MemoryStream(bytes), CancellationToken));

        Assert.IsType<InvalidMemoryOperationException>(exception.InnerException);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_Canceled_Throws(bool preview)
    {
        byte[] bytes = Build(Jpeg());
        using var source = new CancellationTokenSource();
        source.Cancel();
        var decoder = new Cr3Decoder { Target = Target(preview) };

        Assert.ThrowsAny<OperationCanceledException>(
            () => decoder.Decode(Configuration.CreateDefaultInstance(), new MemoryStream(bytes), source.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_PreviewOrRefusedCRaw_DoesNotReadTheRawImage(bool preview)
    {
        const int RawLength = 8 << 20;
        byte[] jpeg = Jpeg();
        Cr3TestFile file = Cr3TestFile.CreateCRaw();
        byte[] data = new byte[RawLength + jpeg.Length];
        jpeg.CopyTo(data, 0);
        file.SetPreview(data);
        long start = file.ToArray().Length - data.Length;
        Cr3TestFile.SetSample(file.PictureTrack, (ulong)start, (uint)jpeg.Length);
        Cr3TestFile.SetSample(file.RawTrack, (ulong)(start + jpeg.Length), RawLength);
        using var stream = new CountingStream(file.ToArray());

        Exception exception = Record.Exception(
            () => new Cr3Decoder { Target = Target(preview) }.Decode(Configuration.CreateDefaultInstance(), stream, CancellationToken).Dispose());

        Assert.Equal(!preview, exception is NotSupportedException);
        Assert.InRange(stream.BytesRead, 1, RawLength / 8);
    }

    // XMP is stored as it is, so only its length can make it invalid.
    private static void Damage(Cr3TestFile file, string part)
    {
        if (part == "XMP")
        {
            Cr3TestFile.Box xmp = file.Top.Single(b => b.Fields.AsSpan().StartsWith(Cr3TestFile.XmpUuid));
            xmp.Fields = Cr3TestFile.XmpUuid.Concat(new byte[(16 << 20) + 1]).ToArray();
            return;
        }

        byte[] target = part == "CTMD" ? file.TimedSample.Fields : file.Canon.Child(part).Fields;
        target.AsSpan(0, 4).Fill(0xFF);
    }

    private static Cr3DecodeTarget Target(bool preview)
        => preview ? Cr3DecodeTarget.EmbeddedPreview : Cr3DecodeTarget.Developed;

    private static void AssertHevcWithoutAdvice(NotSupportedException exception)
    {
        Assert.Contains("C-RAW", exception.Message, StringComparison.Ordinal);
        Assert.Contains("HEVC", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Identify", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("EmbeddedPreview", exception.Message, StringComparison.Ordinal);
    }

    private static byte[] Jpeg()
    {
        using var image = new Image<Rgb24>(PreviewWidth, PreviewHeight);
        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                Span<Rgb24> row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    row[x] = new Rgb24((byte)(x * 10), (byte)(y * 15), (byte)(x * y));
                }
            }
        });

        return Encode(image);
    }

    private static byte[] Encode(Image<Rgb24> image)
    {
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream, new JpegEncoder());
        return stream.ToArray();
    }

    private static byte[] Build(byte[] preview)
    {
        var file = Cr3TestFile.Create();
        file.SetPreview(preview);
        return file.ToArray();
    }

    private static Image<Rgb24> Decode(byte[] bytes, Cr3Decoder decoder = null)
        => (decoder ?? new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview })
            .Decode<Rgb24>(Configuration.CreateDefaultInstance(), new MemoryStream(bytes), CancellationToken);

    private static void AssertAllowed(byte[] bytes, string what)
    {
        var decoder = new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview };
        Exception identify = Record.Exception(() => decoder.Identify(Configuration.CreateDefaultInstance(), new MemoryStream(bytes), CancellationToken));
        Exception decode = Record.Exception(() => Decode(bytes).Dispose());

        foreach (Exception exception in new[] { identify, decode })
        {
            Assert.True(
                exception is null or InvalidImageContentException or InvalidMemoryOperationException,
                $"Preview {what} threw {exception}");
        }
    }

    private static void AssertSameMetadata(IImageInfo expected, ImageMetadata actual)
    {
        Assert.Equal(
            expected.Metadata.ExifProfile.Values.Select(v => (v.Tag, v.ToString())),
            actual.ExifProfile.Values.Select(v => (v.Tag, v.ToString())));
        Assert.Equal(expected.Metadata.XmpProfile.ToByteArray(), actual.XmpProfile.ToByteArray());

        Cr3Metadata a = expected.Metadata.GetCr3Metadata();
        Cr3Metadata b = actual.GetCr3Metadata();
        Assert.Equal(
            (a.RawKind, a.SensorSize, a.ActiveArea, a.CfaPattern, a.BitsPerSample, a.AsShotWhiteBalance, a.WhiteBalanceSource, a.BlackLevels),
            (b.RawKind, b.SensorSize, b.ActiveArea, b.CfaPattern, b.BitsPerSample, b.AsShotWhiteBalance, b.WhiteBalanceSource, b.BlackLevels));
    }

    private static string Hash(Image<Rgb24> image)
    {
        byte[] pixels = new byte[image.Width * image.Height * 3];
        image.CopyPixelDataTo(pixels);
        return Convert.ToHexStringLower(SHA256.HashData(pixels));
    }

    private sealed class CountingStream : MemoryStream
    {
        public CountingStream(byte[] bytes)
            : base(bytes, false)
        {
        }

        public long BytesRead { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = base.Read(buffer, offset, count);
            this.BytesRead += read;
            return read;
        }
    }
}
