// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Processing.Extensions.Transforms;
using PinataLabs.ImagePastel.Processing.Processors.Transforms;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Processing.Transforms;

[Trait("Category", "Processors")]
public class TransformMetadataTests
{
    private const int Width = 12;
    private const int Height = 6;

    private static readonly Dictionary<string, Action<IImageProcessingContext>> Operations = new()
    {
        ["Rotate 90"] = x => x.Rotate(90),
        ["Rotate 180"] = x => x.Rotate(180),
        ["Rotate 270"] = x => x.Rotate(270),
        ["Rotate 33"] = x => x.Rotate(33),
        ["Rotate 360"] = x => x.Rotate(360),
        ["RotateFlip"] = x => x.RotateFlip(RotateMode.Rotate90, FlipMode.Horizontal),
        ["Rotate after another processor"] = x => x.Invert().Rotate(90),
        ["Rotate back"] = x => x.Rotate(90).Rotate(270),
        ["Flip"] = x => x.Flip(FlipMode.Horizontal),
        ["AutoOrient"] = x => x.AutoOrient(),
        ["Resize"] = x => x.Resize(7, 9),
        ["Resize, nearest neighbor"] = x => x.Resize(7, 9, KnownResamplers.NearestNeighbor),
        ["Resize to the same size"] = x => x.Resize(Width, Height),
        ["Pad"] = x => x.Pad(20, 15),
        ["Crop"] = x => x.Crop(new Rectangle(2, 1, 5, 4)),
        ["EntropyCrop"] = x => x.EntropyCrop(),
        ["Skew"] = x => x.Skew(20, 10),
        ["Affine transform"] = x => x.Transform(new AffineTransformBuilder().AppendScale(new SizeF(2, 3))),
        ["Projective transform"] = x => x.Transform(new ProjectiveTransformBuilder().AppendMatrix(Matrix4x4.CreateScale(2, 3, 1))),
        ["Swizzle"] = x => x.Swizzle(new TransposeSwizzler(new Size(Height, Width))),
    };

    public static readonly TheoryData<string> OperationNames = [.. Operations.Keys];

    public static readonly TheoryData<ushort, bool> Orientations = CreateOrientations();

    [Theory]
    [InlineData(90, false)]
    [InlineData(90, true)]
    [InlineData(180, false)]
    [InlineData(180, true)]
    [InlineData(270, false)]
    [InlineData(270, true)]
    [InlineData(45, false)]
    [InlineData(45, true)]
    [InlineData(-90, false)]
    [InlineData(-90, true)]
    [InlineData(450, false)]
    [InlineData(450, true)]
    public void Rotate_RemovesTheOrientation(float degrees, bool clone)
    {
        using Image<Rgba32> image = LoadJpegWithOrientation(6);

        using Image<Rgba32> rotated = Process(image, clone, x => x.Rotate(degrees));

        Assert.Null(GetOrientation(rotated.Metadata.ExifProfile));
        using Image<Rgba32> saved = SaveAndLoadJpeg(rotated);
        Assert.Null(GetOrientation(saved.Metadata.ExifProfile));
        Assert.Equal("Canon", saved.Metadata.ExifProfile.GetValue(ExifTag.Make).Value);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(360, false)]
    [InlineData(360, true)]
    [InlineData(-720, false)]
    [InlineData(-720, true)]
    public void Rotate_ByAMultipleOf360_KeepsTheOrientation(float degrees, bool clone)
    {
        using Image<Rgba32> image = LoadJpegWithOrientation(6);

        using Image<Rgba32> rotated = Process(image, clone, x => x.Rotate(degrees));

        using Image<Rgba32> saved = SaveAndLoadJpeg(rotated);
        Assert.Equal((ushort)6, GetOrientation(saved.Metadata.ExifProfile));
    }

    [Theory]
    [MemberData(nameof(OperationNames))]
    public void MutateAndClone_GiveTheSameMetadata(string operation)
    {
        using Image<Rgba32> image = CreateImageWithTwoFrames();
        using Image<Rgba32> cloned = image.Clone(Operations[operation]);
        image.Mutate(Operations[operation]);

        Assert.Equal(cloned.Size(), image.Size());
        Assert.Equal(DescribeMetadata(cloned), DescribeMetadata(image));
    }

    [Theory]
    [MemberData(nameof(OperationNames))]
    public void PixelDimensions_MatchTheNewSize(string operation)
    {
        foreach (bool clone in new[] { false, true })
        {
            using Image<Rgba32> image = CreateImageWithTwoFrames();
            using Image<Rgba32> processed = Process(image, clone, Operations[operation]);

            foreach (ExifProfile profile in GetExifProfiles(processed))
            {
                Assert.Equal(processed.Width, (int)profile.GetValue(ExifTag.PixelXDimension).Value);
                Assert.Equal(processed.Height, (int)profile.GetValue(ExifTag.PixelYDimension).Value);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PixelDimensions_AreNotAdded(bool clone)
    {
        using var image = new Image<Rgba32>(Width, Height);
        image.Metadata.ExifProfile = new ExifProfile();

        using Image<Rgba32> resized = Process(image, clone, x => x.Resize(7, 9));

        Assert.Empty(resized.Metadata.ExifProfile.Values);
        Assert.Null(resized.Frames.RootFrame.Metadata.ExifProfile);
    }

    [Fact]
    public void Mutate_ThenSaveAsTiff_WritesTheNewPixelDimensionsOfEveryPage()
    {
        using Image<Rgba32> image = CreateImageWithTwoFrames();
        image.Mutate(x => x.Resize(7, 9));

        using var stream = new MemoryStream();
        image.Save(stream, new TiffEncoder());
        using Image<Rgba32> saved = Image.Load<Rgba32>(stream.ToArray());

        Assert.Equal(2, saved.Frames.Count);
        Assert.All(saved.Frames.Cast<ImageFrame>(), frame =>
        {
            Assert.Equal(7, (int)frame.Metadata.ExifProfile.GetValue(ExifTag.PixelXDimension).Value);
            Assert.Equal(9, (int)frame.Metadata.ExifProfile.GetValue(ExifTag.PixelYDimension).Value);
        });
    }

    [Theory]
    [MemberData(nameof(OperationNames))]
    public void Mutate_KeepsTheMetadataInstances(string operation)
    {
        using Image<Rgba32> image = CreateImageWithTwoFrames();
        ImageMetadata metadata = image.Metadata;
        ImageFrameMetadata[] frames = image.Frames.Cast<ImageFrame>().Select(x => x.Metadata).ToArray();
        ExifProfile[] profiles = GetExifProfiles(image).ToArray();

        image.Mutate(Operations[operation]);

        Assert.Same(metadata, image.Metadata);
        Assert.Equal(frames, image.Frames.Cast<ImageFrame>().Select(x => x.Metadata), ReferenceEqualityComparer.Instance);
        Assert.Equal(profiles, GetExifProfiles(image), ReferenceEqualityComparer.Instance);
        Assert.Equal(image.Width, (int)profiles[0].GetValue(ExifTag.PixelXDimension).Value);
    }

    [Theory]
    [MemberData(nameof(OperationNames))]
    public void Clone_LeavesTheMetadataOfTheSource(string operation)
    {
        using Image<Rgba32> image = CreateImageWithTwoFrames();
        string[] before = DescribeMetadata(image);

        using Image<Rgba32> cloned = image.Clone(Operations[operation]);

        Assert.Equal(before, DescribeMetadata(image));
    }

    [Theory]
    [InlineData("Rotate 90")]
    [InlineData("Rotate 33")]
    [InlineData("AutoOrient")]
    [InlineData("Crop")]
    [InlineData("Swizzle")]
    public void Mutate_ThatCannotAllocate_LeavesTheMetadata(string operation)
    {
        using var image = new Image<Rgba32>(1024, 512);
        image.Metadata.ExifProfile = CreateExif(image.Size(), 6);
        string[] before = DescribeMetadata(image);
        Configuration limited = Configuration.Default.Clone();
        limited.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 1 });
        Action<IImageProcessingContext> apply = operation switch
        {
            "Crop" => x => x.Crop(1000, 500),
            "Swizzle" => x => x.Swizzle(new TransposeSwizzler(new Size(512, 1024))),
            _ => Operations[operation]
        };

        Assert.Throws<InvalidMemoryOperationException>(() => image.Mutate(limited, apply));

        Assert.Equal(new Size(1024, 512), image.Size());
        Assert.Equal(before, DescribeMetadata(image));
    }

    [Fact]
    public void Mutate_ThatCannotTakeTheNewPixels_LeavesTheMetadata()
    {
        using Image<Rgba32> image = Image.WrapMemory<Rgba32>(new Rgba32[Width * Height], Width, Height);
        image.Metadata.ExifProfile = CreateExif(image.Size(), 6);
        string[] before = DescribeMetadata(image);

        Assert.Throws<InvalidMemoryOperationException>(() => image.Mutate(x => x.Rotate(45)));

        Assert.Equal(new Size(Width, Height), image.Size());
        Assert.Equal(before, DescribeMetadata(image));
    }

    [Theory]
    [MemberData(nameof(Orientations))]
    public void AutoOrient_GivesUprightPixelsAndOrientation1(ushort orientation, bool clone)
    {
        using Image<Rgba32> upright = CreateGradient(Width, Height);
        using Image<Rgba32> stored = Store(upright, orientation);
        stored.Metadata.ExifProfile = CreateExif(stored.Size(), orientation);

        using Image<Rgba32> oriented = Process(stored, clone, x => x.AutoOrient());

        Assert.Equal(upright.Size(), oriented.Size());
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                Assert.Equal(upright[x, y], oriented[x, y]);
            }
        }

        ExifProfile profile = oriented.Metadata.ExifProfile;
        Assert.Equal((ushort)1, Assert.Single(profile.Values, v => v.Tag == ExifTag.Orientation).GetValue());
        Assert.Equal(Width, (int)profile.GetValue(ExifTag.PixelXDimension).Value);
        Assert.Equal(Height, (int)profile.GetValue(ExifTag.PixelYDimension).Value);
    }

    private static TheoryData<ushort, bool> CreateOrientations()
    {
        var data = new TheoryData<ushort, bool>();
        for (ushort orientation = 1; orientation <= 8; orientation++)
        {
            data.Add(orientation, false);
            data.Add(orientation, true);
        }

        return data;
    }

    // Inverts the Exif definition of each orientation, which names the upright side that row 0 and column 0 show.
    private static Image<Rgba32> Store(Image<Rgba32> upright, ushort orientation)
    {
        int right = upright.Width - 1;
        int bottom = upright.Height - 1;
        bool swapsSides = orientation >= 5;
        var stored = new Image<Rgba32>(swapsSides ? upright.Height : upright.Width, swapsSides ? upright.Width : upright.Height);
        for (int row = 0; row < stored.Height; row++)
        {
            for (int column = 0; column < stored.Width; column++)
            {
                stored[column, row] = orientation switch
                {
                    1 => upright[column, row],
                    2 => upright[right - column, row],
                    3 => upright[right - column, bottom - row],
                    4 => upright[column, bottom - row],
                    5 => upright[row, column],
                    6 => upright[right - row, column],
                    7 => upright[right - row, bottom - column],
                    8 => upright[row, bottom - column],
                    _ => throw new ArgumentOutOfRangeException(nameof(orientation))
                };
            }
        }

        return stored;
    }

    private static Image<Rgba32> CreateGradient(int width, int height)
    {
        var image = new Image<Rgba32>(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                image[x, y] = new Rgba32((byte)(x * 20), (byte)(y * 40), 128);
            }
        }

        return image;
    }

    private static Image<Rgba32> CreateImageWithTwoFrames()
    {
        var image = new Image<Rgba32>(Width, Height, Color.Black);
        for (int x = 5; x < 8; x++)
        {
            // Something for EntropyCrop to keep.
            image[x, 3] = Color.White;
        }

        image.Frames.AddFrame(image.Frames.RootFrame);
        image.Metadata.ExifProfile = CreateExif(image.Size(), 6);
        image.Frames[0].Metadata.ExifProfile = CreateExif(image.Size(), 6);
        image.Frames[1].Metadata.ExifProfile = CreateExif(image.Size(), 8);
        return image;
    }

    private static ExifProfile CreateExif(Size size, ushort orientation)
    {
        var profile = new ExifProfile();
        profile.SetValue(ExifTag.Make, "Canon");
        profile.SetValue(ExifTag.Orientation, orientation);
        profile.SetValue(ExifTag.PixelXDimension, size.Width);
        profile.SetValue(ExifTag.PixelYDimension, size.Height);
        return profile;
    }

    private static Image<Rgba32> LoadJpegWithOrientation(ushort orientation)
    {
        using var image = new Image<Rgba32>(40, 20);
        image.Metadata.ExifProfile = CreateExif(image.Size(), orientation);
        return SaveAndLoadJpeg(image);
    }

    private static Image<Rgba32> SaveAndLoadJpeg(Image image)
    {
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return Image.Load<Rgba32>(stream.ToArray());
    }

    private static Image<Rgba32> Process(Image<Rgba32> image, bool clone, Action<IImageProcessingContext> operation)
    {
        if (clone)
        {
            return image.Clone(operation);
        }

        image.Mutate(operation);
        return image;
    }

    private static ushort? GetOrientation(ExifProfile profile) => profile.GetValue(ExifTag.Orientation)?.Value;

    private static IEnumerable<ExifProfile> GetExifProfiles(Image image)
        => image.Frames.Cast<ImageFrame>().Select(x => x.Metadata.ExifProfile).Prepend(image.Metadata.ExifProfile);

    private static string[] DescribeMetadata(Image image)
        => GetExifProfiles(image)
            .Select(profile => profile is null ? "none" : string.Join(", ", profile.Values.OrderBy(v => (ushort)v.Tag).Select(v => $"{v.Tag}={v.GetValue()}")))
            .ToArray();

    private readonly struct TransposeSwizzler : ISwizzler
    {
        public TransposeSwizzler(Size destinationSize) => this.DestinationSize = destinationSize;

        public Size DestinationSize { get; }

        public Point Transform(Point point) => new(point.Y, point.X);
    }
}
