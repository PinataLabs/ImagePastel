// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Metadata.Profiles.Icc;

/// <summary>
/// The memory to read all entries of a profile is bounded by the size of the profile, also when its tags
/// read the same bytes many times.
/// </summary>
[Trait("Profile", "Icc")]
public class IccReaderReadLimitTests
{
    private static readonly byte[] DisplayP3 = IccProfileFactory.CreateDisplayP3().ToByteArray();

    // Reads a profile once first, so that a test does not count what the runtime allocates for the first read.
    static IccReaderReadLimitTests() => _ = new IccProfile(DisplayP3).Entries;

    public static TheoryData<string> RepeatedReads => new()
    {
        "shared text",
        "distinct cultures",
        "profile descriptions",
        "profile identifiers",
        "response curves",
        "process element curves",
        "process element channels",
        "process element tables",
        "process element matrix",
        "table without output channels",
    };

    [Theory]
    [MemberData(nameof(RepeatedReads))]
    public void Entries_TagThatReadsItsDataManyTimes_IsDroppedAtLowCost(string name)
    {
        byte[] block = name switch
        {
            "shared text" => IccTestDataSharedReads.SharedText(2000, 60_000),
            "distinct cultures" => IccTestDataSharedReads.DistinctCultures(80_000),
            "profile descriptions" => IccTestDataSharedReads.RepeatedProfileDescription(300, 100, 6000),
            "profile identifiers" => IccTestDataSharedReads.SharedProfileIdentifier(300, 300, 6000),
            "response curves" => IccTestDataSharedReads.SharedResponseCurve(2000, 10_000),
            "process element curves" => IccTestDataSharedReads.SharedProcessElement(
                2000,
                IccTestDataSharedReads.SampledCurveSet(10_000)),
            "process element channels" => IccTestDataSharedReads.SharedProcessElement(1, IccTestDataSharedReads.SampledCurveSet(1000, 60_000)),
            "process element tables" => IccTestDataSharedReads.SharedProcessElement(1000, IccTestDataSharedReads.FloatClut(100)),
            "process element matrix" => IccTestDataSharedReads.SharedProcessElement(1, IccTestDataSharedReads.MatrixElement(8000)),
            "table without output channels" => IccTestDataSharedReads.Lut16WithoutOutputs(),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        byte[] data = IccTestDataSharedReads.AddTags(DisplayP3, block, 0);

        (IccTagDataEntry[] entries, long allocated) = ReadEntries(data);

        Assert.DoesNotContain(entries, e => e.TagSignature == FirstAddedTag);
        AssertAtMost((8 * 1024 * 1024) + (64L * data.Length), allocated);
    }

    [Theory]
    [InlineData("curv")]
    [InlineData("clro")]
    [InlineData("clrt")]
    [InlineData("scrn")]
    [InlineData("chrm")]
    [InlineData("desc")]
    [InlineData("crdi")]
    [InlineData("ncl2")]
    [InlineData("mAB ")]
    [InlineData("mBA ")]
    [InlineData("mft1")]
    [InlineData("mft2")]
    [InlineData("data")]
    [InlineData("text")]
    [InlineData("XYZ ")]
    [InlineData("sf32")]
    [InlineData("uf32")]
    [InlineData("ui08")]
    [InlineData("ui16")]
    [InlineData("ui32")]
    [InlineData("ui64")]
    [InlineData("zzzz")]
    public void Entries_ManyTagsWithOverlappingData_CostAtMostAsMuchAsTwenty(string type)
    {
        const int tags = 80;
        (byte[] block, int stride) = IccTestDataSharedReads.OverlappingTags(type, tags, 1_000_000);
        if (type is "mAB " or "mBA ")
        {
            IccTestDataSharedReads.WriteSharedClut(block, tags * stride);
        }

        byte[] one = IccTestDataSharedReads.AddTags(DisplayP3, block, 0);
        byte[] all = IccTestDataSharedReads.AddTags(DisplayP3, block, Enumerable.Range(0, tags).Select(i => i * stride).ToArray());

        long oneAllocated = ReadEntries(one).Allocated;
        long allAllocated = ReadEntries(all).Allocated;

        Assert.True(oneAllocated > 500_000, $"One tag allocated only {oneAllocated} bytes, so it did not read its data.");
        AssertAtMost(20 * oneAllocated, allAllocated);
    }

    [Theory]
    [InlineData("mAB ", false)]
    [InlineData("mAB ", true)]
    [InlineData("mBA ", false)]
    [InlineData("mBA ", true)]
    public void Entries_ManyTagsWithEmptyOrParametricCurves_CountsTheCurves(string type, bool parametric)
    {
        const int tags = 80;
        const int channels = 255;
        byte[] block = IccTestDataSharedReads.TagsWithSharedCurves(type, tags, channels, parametric);
        byte[] few = IccTestDataSharedReads.AddTags(DisplayP3, block, 0, 32);
        byte[] all = IccTestDataSharedReads.AddTags(DisplayP3, block, Enumerable.Range(0, tags).Select(i => i * 32).ToArray());

        Assert.Equal(new IccProfile(DisplayP3).Entries.Length + 2, new IccProfile(few).Entries.Length);

        // The curves of all tags count 80 * 3 * 255 * 16 bytes, more than the limit of 512 KiB.
        (IccTagDataEntry[] entries, _) = ReadEntries(all);
        Assert.InRange(entries.Count(e => e is IccLutAToBTagDataEntry or IccLutBToATagDataEntry), 1, tags - 1);
    }

    [Fact]
    public void Entries_TextSharedByManyLanguages_IsRead()
    {
        byte[] data = IccTestDataSharedReads.AddTags(DisplayP3, IccTestDataSharedReads.SharedText(200, 1000), 0);

        IccTagDataEntry[] entries = new IccProfile(data).Entries;

        IccMultiLocalizedUnicodeTagDataEntry text = Assert.IsType<IccMultiLocalizedUnicodeTagDataEntry>(entries[0]);
        Assert.Equal(200, text.Texts.Length);
        Assert.All(text.Texts, t => Assert.Equal(500, t.Text.Length));
    }

    [Fact]
    public void Decode_ProfileWithTagOverTheLimit_ConvertsWithTheOtherTags()
    {
        byte[] hostile = IccTestDataSharedReads.AddTags(DisplayP3, IccTestDataSharedReads.SharedProfileIdentifier(300, 300, 6000), 0);

        using Image<Rgb24> expected = LoadAsSrgb(DisplayP3);
        using Image<Rgb24> actual = LoadAsSrgb(hostile);

        using Image<Rgb24> unconverted = CreateImage(null);
        Assert.NotEqual(unconverted[3, 2], expected[3, 2]);
        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Fact]
    public void ProfileWhoseColorTagsAreOverTheLimit_IsTreatedAsCorrupt()
    {
        // The added tag uses up the limit, so the tags after it cannot be read.
        byte[] hostile = IccTestDataSharedReads.AddTags(
            IccProfileFactory.CreateAdobeRgbCompatible().ToByteArray(),
            IccTestDataSharedReads.SharedResponseCurve(60_000, 1),
            0);

        using (Image<Rgb24> loaded = LoadAsSrgb(hostile))
        {
            Assert.Equal(hostile, loaded.Metadata.IccProfile.ToByteArray());
            using Image<Rgb24> unchanged = CreateImage(null);
            ImageComparer.Exact.VerifySimilarity(unchanged, loaded);
        }

        using Image<Rgb24> image = CreateImage(hostile);
        Assert.Throws<InvalidImageContentException>(() => image.Mutate(x => x.ConvertColorProfileToSrgb()));

        using MemoryStream stream = new();
        Assert.Throws<NotSupportedException>(() => image.Save(stream, new JxlEncoder()));

        stream.SetLength(0);
        image.Save(stream, new JxlEncoder { Distance = 0 });
        stream.Position = 0;
        using Image<Rgb24> jxl = Image.Load<Rgb24>(stream);
        Assert.Equal(hostile, jxl.Metadata.IccProfile.ToByteArray());
    }

    private static IccProfileTag FirstAddedTag => (IccProfileTag)0x78303030; // x000

    private static (IccTagDataEntry[] Entries, long Allocated) ReadEntries(byte[] data)
    {
        IccProfile profile = new(data);
        long before = GC.GetAllocatedBytesForCurrentThread();
        IccTagDataEntry[] entries = profile.Entries;
        return (entries, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static void AssertAtMost(long limit, long allocated)
        => Assert.True(allocated <= limit, $"Allocated {allocated:N0} bytes, more than {limit:N0}.");

    private static Image<Rgb24> LoadAsSrgb(byte[] profile)
    {
        using Image<Rgb24> image = CreateImage(profile);
        using MemoryStream stream = new();
        image.SaveAsPng(stream);
        stream.Position = 0;
        return Image.Load<Rgb24>(stream, new PngDecoder { ColorProfileConversion = ColorProfileConversion.ToSrgb });
    }

    private static Image<Rgb24> CreateImage(byte[] profile)
    {
        Image<Rgb24> image = new(8, 8);
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                image[x, y] = new Rgb24((byte)(x * 30), (byte)(y * 30), 90);
            }
        }

        image.Metadata.IccProfile = profile is null ? null : new IccProfile(profile);
        return image;
    }
}
