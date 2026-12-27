// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Linq;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// How the frame of an mRAW file gives its image when the two have different shapes, on an image of four groups of
/// 2x2 pixels.
/// </summary>
[Trait("Format", "Cr2")]
public class Cr2YccImageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The EOS 5D Mark IV and 7D Mark II samples have such frames: narrower and higher than the image. Every luma sample is one more
    // than its prediction, and the first group of a frame row predicts from the first group of the row above.
    [Fact]
    public void Read_FrameNarrowerThanTheImage_FillsTheSlicesFromTopToBottom()
    {
        using LosslessJpegFrame frame = DecodeFrame(2, 8);

        using Cr2YccImage image = Read(frame, new Cr2Slices(1, 6, 6), new Size(4, 4));

        AssertLuma(
            image,
            new ushort[] { 129, 130, 131, 132 },
            new ushort[] { 131, 132, 133, 134 },
            new ushort[] { 130, 131, 132, 133 },
            new ushort[] { 132, 133, 134, 135 });
        Assert.Equal(new Size(2, 2), new Size(image.Cb.Width, image.Cb.Height));
    }

    [Fact]
    public void Read_FrameWiderThanTheImage_FillsTheSlicesFromTopToBottom()
    {
        using LosslessJpegFrame frame = DecodeFrame(8, 2);

        using Cr2YccImage image = Read(frame, new Cr2Slices(1, 6, 6), new Size(4, 4));

        AssertLuma(
            image,
            new ushort[] { 129, 130, 137, 138 },
            new ushort[] { 131, 132, 139, 140 },
            new ushort[] { 133, 134, 141, 142 },
            new ushort[] { 135, 136, 143, 144 });
    }

    // The slices tile the width of every image here, so only the size can be wrong.
    [Theory]
    [InlineData(2, 8, 6, 4)]
    [InlineData(2, 8, 4, 2)]
    [InlineData(2, 8, 2, 4)]
    [InlineData(2, 8, 4, 6)]
    [InlineData(2, 8, 5, 4)]
    [InlineData(2, 8, 4, 5)]
    [InlineData(2, 8, 16, 1)]
    [InlineData(2, 8, 1, 16)]
    [InlineData(1, 8, 4, 4)]
    [InlineData(2, 7, 4, 4)]
    [InlineData(7, 2, 4, 4)]
    [InlineData(8, 1, 4, 4)]
    public void Read_FrameDoesNotHoldTheGroupsOfTheImage_Throws(byte frameWidth, byte frameHeight, int width, int height)
    {
        using LosslessJpegFrame frame = DecodeFrame(frameWidth, frameHeight);

        Assert.Throws<InvalidImageContentException>(() => Read(frame, new Cr2Slices(0, 0, width / 2 * 6), new Size(width, height)));
    }

    // One group is six samples. A row of the image has two groups, and a row of the frame one or four.
    [Theory]
    [InlineData(2, 8, 0, 0, 6)]
    [InlineData(8, 2, 0, 0, 24)]
    [InlineData(8, 2, 1, 12, 12)]
    [InlineData(2, 8, 1, 5, 7)]
    [InlineData(2, 8, 1, 12, 0)]
    [InlineData(2, 8, 2, 0, 12)]
    public void Read_SlicesDoNotTileTheRowOfTheImage_Throws(byte frameWidth, byte frameHeight, int leadingCount, int leadingWidth, int lastWidth)
    {
        using LosslessJpegFrame frame = DecodeFrame(frameWidth, frameHeight);

        Assert.Throws<InvalidImageContentException>(() => Read(frame, new Cr2Slices(leadingCount, leadingWidth, lastWidth), new Size(4, 4)));
    }

    private static Cr2YccImage Read(LosslessJpegFrame frame, Cr2Slices slices, Size sensor)
        => Cr2YccImage.Read(frame, slices, sensor, Cr2RawKind.MRaw, Configuration.Default.MemoryAllocator, Token);

    // A lossless JPEG of 8 bits with 2x2 luma. A group is 011 four times, a difference of one, then 00 twice, a
    // difference of zero. The predictor is 1, and the first prediction is 128.
    private static LosslessJpegFrame DecodeFrame(byte width, byte height)
    {
        int groups = (width + 1) / 2 * ((height + 1) / 2);
        byte[] jpeg = new byte[] { 0xFF, JpegConstants.Markers.SOI }
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.SOF3, 0, 17, 8, 0, height, 0, width, 3, 1, 0x22, 0, 2, 0x11, 0, 3, 0x11, 0 })
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.DHT, 0, 21, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1 })
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.SOS, 0, 12, 3, 1, 0, 2, 0, 3, 0, 1, 0, 0 })
            .Concat(Enumerable.Repeat(new byte[] { 0x6D, 0xB0 }, groups).SelectMany(group => group))
            .Concat(new byte[] { 0xFF, JpegConstants.Markers.EOI })
            .ToArray();
        using var stream = new BufferedReadStream(Configuration.Default, new MemoryStream(jpeg));
        LosslessJpegFrame frame = LosslessScanDecoder.DecodeFrame(Configuration.Default, stream, Token, prediction: LosslessPrediction.CodedOrder);
        Assert.True(frame.IsComplete);
        return frame;
    }

    private static void AssertLuma(Cr2YccImage image, params ushort[][] rows)
        => Assert.Equal(rows, Enumerable.Range(0, image.Luma.Height).Select(y => image.Luma.DangerousGetRowSpan(y).ToArray()));
}
