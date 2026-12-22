// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

[Trait("Format", "Cr2")]
public class BayerMosaicTests
{
    [Theory]
    [InlineData(BayerPhase.Rggb, "RG" + "GB")]
    [InlineData(BayerPhase.Bggr, "BG" + "GR")]
    [InlineData(BayerPhase.Grbg, "GR" + "BG")]
    [InlineData(BayerPhase.Gbrg, "GB" + "RG")]
    public void ChannelAt_FollowsTheTopLeftBlock(BayerPhase phase, string block)
    {
        string actual = string.Concat(new[] { (0, 0), (0, 1), (1, 0), (1, 1) }.Select(p => "RGB"[(int)phase.ChannelAt(p.Item1, p.Item2)]));
        Assert.Equal(block, actual);
        Assert.Equal(phase.ChannelAt(0, 0), phase.ChannelAt(6, 4));
        Assert.Equal(phase.ChannelAt(1, 0), phase.ChannelAt(7, 8));
    }

    [Theory]
    [InlineData(BayerPhase.Rggb)]
    [InlineData(BayerPhase.Bggr)]
    [InlineData(BayerPhase.Grbg)]
    [InlineData(BayerPhase.Gbrg)]
    public void Mosaic_KeepsOnlyTheFilteredChannel(BayerPhase phase)
    {
        RgbRaster source = Gradient(8, 6);
        BayerMosaic mosaic = BayerMosaic.FromRgb(source, phase);
        for (int y = 0; y < 6; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                Assert.Equal(source[y, x, phase.ChannelAt(y, x)], mosaic.Samples[(y * 8) + x]);
            }
        }
    }

    [Theory]
    [InlineData(BayerPhase.Rggb)]
    [InlineData(BayerPhase.Bggr)]
    [InlineData(BayerPhase.Grbg)]
    [InlineData(BayerPhase.Gbrg)]
    public void DemosaicBilinear_KeepsSampledPixelsAndReproducesFlatChannels(BayerPhase phase)
    {
        var flat = new RgbRaster(8, 6, new ushort[8 * 6 * 3]);
        for (int y = 0; y < 6; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                flat[y, x, RgbChannel.Red] = 1000;
                flat[y, x, RgbChannel.Green] = 20000;
                flat[y, x, RgbChannel.Blue] = 60000;
            }
        }

        RgbRaster result = BayerMosaic.FromRgb(flat, phase).DemosaicBilinear();
        Assert.Equal(flat.Samples, result.Samples);

        RgbRaster gradient = Gradient(8, 6);
        RgbRaster demosaiced = BayerMosaic.FromRgb(gradient, phase).DemosaicBilinear();
        for (int y = 0; y < 6; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                RgbChannel sampled = phase.ChannelAt(y, x);
                Assert.Equal(gradient[y, x, sampled], demosaiced[y, x, sampled]);
            }
        }
    }

    [Theory]
    [InlineData(1, 4)]
    [InlineData(4, 1)]
    [InlineData(1, 1)]
    public void DemosaicBilinear_RefusesAMosaicWithoutAWholeBayerBlock(int width, int height)
    {
        BayerMosaic mosaic = BayerMosaic.FromRgb(Gradient(width, height), BayerPhase.Rggb);

        Assert.Throws<ArgumentException>(() => mosaic.DemosaicBilinear());
    }

    private static RgbRaster Gradient(int width, int height)
    {
        var raster = new RgbRaster(width, height, new ushort[width * height * 3]);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                raster[y, x, RgbChannel.Red] = (ushort)(1000 + (x * 100));
                raster[y, x, RgbChannel.Green] = (ushort)(30000 + (y * 100));
                raster[y, x, RgbChannel.Blue] = (ushort)(50000 + ((x + y) * 10));
            }
        }

        return raster;
    }
}
