// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.IO;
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
/// TIFF files with more different ICC profiles than the decoder keeps transforms for (#658).
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderManyIccProfilesTests
{
    private const int Pages = 3 * IccTransformCache.Capacity;

    private static readonly byte[] Inks = [200, 40, 90, 30];

    [Theory]
    [InlineData(ColorProfileConversion.None, false, 0)]
    [InlineData(ColorProfileConversion.ToSrgb, true, 0)]
    [InlineData(ColorProfileConversion.ToSrgb, false, IccTransformCache.Capacity)]
    [InlineData(ColorProfileConversion.ToTargetProfile, false, IccTransformCache.Capacity)]
    public void Decode_CmykPages_KeepsTransformsOnlyForAConversionAndNotForEachPage(ColorProfileConversion conversion, bool ignoreMetadata, int expected)
    {
        byte[] file = CreateCmykFile(Enumerable.Range(0, Pages).Select(i => WithId(TestImages.Icc.TiffCmykTestProfile, i)).ToArray());
        TiffDecoder options = CreateDecoder(conversion, ignoreMetadata);
        var decoder = new TiffDecoderCore(Configuration.Default, options);
        using var stream = new BufferedReadStream(Configuration.Default, new MemoryStream(file));

        using Image<Rgb24> image = decoder.Decode<Rgb24>(stream, TestContext.Current.CancellationToken);

        Assert.Equal(expected, decoder.CmykTransforms.Count);

        // The id of a profile does not change its colors, so every page has the pixel of a file with one page.
        using Image<Rgb24> single = Image.Load<Rgb24>(CreateCmykFile(WithId(TestImages.Icc.TiffCmykTestProfile, 0)), options);
        Assert.Equal(Pages, image.Frames.Count);
        Assert.All<ImageFrame<Rgb24>>(image.Frames, frame => Assert.Equal(single[0, 0], frame[0, 0]));
    }

    // The decoder keeps the bytes of a profile to find its transform again. The tables read from them can be many times larger.
    // In its own process, because other tests allocate at the same time.
    [Fact]
    public void Decode_CmykPages_DoesNotKeepTheTablesOfTheProfiles()
    {
        RemoteExecutorRunner.Invoke(RunTest).Dispose();

        static void RunTest()
        {
            byte[] file = CreateCmykFile(Enumerable.Range(0, IccTransformCache.Capacity).Select(i => WithId(TestImages.Icc.TiffCmykTestProfile, i)).ToArray());
            TiffDecoder options = CreateDecoder(ColorProfileConversion.ToSrgb);
            HeldAfterDecode(file, options);

            long held = HeldAfterDecode(file, options);

            // 4 times the file with only the profiles and their transforms, 11 times with the tables.
            Assert.True(held < 7 * file.Length, $"{held} bytes held for a file of {file.Length} bytes");
        }

        static long HeldAfterDecode(byte[] file, TiffDecoder options)
        {
            var decoder = new TiffDecoderCore(Configuration.Default, options);
            using var stream = new BufferedReadStream(Configuration.Default, new MemoryStream(file));
            long before = GC.GetTotalMemory(true);
            decoder.Decode<Rgb24>(stream, default).Dispose();
            long held = GC.GetTotalMemory(true) - before;
            GC.KeepAlive(decoder);
            return held;
        }
    }

    // transicc: Adobe RGB (128, 64, 32) -> sRGB 146.1484 61.7724 23.4316; ProPhoto -> 190.9341 53.3552 29.3194.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConvertToSrgb_RgbPages_ConvertsEachPageWithItsOwnProfile(bool afterDecode)
    {
        byte[] file = CreateRgbFile(CreateRgbProfiles());

        using Image<Rgb24> image = Image.Load<Rgb24>(file, CreateDecoder(afterDecode ? ColorProfileConversion.None : ColorProfileConversion.ToSrgb));
        if (afterDecode)
        {
            image.Mutate(x => x.ConvertColorProfileToSrgb());
        }

        Assert.Equal(Pages, image.Frames.Count);
        for (int i = 0; i < Pages; i++)
        {
            Assert.Equal(i % 2 == 0 ? new Rgb24(146, 62, 23) : new Rgb24(191, 53, 29), image.Frames[i][0, 0]);
            Assert.Null(image.Frames[i].Metadata.IccProfile);
        }
    }

    [Fact]
    public void Decode_LastRgbPageHasUnusableProfile_LeavesEveryPageAsItIs()
    {
        byte[][] profiles = CreateRgbProfiles();
        profiles[^1] = profiles[^1].AsSpan(0, 200).ToArray();

        using Image<Rgb24> image = Image.Load<Rgb24>(CreateRgbFile(profiles), CreateDecoder(ColorProfileConversion.ToSrgb));

        for (int i = 0; i < Pages; i++)
        {
            Assert.Equal(new Rgb24(128, 64, 32), image.Frames[i][0, 0]);
            Assert.Equal(profiles[i], image.Frames[i].Metadata.IccProfile.ToByteArray());
        }
    }

    private static byte[][] CreateRgbProfiles()
        => Enumerable.Range(0, Pages)
            .Select(i => WithId(i % 2 == 0 ? TestImages.Icc.CompactAdobeRgbV2 : TestImages.Icc.CompactProPhotoV4, i))
            .ToArray();

    // Makes a different profile for the same colors.
    private static byte[] WithId(string file, int id)
    {
        const int ProfileCreator = 80;
        byte[] profile = ConvertColorProfileProcessorTests.LoadProfile(file).ToByteArray();
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(ProfileCreator), id);
        return profile;
    }

    private static TiffDecoder CreateDecoder(ColorProfileConversion conversion, bool ignoreMetadata = false)
        => new()
        {
            ColorProfileConversion = conversion,
            ColorProfileConversionTarget = ConvertColorProfileProcessorTests.LoadProfile(TestImages.Icc.CompactDisplayP3V4),
            IgnoreMetadata = ignoreMetadata,
        };

    private static byte[] CreateCmykFile(params byte[][] profiles) => CreateFile(TiffPhotometricInterpretation.Separated, Inks, profiles);

    private static byte[] CreateRgbFile(byte[][] profiles) => CreateFile(TiffPhotometricInterpretation.Rgb, [128, 64, 32], profiles);

    private static byte[] CreateFile(TiffPhotometricInterpretation photometric, byte[] pixel, byte[][] profiles)
    {
        var builder = new TiffTestFileBuilder();
        foreach (byte[] profile in profiles)
        {
            builder.AddPage(pixel)
                .AddLong(ExifTagValue.ImageWidth, 1)
                .AddLong(ExifTagValue.ImageLength, 1)
                .AddShort(ExifTagValue.BitsPerSample, Enumerable.Repeat((ushort)8, pixel.Length).ToArray())
                .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)photometric)
                .AddShort(ExifTagValue.SamplesPerPixel, (ushort)pixel.Length)
                .AddEntry(ExifTagValue.IccProfile, ExifDataType.Undefined, (uint)profile.Length, profile);
        }

        return builder.Build();
    }
}
