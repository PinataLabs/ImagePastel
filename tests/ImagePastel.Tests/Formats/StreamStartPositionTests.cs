// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Bmp;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Formats.Ico;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Cr3;
using PinataLabs.ImagePastel.Tests.Formats.Ico;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats;

/// <summary>
/// A file loads the same from any position in a stream, and the data before it is not read.
/// </summary>
public class StreamStartPositionTests
{
    private const long PastInt32 = 3L << 30;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    // 2^31 is the first position past int, and an int holds 2^32 as 0 and 2^32 + 13 as 13.
    private static readonly long[] AllStarts = { 13, int.MaxValue, 1L << 31, PastInt32, 1L << 32, (1L << 32) + 13 };

    public static TheoryData<long> Starts => new(AllStarts);

    public static TheoryData<string, long> FormatCases()
    {
        var cases = new TheoryData<string, long>();
        foreach (IImageFormat format in Configuration.Default.ImageFormats)
        {
            foreach (long start in AllStarts)
            {
                cases.Add(format.Name, start);
            }
        }

        return cases;
    }

    public static TheoryData<string, long> BmpCases()
    {
        var cases = new TheoryData<string, long>();
        foreach (long start in new[] { 13, PastInt32 })
        {
            foreach (string file in new[]
            {
                TestImages.Bmp.Bit1,
                TestImages.Bmp.Bit4,
                TestImages.Bmp.Pal8Offset,
                TestImages.Bmp.Bit16,
                TestImages.Bmp.Rgb16565pal,
                TestImages.Bmp.Rgb24LargePalette,
                TestImages.Bmp.Bit32Rgba,
                TestImages.Bmp.Rgb32bf,
                TestImages.Bmp.CoreHeader,
                TestImages.Bmp.WinBmpv2,
                TestImages.Bmp.V5Header,
                TestImages.Bmp.LessThanFullSizedPalette,
                TestImages.Bmp.Os2BitmapArray,
                TestImages.Bmp.RLE4,
                TestImages.Bmp.RLE8,
                TestImages.Bmp.RLE24,
            })
            {
                cases.Add(file, start);
            }
        }

        return cases;
    }

    public static TheoryData<string, string, long> RawCases()
    {
        var cases = new TheoryData<string, string, long>();
        foreach (long start in new[] { 13, PastInt32 })
        {
            foreach (string target in Enum.GetNames<Cr2DecodeTarget>())
            {
                cases.Add("eos-350d.cr2", target, start);
            }

            foreach (string target in Enum.GetNames<Cr3DecodeTarget>())
            {
                cases.Add("synthetic.cr3", target, start);
                cases.Add("synthetic-craw.cr3", target, start);
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(FormatCases))]
    public Task EveryFormat_LoadsTheSameFromAnyPosition(string name, long start)
    {
        IImageFormat format = Configuration.Default.ImageFormats.Single(f => f.Name == name);
        return AssertSameFromAsync(start, GetFile(format), Configuration.Default.ImageFormatsManager.FindDecoder(format), GetOtherFile(format));
    }

    [Theory]
    [MemberData(nameof(BmpCases))]
    public Task Bmp_EachVariant_LoadsTheSameFromAnyPosition(string file, long start)
        => AssertSameFromAsync(start, TestFile.Create(file).Bytes, new BmpDecoder(), Encode(BmpFormat.Instance, 5, 3));

    [Theory]
    [MemberData(nameof(Starts))]
    public Task Bmp_UnusedBytesBeforePixels_LoadsTheSameFromAnyPosition(long start)
        => AssertSameFromAsync(start, CreateBmpWithGap(), new BmpDecoder(), Encode(BmpFormat.Instance, 5, 3));

    [Theory]
    [InlineData(8, 0, 13)]
    [InlineData(8, 100, 13)]
    [InlineData(8, 100, PastInt32)]
    [InlineData(24, 0, 13)]
    [InlineData(24, 100, PastInt32)]
    [InlineData(24, -1, 13)]
    [InlineData(24, int.MinValue, 13)]
    [InlineData(24, int.MaxValue, PastInt32)]
    public void Bmp_WrongPixelOffset_GivesTheSameResultFromAnyPosition(int bitsPerPixel, int pixelOffset, long start)
    {
        byte[] file = CreateBmp(new BmpEncoder { BitsPerPixel = (BmpBitsPerPixel)bitsPerPixel });
        SetPixelOffset(file, pixelOffset);
        using Image expected = LoadOrGetError(new MemoryStream(file), out ImageFormatException expectedError);

        using var stream = new LateStartStream(start, file);
        using Image image = LoadOrGetError(stream, out ImageFormatException error);

        Assert.Equal(expectedError?.Message, error?.Message);
        Assert.Equal(expectedError?.GetType(), error?.GetType());
        if (expected is not null)
        {
            AssertSameImage(expected, image);
        }

        stream.AssertNothingReadBeforeStart();
    }

    [Theory]
    [InlineData(8, 13)]
    [InlineData(8, PastInt32)]
    [InlineData(24, 13)]
    [InlineData(24, PastInt32)]
    public void Bmp_PixelOffsetPastTheEnd_ThrowsFromAnyPosition(int bitsPerPixel, long start)
    {
        byte[] file = CreateBmp(new BmpEncoder { BitsPerPixel = (BmpBitsPerPixel)bitsPerPixel });
        SetPixelOffset(file, file.Length + 1);

        // The offset is past the end of the file, and for a start at 13 it is a position inside the stream.
        Assert.Throws<InvalidImageContentException>(() => Image.Load(new LateStartStream(start, file)));
        Assert.Throws<InvalidImageContentException>(() => Image.Identify(new LateStartStream(start, file)));
    }

    [Theory]
    [MemberData(nameof(Starts))]
    public async Task IconFile_LoadsTheSameFromAnyPosition(long start)
    {
        byte[] file = CreateIcon(64, 48);
        using var atZero = new MemoryStream(file);
        using IconFile expected = IconFile.Load(atZero);

        using var stream = new LateStartStream(start, file, CreateIcon(20, 20));
        using (IconFile icon = IconFile.Load(stream))
        {
            AssertSameIcon(expected, icon);
            Assert.Equal(atZero.Position, stream.Position - start);
        }

        stream.Position = start;
        using (IconFile icon = await IconFile.LoadAsync(stream, CancellationToken))
        {
            AssertSameIcon(expected, icon);
        }

        stream.Position = start;
        using (IconFile icon = IconFile.Load(new NonSeekableStream(stream)))
        {
            AssertSameIcon(expected, icon);
        }

        stream.AssertNothingReadBeforeStart();
    }

    [Theory]
    [MemberData(nameof(Starts))]
    public void JpegRawDecoder_DecodesTheSameFromAnyPosition(long start)
    {
        byte[] file = Encode(JpegFormat.Instance);
        using var atZero = new MemoryStream(file);
        JpegRawImage expected = JpegRawDecoder.Decode(atZero, cancellationToken: CancellationToken);

        using var stream = new LateStartStream(start, file, Encode(JpegFormat.Instance, 5, 3));
        JpegRawImage image = JpegRawDecoder.Decode(stream, cancellationToken: CancellationToken);
        AssertSameSamples(expected, image);
        Assert.Equal(atZero.Position, stream.Position - start);

        stream.Position = start;
        AssertSameSamples(expected, JpegRawDecoder.Decode(new NonSeekableStream(stream), cancellationToken: CancellationToken));
        stream.AssertNothingReadBeforeStart();
    }

    [Theory]
    [MemberData(nameof(RawCases))]
    public Task CanonRaw_EachTarget_LoadsTheSameFromAnyPosition(string file, string target, long start)
    {
        IImageDecoder decoder = file.EndsWith(".cr2", StringComparison.Ordinal)
            ? new Cr2Decoder { Target = Enum.Parse<Cr2DecodeTarget>(target) }
            : new Cr3Decoder { Target = Enum.Parse<Cr3DecodeTarget>(target) };
        return AssertSameFromAsync(start, GetCanonFile(file), decoder, Array.Empty<byte>());
    }

    private static async Task AssertSameFromAsync(long start, byte[] file, IImageDecoder decoder, byte[] otherFile)
    {
        using var atZero = new MemoryStream(file);
        using Image expected = Image.Load(atZero, decoder);
        long loadEnd = atZero.Position;

        atZero.Position = 0;
        using Image<Rgba32> expectedRgba = Image.Load<Rgba32>(atZero, decoder);
        long loadRgbaEnd = atZero.Position;

        atZero.Position = 0;
        IImageInfo expectedInfo = ((IImageInfoDetector)decoder).Identify(Configuration.Default, atZero, CancellationToken);
        long identifyEnd = atZero.Position;

        using var stream = new LateStartStream(start, file, otherFile);
        using (Image image = Image.Load(stream, decoder))
        {
            AssertSameImage(expected, image);
            Assert.Equal(loadEnd, stream.Position - start);
        }

        stream.Position = start;
        using (Image image = Image.Load<Rgba32>(stream, decoder))
        {
            AssertSameImage(expectedRgba, image);
            Assert.Equal(loadRgbaEnd, stream.Position - start);
        }

        stream.Position = start;
        IImageInfo info = ((IImageInfoDetector)decoder).Identify(Configuration.Default, stream, CancellationToken);
        AssertSameInfo(expectedInfo, info);
        Assert.Equal(identifyEnd, stream.Position - start);

        stream.Position = start;
        using (Image image = await Image.LoadAsync(stream, decoder, CancellationToken))
        {
            AssertSameImage(expected, image);
            Assert.Equal(stream.Length, stream.Position);
        }

        stream.Position = start;
        using (Image image = await Image.LoadAsync<Rgba32>(stream, decoder, CancellationToken))
        {
            AssertSameImage(expectedRgba, image);
        }

        stream.Position = start;
        using (Image image = Image.Load(new NonSeekableStream(stream), decoder))
        {
            AssertSameImage(expected, image);
        }

        stream.Position = start;
        using (Image image = await Image.LoadAsync(new NonSeekableStream(stream), decoder, CancellationToken))
        {
            AssertSameImage(expected, image);
        }

        // These detect the format and use the default options of its decoder.
        IImageFormat format = Image.DetectFormat(file);
        IImageInfo defaultInfo = Image.Identify(file);

        stream.Position = start;
        Assert.Same(format, Image.DetectFormat(stream));
        Assert.Equal(start, stream.Position);
        AssertSameInfo(defaultInfo, Image.Identify(stream));

        stream.Position = start;
        Assert.Same(format, await Image.DetectFormatAsync(stream, CancellationToken));
        Assert.Equal(start, stream.Position);
        AssertSameInfo(defaultInfo, await Image.IdentifyAsync(stream, CancellationToken));

        stream.Position = start;
        Assert.Same(format, Image.DetectFormat(new NonSeekableStream(stream)));
        stream.Position = start;
        Assert.Same(format, await Image.DetectFormatAsync(new NonSeekableStream(stream), CancellationToken));

        stream.Position = start;
        AssertSameInfo(defaultInfo, Image.Identify(new NonSeekableStream(stream)));
        stream.Position = start;
        AssertSameInfo(defaultInfo, await Image.IdentifyAsync(new NonSeekableStream(stream), CancellationToken));

        stream.AssertNothingReadBeforeStart();
    }

    private static Image LoadOrGetError(Stream stream, out ImageFormatException error)
    {
        error = null;
        try
        {
            return Image.Load(stream);
        }
        catch (ImageFormatException ex)
        {
            error = ex;
            return null;
        }
    }

    private static void AssertSameIcon(IconFile expected, IconFile actual)
    {
        Assert.Same(expected.Format, actual.Format);
        Assert.Equal(expected.Entries.Count, actual.Entries.Count);
        for (int i = 0; i < expected.Entries.Count; i++)
        {
            AssertSameImage(expected.Entries[i].Image, actual.Entries[i].Image);
        }
    }

    private static void AssertSameSamples(JpegRawImage expected, JpegRawImage actual)
    {
        Assert.Equal((expected.Width, expected.Height, expected.ComponentCount), (actual.Width, actual.Height, actual.ComponentCount));
        Assert.Equal(expected.Samples.ToArray(), actual.Samples.ToArray());
    }

    private static void AssertSameImage(Image expected, Image actual)
    {
        Assert.Equal(expected.GetType(), actual.GetType());
        AssertSameInfo(expected, actual);
        Assert.Equal(expected.Frames.Count, actual.Frames.Count);
        using Image<Rgba64> a = expected.CloneAs<Rgba64>();
        using Image<Rgba64> b = actual.CloneAs<Rgba64>();
        for (int i = 0; i < a.Frames.Count; i++)
        {
            Assert.True(GetPixels(a.Frames[i]).AsSpan().SequenceEqual(GetPixels(b.Frames[i])), $"The pixels of frame {i} differ.");
        }
    }

    private static Rgba64[] GetPixels(ImageFrame<Rgba64> frame)
    {
        var pixels = new Rgba64[frame.Width * frame.Height];
        frame.CopyPixelDataTo(pixels);
        return pixels;
    }

    private static void AssertSameInfo(IImageInfo expected, IImageInfo actual)
    {
        Assert.Equal((expected.Width, expected.Height, expected.PixelType.BitsPerPixel), (actual.Width, actual.Height, actual.PixelType.BitsPerPixel));

        ImageMetadata a = expected.Metadata;
        ImageMetadata b = actual.Metadata;
        Assert.Equal(a.ExifProfile?.ToByteArray(), b.ExifProfile?.ToByteArray());
        Assert.Equal(a.XmpProfile?.ToByteArray(), b.XmpProfile?.ToByteArray());
        Assert.Equal(a.IccProfile?.ToByteArray(), b.IccProfile?.ToByteArray());
        Assert.Equivalent(a.GetCr2Metadata(), b.GetCr2Metadata());
        Assert.Equivalent(a.GetCr3Metadata(), b.GetCr3Metadata());
    }

    private static byte[] GetFile(IImageFormat format) => format switch
    {
        BmpFormat => TestFile.Create(TestImages.Bmp.Bit8).Bytes,
        Cr2Format => GetCanonFile("eos-40d-sraw2.cr2"),
        Cr3Format => GetCanonFile("synthetic.cr3"),
        Jpeg2000Format => TestFile.Create("Jpeg2000/gray_jp2.jp2").Bytes,
        JxlFormat => TestFile.Create("Jxl/Conformance/alpha_triangles/input.jxl").Bytes,
        _ => Encode(format),
    };

    private static byte[] GetCanonFile(string name)
    {
        if (!name.StartsWith("synthetic", StringComparison.Ordinal))
        {
            return TestFile.Create($"Cr2/{name}").Bytes;
        }

        byte[] preview = Encode(Configuration.Default.ImageFormatsManager.FindFormatByFileExtension("jpg"));
        ushort[] samples = Cr3TestFile.CreateSamples();
        Cr3TestFile file = name == "synthetic-craw.cr3" ? Cr3TestFile.CreateCRaw(samples) : Cr3TestFile.CreateLossless(samples);
        file.SetPreview(preview);
        return file.ToArray();
    }

    /// <summary>
    /// Gets a valid image to put at position 0. A decoder that goes there returns this image, without an error.
    /// </summary>
    private static byte[] GetOtherFile(IImageFormat format) => format switch
    {
        Cr2Format => GetCanonFile("eos-350d.cr2"),
        Cr3Format => GetCanonFile("synthetic-craw.cr3"),
        Jpeg2000Format => TestFile.Create("Jpeg2000/gray4.j2k").Bytes,
        _ => Encode(format, 5, 3),
    };

    private static byte[] CreateIcon(int pngWidth, int pngHeight)
    {
        uint[] palette = Enumerable.Range(0, 16).Select(i => (uint)(i * 0x0F1011)).ToArray();
        return new IconBuilder()
            .Add(16, 16, IconBuilder.Bmp(16, 16, 4, (x, _) => (uint)x, (x, _) => x > 8, palette))
            .Add(pngWidth, pngHeight, Encode(Configuration.Default.ImageFormatsManager.FindFormatByFileExtension("png"), pngWidth, pngHeight))
            .Add(32, 32, IconBuilder.Bmp(32, 32, 32, (x, y) => 0xFF000000 | (uint)((x * 8) << 8) | (uint)y, (_, _) => false))
            .Build();
    }

    private static byte[] CreateBmp(BmpEncoder encoder)
    {
        using var image = new Image<Rgb24>(4, 4, new Rgb24(10, 20, 30));
        image[1, 2] = new Rgb24(200, 100, 50);
        using var stream = new MemoryStream();
        image.Save(stream, encoder);
        return stream.ToArray();
    }

    private static byte[] CreateBmpWithGap()
    {
        const int headersLength = 54;
        const int gapLength = 100;
        byte[] file = CreateBmp(new BmpEncoder { BitsPerPixel = BmpBitsPerPixel.Pixel24 });
        byte[] gap = Enumerable.Repeat((byte)0xAB, gapLength).ToArray();
        file = file.Take(headersLength).Concat(gap).Concat(file.Skip(headersLength)).ToArray();
        SetPixelOffset(file, headersLength + gapLength);
        return file;
    }

    private static void SetPixelOffset(byte[] bmp, int offset) => BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10), offset);

    private static byte[] Encode(IImageFormat format, int width = 16, int height = 16)
    {
        using var image = new Image<Rgb24>(width, height);
        for (int i = 0; i < width * height; i++)
        {
            image[i % width, i / width] = new Rgb24((byte)i, (byte)(i * 7), (byte)(255 - i));
        }

        using var stream = new MemoryStream();
        image.Save(stream, format);
        return stream.ToArray();
    }

    /// <summary>
    /// A seekable stream with a file that starts late, and another file at position 0.
    /// As many bytes of the other file as fit are there, and zeros follow up to the start.
    /// </summary>
    private sealed class LateStartStream : Stream
    {
        private readonly long start;

        private readonly byte[] file;

        private readonly byte[] otherFile;

        private long firstPositionRead = long.MaxValue;

        public LateStartStream(long start, byte[] file, byte[] otherFile = null)
        {
            this.start = start;
            this.file = file;
            this.otherFile = otherFile ?? Array.Empty<byte>();
            this.Position = start;
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => this.start + this.file.Length;

        public override long Position { get; set; }

        public void AssertNothingReadBeforeStart()
            => Assert.True(this.firstPositionRead >= this.start, $"Read at {this.firstPositionRead}, before the file at {this.start}.");

        public override int Read(byte[] buffer, int offset, int count)
        {
            Span<byte> destination = buffer.AsSpan(offset, (int)Math.Clamp(this.Length - this.Position, 0, count));
            if (destination.IsEmpty)
            {
                return 0;
            }

            this.firstPositionRead = Math.Min(this.firstPositionRead, this.Position);
            destination.Clear();
            int beforeFile = (int)Math.Clamp(this.start - this.Position, 0, destination.Length);
            CopyPart(this.otherFile, this.Position, destination.Slice(0, beforeFile));
            CopyPart(this.file, this.Position + beforeFile - this.start, destination.Slice(beforeFile));
            this.Position += destination.Length;
            return destination.Length;
        }

        public override long Seek(long offset, SeekOrigin origin) => this.Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => this.Position + offset,
            _ => this.Length + offset,
        };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private static void CopyPart(byte[] source, long position, Span<byte> destination)
        {
            if (!destination.IsEmpty && position < source.Length)
            {
                ReadOnlySpan<byte> part = source.AsSpan((int)position);
                part.Slice(0, Math.Min(part.Length, destination.Length)).CopyTo(destination);
            }
        }
    }
}
