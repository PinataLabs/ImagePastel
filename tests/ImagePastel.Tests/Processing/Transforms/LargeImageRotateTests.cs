// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Processing.Processors.Transforms;

using Xunit;

namespace PinataLabs.ImagePastel.Tests.Processing.Transforms;

[Trait("Category", "Processors")]
public class LargeImageRotateTests
{
    // 2^24 + 1 is the first integer that a float does not hold.
    private const int Side = 16777217;

    [Theory]
    [InlineData(false, 90, true)]
    [InlineData(false, 450, true)]
    [InlineData(false, 180, true)]
    [InlineData(false, 270, false)]
    [InlineData(false, -90, false)]
    [InlineData(true, 90, false)]
    [InlineData(true, 450, false)]
    [InlineData(true, 180, true)]
    [InlineData(true, 270, true)]
    [InlineData(true, -90, true)]
    public void RotateKeepsEveryPixel(bool wide, float degrees, bool reversed)
    {
        using Image<L8> image = wide ? new Image<L8>(Side, 1) : new Image<L8>(1, Side);
        SetPixel(image, 0, 1);
        SetPixel(image, 5, 2);
        SetPixel(image, Side - 1, 3);

        image.Mutate(x => x.Rotate(degrees));

        bool expectWide = degrees == 180 ? wide : !wide;
        Assert.Equal(expectWide ? new Size(Side, 1) : new Size(1, Side), image.Size());
        Assert.Equal(1, GetPixel(image, reversed ? Side - 1 : 0));
        Assert.Equal(2, GetPixel(image, reversed ? Side - 6 : 5));
        Assert.Equal(3, GetPixel(image, reversed ? 0 : Side - 1));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(90, true)]
    [InlineData(180, false)]
    [InlineData(270, true)]
    [InlineData(360, false)]
    [InlineData(0.0001F, false)]
    [InlineData(-0.0001F, false)]
    [InlineData(450, true)]
    [InlineData(-90, true)]
    [InlineData(-180, false)]
    public void DestinationSizeOfRightAngleIsExact(float degrees, bool swapped)
    {
        var source = new Size(int.MaxValue, Side);

        var processor = new RotateProcessor(degrees, source);

        Assert.Equal(swapped ? new Size(Side, int.MaxValue) : source, processor.DestinationSize);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(45)]
    public void EmptySourceSizeThrows(float degrees)
        => Assert.Throws<ArgumentException>(() => new RotateProcessor(degrees, Size.Empty));

    private static void SetPixel(Image<L8> image, int index, byte value)
        => image[image.Width == 1 ? 0 : index, image.Width == 1 ? index : 0] = new L8(value);

    private static byte GetPixel(Image<L8> image, int index)
        => image[image.Width == 1 ? 0 : index, image.Width == 1 ? index : 0].PackedValue;
}
