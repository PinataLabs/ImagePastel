// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Linq;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Tests.Processing.Processors.ColorManagement;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// The cost of the ICC profiles of all pages together is bounded by the size of the file (#657).
/// The tests count allocated bytes, not time.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderIccReadBudgetTests
{
    private const int ManyPages = 400;

    private const long MegaByte = 1024 * 1024;

    private static readonly byte[] Color = [128, 64, 32];

    private static readonly byte[] Inks = [200, 40, 90, 30];

    [Theory]
    [InlineData(ColorProfileConversion.ToSrgb, false)]
    [InlineData(ColorProfileConversion.ToTargetProfile, false)]
    [InlineData(ColorProfileConversion.ToSrgb, true)]
    [InlineData(ColorProfileConversion.ToTargetProfile, true)]
    public void Decode_ManyCostlyProfiles_HasBoundedCost(ColorProfileConversion conversion, bool cmyk)
    {
        byte[] file = CreateFileWithSharedBytes(CostlyProfile(LoadSource(cmyk)), ManyPages, cmyk);
        TiffDecoder options = CreateDecoder(conversion);
        Image.Load<Rgb24>(file).Dispose();

        long before = GC.GetAllocatedBytesForCurrentThread();
        using Image<Rgb24> image = Image.Load<Rgb24>(file, options);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // About 80 MB, or 900 MB when only each profile has a limit.
        Assert.InRange(allocated, 0, 250 * MegaByte);
        Assert.Equal(ManyPages, image.Frames.Count);
    }

    [Fact]
    public void Decode_RgbPagesOverTheBudget_LeavesEveryPageAsItIs()
    {
        byte[] profile = CostlyProfile(LoadSource(cmyk: false));
        using Image<Rgb24> converted = Image.Load<Rgb24>(CreateFileWithSharedBytes(profile, 2, cmyk: false), CreateDecoder(ColorProfileConversion.ToSrgb));
        using Image<Rgb24> image = Image.Load<Rgb24>(CreateFileWithSharedBytes(profile, ManyPages, cmyk: false), CreateDecoder(ColorProfileConversion.ToSrgb));

        Assert.All<ImageFrame<Rgb24>>(converted.Frames, frame => Assert.NotEqual(new Rgb24(128, 64, 32), frame[0, 0]));
        Assert.All<ImageFrame<Rgb24>>(image.Frames, frame =>
        {
            Assert.Equal(new Rgb24(128, 64, 32), frame[0, 0]);
            Assert.Equal(profile, frame.Metadata.IccProfile.ToByteArray().AsSpan(0, profile.Length).ToArray());
        });
    }

    // Every CMYK page is converted on its own, so a page over the budget has the colors of a page with an unusable profile.
    [Fact]
    public void Decode_CmykPagesOverTheBudget_UseTheFormula()
    {
        byte[] file = CreateFileWithSharedBytes(CostlyProfile(LoadSource(cmyk: true)), ManyPages, cmyk: true);
        using Image<Rgb24> formula = Image.Load<Rgb24>(file);
        using Image<Rgb24> image = Image.Load<Rgb24>(file, CreateDecoder(ColorProfileConversion.ToSrgb));

        Assert.NotEqual(formula.Frames[0][0, 0], image.Frames[0][0, 0]);
        Assert.Equal(formula.Frames[^1][0, 0], image.Frames[^1][0, 0]);
        Assert.NotNull(image.Frames[^1].Metadata.GetTiffMetadata().EmbeddedIccProfile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConvertColorProfile_ManyCostlyProfiles_ThrowsBeforeAnyPixelChanges(bool cloned)
    {
        byte[] file = CreateFileWithSharedBytes(CostlyProfile(LoadSource(cmyk: false), 50_000), ManyPages, cmyk: false);
        using Image<Rgb24> loaded = Image.Load<Rgb24>(file);
        using Image<Rgb24> image = cloned ? loaded.Clone() : loaded;

        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidImageContentException>(() => image.Mutate(x => x.ConvertColorProfileToSrgb()));

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 250 * MegaByte);
        Assert.All<ImageFrame<Rgb24>>(image.Frames, frame => Assert.Equal(new Rgb24(128, 64, 32), frame[0, 0]));
    }

    // A scan where every page has its own, different press profile. The part of the budget that does not grow with
    // the file pays for about a quarter of these pages.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_ManyDifferentRealCmykProfiles_ConvertsEveryPage(bool afterDecode)
    {
        const int Pages = 40;
        byte[] profile = LoadPressProfile();
        byte[] file = CreateFile(Enumerable.Range(0, Pages).Select(i => WithId(profile, i)).ToArray(), cmyk: true);
        using Image<Rgb24> single = Image.Load<Rgb24>(CreateFile([profile], cmyk: true), CreateDecoder(ColorProfileConversion.ToSrgb));

        if (afterDecode)
        {
            using Image<Rgba32> inks = new(1, 1, new Rgba32(200, 40, 90, 30));
            for (int i = 0; i < Pages; i++)
            {
                inks.Frames.AddFrame(inks.Frames.RootFrame).Metadata.IccProfile = new IccProfile(WithId(profile, i));
            }

            inks.Frames.RootFrame.Metadata.IccProfile = new IccProfile(profile);
            inks.Mutate(x => x.ConvertColorProfileToSrgb());
            Assert.All<ImageFrame<Rgba32>>(inks.Frames, frame => Assert.Equal(single[0, 0], frame[0, 0].Rgb));
            return;
        }

        using Image<Rgb24> image = Image.Load<Rgb24>(file, CreateDecoder(ColorProfileConversion.ToSrgb));
        Assert.Equal(Pages, image.Frames.Count);
        Assert.All<ImageFrame<Rgb24>>(image.Frames, frame => Assert.Equal(single[0, 0], frame[0, 0]));
    }

    // The repeated profile is stored once. Its pages together are longer than the file.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Decode_RepeatedProfileAndManyDifferentOnes_ConvertsEveryPage(bool cmyk, bool repeatedLast)
    {
        const int Repeats = 60;
        byte[][] profiles = LargeProfiles(30, cmyk);
        int[] pages = [.. new int[Repeats], .. Enumerable.Range(1, profiles.Length - 1)];
        byte[] file = CreateFile(profiles, repeatedLast ? pages.Reverse().ToArray() : pages, cmyk);
        using Image<Rgb24> single = Image.Load<Rgb24>(CreateFile([profiles[0]], cmyk), CreateDecoder(ColorProfileConversion.ToSrgb));

        using Image<Rgb24> image = Image.Load<Rgb24>(file, CreateDecoder(ColorProfileConversion.ToSrgb));

        Assert.Equal(pages.Length, image.Frames.Count);
        Assert.All<ImageFrame<Rgb24>>(image.Frames, frame => Assert.Equal(single[0, 0], frame[0, 0]));
        if (!cmyk)
        {
            using Image<Rgb24> loaded = Image.Load<Rgb24>(file);
            loaded.Mutate(x => x.ConvertColorProfileToSrgb());
            Assert.All<ImageFrame<Rgb24>>(loaded.Frames, frame => Assert.Equal(single[0, 0], frame[0, 0]));
        }
    }

    // More profiles than the cache holds, in turn, so most pages read their profile again.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_PagesThatEachStoreARepeatedProfile_ConvertsEveryPage(bool cmyk)
    {
        byte[][] profiles = LargeProfiles(20, cmyk);
        using Image<Rgb24> single = Image.Load<Rgb24>(CreateFile([profiles[0]], cmyk), CreateDecoder(ColorProfileConversion.ToSrgb));

        using Image<Rgb24> image = Image.Load<Rgb24>(CreateFile([.. profiles, .. profiles, .. profiles], cmyk), CreateDecoder(ColorProfileConversion.ToSrgb));

        Assert.Equal(3 * profiles.Length, image.Frames.Count);
        Assert.All<ImageFrame<Rgb24>>(image.Frames, frame => Assert.Equal(single[0, 0], frame[0, 0]));
    }

    [Fact]
    public void ConvertColorProfile_LastPagesOfFilesThatStoreTheirProfileOnce_ConvertsEveryFrame()
    {
        byte[][] profiles = LargeProfiles(24, cmyk: false);
        using Image<Rgb24> single = Image.Load<Rgb24>(CreateFile([profiles[0]], cmyk: false), CreateDecoder(ColorProfileConversion.ToSrgb));
        using Image<Rgb24> image = Image.Load<Rgb24>(CreateFile([profiles[0]], new int[5], cmyk: false));
        foreach (byte[] profile in profiles)
        {
            using Image<Rgb24> pages = Image.Load<Rgb24>(CreateFile([profile], new int[5], cmyk: false));
            image.Frames.AddFrame(pages.Frames[^1]);
        }

        image.Mutate(x => x.ConvertColorProfileToSrgb());

        Assert.All<ImageFrame<Rgb24>>(image.Frames, frame => Assert.Equal(single[0, 0], frame[0, 0]));
    }

    // Every page reads its profile again, but the file stores each profile once. Without a limit this takes gigabytes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_ManyPagesThatTakeTurnsWithCostlyProfiles_HasBoundedCost(bool cmyk)
    {
        byte[][] profiles = LargeProfiles(IccTransformCache.Capacity + 1, cmyk);
        byte[] file = CreateFile(profiles, Enumerable.Range(0, ManyPages).Select(i => i % profiles.Length).ToArray(), cmyk);
        TiffDecoder options = CreateDecoder(ColorProfileConversion.ToSrgb);
        Image.Load<Rgb24>(file).Dispose();

        long before = GC.GetAllocatedBytesForCurrentThread();
        using Image<Rgb24> image = Image.Load<Rgb24>(file, options);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 700 * MegaByte);
        Assert.Equal(ManyPages, image.Frames.Count);
    }

    // Each page has its own header and tag table. The data of all of them is at the end of the file.
    [Fact]
    public void Decode_CostlyProfilesThatOverlap_HasBoundedCost()
    {
        const int Pages = ManyPages / 2;
        byte[] file = CreateFileWithOverlappingProfiles(LoadSource(cmyk: false), Pages);
        TiffDecoder options = CreateDecoder(ColorProfileConversion.ToSrgb);
        Image.Load<Rgb24>(file).Dispose();

        long before = GC.GetAllocatedBytesForCurrentThread();
        using Image<Rgb24> image = Image.Load<Rgb24>(file, options);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 250 * MegaByte);
        Assert.Equal(Pages, image.Frames.Count);
    }

    // In its own process, because other tests allocate at the same time.
    [Fact]
    public void Decode_PagesThatKeepTheirProfiles_DoNotKeepTheEntries()
    {
        RemoteExecutorRunner.Invoke(RunTest).Dispose();

        static void RunTest()
        {
            // Each profile gives 800 KB of text. The last page cannot be converted, so no page is.
            byte[] profile = IccTestDataSharedReads.AddTags(LoadSource(cmyk: false), IccTestDataSharedReads.SharedText(400, 1000), 0);
            byte[] file = CreateFile(Enumerable.Range(0, 12).Select(i => WithId(profile, i)).Append(profile.AsSpan(0, 200).ToArray()).ToArray(), cmyk: false);
            Image.Load<Rgb24>(file, CreateDecoder(ColorProfileConversion.ToSrgb)).Dispose();

            long before = GC.GetTotalMemory(true);
            using Image<Rgb24> image = Image.Load<Rgb24>(file, CreateDecoder(ColorProfileConversion.ToSrgb));
            long held = GC.GetTotalMemory(true) - before;

            Assert.Equal(profile.Length, image.Frames[0].Metadata.IccProfile.ToByteArray().Length);
            Assert.True(held < MegaByte, $"{held} bytes held for a file of {file.Length} bytes");
        }
    }

    [Fact]
    public void ConvertColorProfile_ManyFramesToALargeTarget_ReadsTheTargetOnce()
    {
        const int Pages = 100;
        byte[] source = LoadSource(cmyk: false);
        IccProfile target = new(LoadPressProfile());
        using Image<Rgba32> image = Image.Load<Rgba32>(CreateFile(Enumerable.Range(0, Pages).Select(i => WithId(source, i)).ToArray(), cmyk: false));
        using Image<Rgba32> single = image.Clone(x => x.ConvertColorProfile(target));

        long before = GC.GetAllocatedBytesForCurrentThread();
        image.Mutate(x => x.ConvertColorProfile(target));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.InRange(allocated, 0, Pages * target.ToByteArray().Length / 2);
        Assert.NotSame(image.Frames[0].Metadata.IccProfile, image.Frames[1].Metadata.IccProfile);
        Assert.All<ImageFrame<Rgba32>>(image.Frames, frame =>
        {
            Assert.Equal(single[0, 0], frame[0, 0]);
            Assert.Equal(target.ToByteArray(), frame.Metadata.IccProfile.ToByteArray());
        });
    }

    private static byte[] LoadSource(bool cmyk)
        => ConvertColorProfileProcessorTests.LoadProfile(cmyk ? TestImages.Icc.TiffCmykTestProfile : TestImages.Icc.CompactAdobeRgbV2).ToByteArray();

    private static byte[] LoadPressProfile()
        => ConvertColorProfileProcessorTests.LoadProfile(TestImages.Icc.LittleCmsFakeCmykV4).ToByteArray();

    // Reading its tags uses up most of the limit for one profile.
    private static byte[] CostlyProfile(byte[] profile, int padding = 0)
        => IccTestDataSharedReads.AddTags(profile, [.. IccTestDataSharedReads.DistinctCultures(1800), .. new byte[padding]], 0);

    // Reading one costs almost 512 KiB, within the 8 times its size that it adds to the budget.
    private static byte[][] LargeProfiles(int count, bool cmyk)
    {
        byte[] profile = CostlyProfile(LoadSource(cmyk), 80_000);
        return Enumerable.Range(0, count).Select(i => WithId(profile, i)).ToArray();
    }

    private static byte[] WithId(byte[] profile, int id)
    {
        const int ProfileCreator = 80;
        byte[] copy = (byte[])profile.Clone();
        BinaryPrimitives.WriteInt32BigEndian(copy.AsSpan(ProfileCreator), id);
        return copy;
    }

    private static TiffDecoder CreateDecoder(ColorProfileConversion conversion)
        => new()
        {
            ColorProfileConversion = conversion,
            ColorProfileConversionTarget = ConvertColorProfileProcessorTests.LoadProfile(TestImages.Icc.CompactDisplayP3V4),
        };

    private static byte[] CreateFile(byte[][] profiles, bool cmyk)
    {
        byte[] pixel = cmyk ? Inks : Color;
        var builder = new TiffTestFileBuilder();
        foreach (byte[] profile in profiles)
        {
            builder.AddPage(pixel)
                .AddLong(ExifTagValue.ImageWidth, 1)
                .AddLong(ExifTagValue.ImageLength, 1)
                .AddShort(ExifTagValue.BitsPerSample, Enumerable.Repeat((ushort)8, pixel.Length).ToArray())
                .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)(cmyk ? TiffPhotometricInterpretation.Separated : TiffPhotometricInterpretation.Rgb))
                .AddShort(ExifTagValue.SamplesPerPixel, (ushort)pixel.Length)
                .AddEntry(ExifTagValue.IccProfile, ExifDataType.Undefined, (uint)profile.Length, profile);
        }

        return builder.Build();
    }

    // Stores the profile once. The profile of each page is one byte longer than that of the page before.
    private static byte[] CreateFileWithSharedBytes(byte[] profile, int pages, bool cmyk)
        => CreateFile([.. profile, .. new byte[pages]], Enumerable.Range(0, pages).Select(page => (0, profile.Length + page)).ToArray(), cmyk);

    private static byte[] CreateFileWithOverlappingProfiles(byte[] source, int pages)
    {
        const int FirstTagOffset = 136;
        byte[] shared = IccTestDataSharedReads.DistinctCultures(1800);
        byte[] profile = IccTestDataSharedReads.AddTags(source, shared, 0);
        int length = profile.Length - shared.Length;
        byte[] heads = new byte[pages * length];
        for (int page = 0; page < pages; page++)
        {
            Span<byte> head = heads.AsSpan(page * length, length);
            profile.AsSpan(0, length).CopyTo(head);
            BinaryPrimitives.WriteInt32BigEndian(head[FirstTagOffset..], (pages - page) * length);
        }

        return CreateFile([.. heads, .. shared], Enumerable.Range(0, pages).Select(page => (page * length, ((pages - page) * length) + shared.Length)).ToArray(), cmyk: false);
    }

    // Stores each profile once.
    private static byte[] CreateFile(byte[][] profiles, int[] profileOfPage, bool cmyk)
        => CreateFile(
            profiles.SelectMany(profile => profile).ToArray(),
            profileOfPage.Select(index => (profiles.Take(index).Sum(profile => profile.Length), profiles[index].Length)).ToArray(),
            cmyk);

    // Appends the data to the file, and gives each page a range of it as its profile.
    private static byte[] CreateFile(byte[] data, (int Offset, int Length)[] profileOfPage, bool cmyk)
    {
        byte[] file = CreateFile(Enumerable.Repeat(new byte[8], profileOfPage.Length).ToArray(), cmyk);
        int dataOffset = file.Length;
        file = [.. file, .. data];
        uint directory = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4));
        foreach ((int offset, int length) in profileOfPage)
        {
            int entry = (int)directory + 2;
            int end = entry + (BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan((int)directory)) * 12);
            while (BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(entry)) != (ushort)ExifTagValue.IccProfile)
            {
                entry += 12;
            }

            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(entry + 4), length);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(entry + 8), dataOffset + offset);
            directory = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(end));
        }

        return file;
    }
}
