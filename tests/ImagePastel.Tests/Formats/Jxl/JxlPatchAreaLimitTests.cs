// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Formats.Jxl.RenderPipeline;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>
/// The patches of a frame may cover 16 times its area, plus 2^21 pixels. Each placement counts as at least 32 pixels in
/// each of its rows, and 256 more.
/// </summary>
[Trait("Format", "Jxl")]
public class JxlPatchAreaLimitTests
{
    private const string Message = "The patches of a frame cover more than 16 times its area";

    private static readonly JxlTestPatchBlending Add = new(JxlPatchBlendMode.Add);

    // The budget of a 4096 x 1024 frame is 16 x 2^22 + 2^21, and of a 64 x 64 one 16 x 2^12 + 2^21.
    [Theory]
    [InlineData(4096, 1024, 4096, 1024, 16)] // 2^22 + 256 each: 0.5 of one is left.
    [InlineData(4096, 1024, 1, 1024, 2095)] // 32 x 1024 + 256 each.
    [InlineData(64, 64, 1, 1, 7509)] // 32 + 256 each.
    [InlineData(64, 64, 64, 64, 496)] // 64 x 64 + 256 each.
    public void Decode_PatchesUpToTheLimit_AreAccepted(int width, int height, int patchWidth, int patchHeight, int most)
    {
        Decode(width, height, patchWidth, patchHeight, most);

        InvalidImageContentException exception = Assert.Throws<InvalidImageContentException>(() => Decode(width, height, patchWidth, patchHeight, most + 1));
        Assert.Contains(Message, exception.Message);
    }

    [Fact]
    public void Decode_PatchesOfTwoRectangles_AreAdded()
    {
        JxlTestRefPatch half = Patches(64, 64, 240);

        Decode(64, 64, half, half);

        Assert.Contains(Message, Assert.Throws<InvalidImageContentException>(() => Decode(64, 64, half, half, Patches(1, 1, 1000))).Message);
    }

    [Fact]
    public void Decode_PatchesWhoseAreaPassesInt64_AreRejected()
    {
        JxlTestRefPatch patches = Patches(1 << 30, 1 << 30, 3000);

        Assert.Contains(Message, Assert.Throws<InvalidImageContentException>(() => Decode(64, 64, patches)).Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Image_WithTooManyPatches_FailsInLoadAndNotInIdentify(bool tooMany)
    {
        // 16 x 32 + 256 each, in a frame of 24 x 16.
        JxlTestPatch[] placements = Enumerable.Repeat(new JxlTestPatch(0, 0, Add, Add), tooMany ? 2739 : 2738).ToArray();
        using MemoryStream stream = new(JxlPatchesTests.Layers(new JxlTestRefPatch(3, 0, 0, 24, 16, placements)));

        Assert.Equal(24, new JxlDecoder().Identify(Configuration.Default, stream, TestContext.Current.CancellationToken).Width);

        stream.Position = 0;
        if (tooMany)
        {
            Assert.Contains(Message, Assert.Throws<InvalidImageContentException>(() => Image.Load(stream, new JxlDecoder())).Message);
        }
        else
        {
            using Image image = Image.Load(stream, new JxlDecoder());
            Assert.Equal(24, image.Width);
        }
    }

    private static void Decode(int width, int height, int patchWidth, int patchHeight, int count)
        => Decode(width, height, Patches(patchWidth, patchHeight, count));

    private static void Decode(int width, int height, params JxlTestRefPatch[] patches)
    {
        JxlTestBitWriter w = new();
        new JxlTestPatchDictionary(patches).Write(w, 0);
        JxlPatchDictionary dictionary = new(JxlPatchDictionaryRowTests.References(1 << 30, 1 << 30));
        dictionary.Decode(w.ToReader(), width, height, 0, TestContext.Current.CancellationToken);
    }

    private static JxlTestRefPatch Patches(int width, int height, int count)
        => new(0, 0, 0, (uint)width, (uint)height, Enumerable.Repeat(new JxlTestPatch(0, 0, Add), count).ToArray());
}
