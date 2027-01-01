// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Bmp;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Cr3;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats;

/// <summary>
/// A file loads the same from any position in a stream, and the data before it is not read.
/// </summary>
public class StreamStartPositionTests
{
    private const long PastInt32 = 3L << 30;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> FormatNames
        => new(Configuration.Default.ImageFormats.Select(f => new TheoryDataRow<string>(f.Name)
        {
            Skip = f switch
            {
                PngFormat => "PngDecoder.Decode without a pixel type goes back to position 0 of the stream.",
                BmpFormat => "BmpDecoderCore counts the pixel data offset from position 0 of the stream.",
                _ => null,
            },
        }));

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
    [MemberData(nameof(FormatNames))]
    public Task EveryFormat_LoadsTheSameFromAnyPosition(string name)
    {
        IImageFormat format = Configuration.Default.ImageFormats.Single(f => f.Name == name);
        return AssertSameFromAsync(13, GetFile(format), Configuration.Default.ImageFormatsManager.FindDecoder(format));
    }

    [Theory]
    [MemberData(nameof(RawCases))]
    public Task CanonRaw_EachTarget_LoadsTheSameFromAnyPosition(string file, string target, long start)
    {
        IImageDecoder decoder = file.EndsWith(".cr2", StringComparison.Ordinal)
            ? new Cr2Decoder { Target = Enum.Parse<Cr2DecodeTarget>(target) }
            : new Cr3Decoder { Target = Enum.Parse<Cr3DecodeTarget>(target) };
        return AssertSameFromAsync(start, GetCanonFile(file), decoder);
    }

    private static async Task AssertSameFromAsync(long start, byte[] file, IImageDecoder decoder)
    {
        using var atZero = new MemoryStream(file);
        using Image expected = Image.Load(atZero, decoder);
        long loadEnd = atZero.Position;

        atZero.Position = 0;
        IImageInfo expectedInfo = ((IImageInfoDetector)decoder).Identify(Configuration.Default, atZero, CancellationToken);
        long identifyEnd = atZero.Position;

        using var stream = new LateStartStream(start, file);
        using (Image image = Image.Load(stream, decoder))
        {
            AssertSameImage(expected, image);
            Assert.Equal(loadEnd, stream.Position - start);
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

    private static byte[] Encode(IImageFormat format)
    {
        using var image = new Image<Rgb24>(16, 16);
        for (int i = 0; i < 256; i++)
        {
            image[i % 16, i / 16] = new Rgb24((byte)i, (byte)(i * 7), (byte)(255 - i));
        }

        using var stream = new MemoryStream();
        image.Save(stream, format);
        return stream.ToArray();
    }

    /// <summary>
    /// A seekable stream with a file that starts late. The test fails if the data before the file is read.
    /// </summary>
    private sealed class LateStartStream : Stream
    {
        private readonly long start;

        private readonly byte[] file;

        public LateStartStream(long start, byte[] file)
        {
            this.start = start;
            this.file = file;
            this.Position = start;
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => this.start + this.file.Length;

        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Assert.True(this.Position >= this.start, $"Read at {this.Position}, before the file at {this.start}.");
            int read = (int)Math.Clamp(this.Length - this.Position, 0, count);
            this.file.AsSpan((int)Math.Min(this.Position - this.start, this.file.Length), read).CopyTo(buffer.AsSpan(offset));
            this.Position += read;
            return read;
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
    }
}
