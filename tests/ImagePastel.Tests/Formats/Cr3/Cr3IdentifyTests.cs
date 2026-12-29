// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

[Trait("Format", "Cr3")]
public class Cr3IdentifyTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> AllIds => Cr3Corpus.Ids();

    [Theory]
    [MemberData(nameof(AllIds))]
    public async Task Identify_Sample_GivesTheActiveAreaSize(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);
        string path = await Cr3Corpus.GetFileAsync(sample, CancellationToken);
        Cr3ActiveArea expected = Cr3Corpus.LoadExpected(sample).ActiveArea;

        using FileStream stream = File.OpenRead(path);
        IImageInfo info = Image.Identify(Configuration.CreateDefaultInstance(), stream, out IImageFormat format);

        Assert.Same(Cr3Format.Instance, format);
        Assert.Equal((expected.Width, expected.Height), (info.Width, info.Height));
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public async Task Read_Sample_MatchesTheBoxDump(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);
        string path = await Cr3Corpus.GetFileAsync(sample, CancellationToken);
        Cr3Expected expected = Cr3Corpus.LoadExpected(sample);
        Cr3Boxes boxes = expected.Boxes;

        using FileStream stream = File.OpenRead(path);
        Cr3Container container = Cr3Container.Read(stream, CancellationToken);

        Cr3Track raw = boxes.Tracks.Where(t => t.Cmp1 is not null).OrderByDescending(t => t.Cmp1.Width).First();
        Cr3RawImage image = container.RawImage;
        Assert.Equal(sample.Variant.Kind == Cr3Kind.CRaw ? Cr3RawKind.CRaw : Cr3RawKind.Raw, image.Kind);
        Assert.Equal(raw.Cmp1.WaveletLevels, image.WaveletLevels);
        Assert.Equal(raw.Cmp1.BitsPerSample, image.BitsPerSample);
        Assert.Equal(new Size(raw.Cmp1.Width, raw.Cmp1.Height), image.Size);
        Assert.Equal(new Size(raw.Cmp1.TileWidth, raw.Cmp1.TileHeight), image.TileSize);
        Assert.Equal((raw.Cmp1.TileColumns, raw.Cmp1.TileRows), (image.TileColumns, image.TileRows));
        Assert.Equal(Enum.Parse<CfaPattern>(raw.Cmp1.CfaLayout, ignoreCase: true), image.CfaPattern);
        Assert.Equal((raw.SampleOffset, raw.SampleLength), (image.Data.Offset, image.Data.Length));

        Cr3Track first = boxes.Tracks[0];
        Cr3Picture picture = container.Picture;
        Assert.Equal(sample.Variant.HdrPq ? Cr3PictureCodec.Hevc : Cr3PictureCodec.Jpeg, picture.Codec);
        Assert.Equal(new Size(first.Width.Value, first.Height.Value), picture.Size);
        Assert.Equal((first.SampleOffset, first.SampleLength), (picture.Data.Offset, picture.Data.Length));

        Cr3Track timed = boxes.Tracks.Single(t => t.Codec == "ctmd");
        Assert.Equal((timed.SampleOffset, timed.SampleLength), (container.TimedMetadata.Value.Offset, container.TimedMetadata.Value.Length));

        Assert.Equal(boxes.CmtLengths["CMT1"], container.Ifd0Block.Value.Length);
        Assert.Equal(boxes.CmtLengths["CMT2"], container.ExifBlock.Value.Length);
        Assert.Equal(boxes.CmtLengths["CMT3"], container.MakerNoteBlock.Length);
        Assert.Equal(boxes.CmtLengths["CMT4"], container.GpsBlock.Value.Length);

        Assert.Equal(boxes.Xmp.Length, container.Xmp.Value.Length);
        Assert.Equal(boxes.Xmp.Sha256, Hash(stream, container.Xmp.Value));

        // In every CR3 sample, the preview and the thumbnail start at byte 16 of their box's payload.
        Assert.Equal(expected.Previews.Preview.Sha256, Hash(stream, new Cr3Range(container.Preview.Value.Offset + 16, expected.Previews.Preview.Length)));
        Assert.Equal(expected.Previews.Thumbnail.Sha256, Hash(stream, new Cr3Range(container.Thumbnail.Value.Offset + 16, expected.Previews.Thumbnail.Length)));

        Cr3SensorInfo sensor = expected.Values.SensorInfo;
        Assert.Equal(new Size(sensor.Width, sensor.Height), container.SensorInfo.SensorSize);
        Assert.Equal(Rectangle.FromLTRB(sensor.Left, sensor.Top, sensor.Right + 1, sensor.Bottom + 1), container.SensorInfo.ActiveArea);
    }

    [Fact]
    public async Task Identify_NonSeekableStream_Reads()
    {
        Cr3Sample sample = Cr3Corpus.Get("eos-r6-craw");
        using var file = new NonSeekableStream(File.OpenRead(await Cr3Corpus.GetFileAsync(sample, CancellationToken)));

        IImageInfo info = Image.Identify(Configuration.CreateDefaultInstance(), file);

        Assert.Equal(Cr3Corpus.LoadExpected(sample).ActiveArea.Width, info.Width);
    }

    [Fact]
    public void Identify_DefaultConfiguration_IsCr3()
    {
        IImageInfo info = Image.Identify(Cr3TestFile.Create().ToArray(), out IImageFormat format);

        Assert.Same(Cr3Format.Instance, format);
        Assert.Equal((Cr3TestFile.ActiveWidth, Cr3TestFile.ActiveHeight), (info.Width, info.Height));
    }

    [Fact]
    public void Load_DefaultConfiguration_ThrowsNotSupportedNamingTheTarget()
    {
        byte[] bytes = Cr3TestFile.Create().ToArray();

        NotSupportedException exception = Assert.Throws<NotSupportedException>(() => Image.Load(bytes));

        Assert.Contains("Cr3Decoder.Target", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Cr3DecodeTarget.EmbeddedPreview", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_DecoderThatAsksForThePreview_GivesTheEmbeddedJpeg()
    {
        using var jpeg = new MemoryStream();
        using (var preview = new Image<Rgb24>(24, 16))
        {
            preview.SaveAsJpeg(jpeg);
        }

        var file = Cr3TestFile.Create();
        file.SetPreview(jpeg.ToArray());
        using var stream = new MemoryStream(file.ToArray());

        using Image image = Image.Load(stream, new Cr3Decoder { Target = Cr3DecodeTarget.EmbeddedPreview });

        Assert.Equal((24, 16), (image.Width, image.Height));
    }

    private static string Hash(Stream stream, Cr3Range range)
    {
        byte[] bytes = new byte[range.Length];
        stream.Position = range.Offset;
        stream.ReadExactly(bytes);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }
}
