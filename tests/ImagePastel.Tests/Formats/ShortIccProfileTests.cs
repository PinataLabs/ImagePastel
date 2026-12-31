// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Bmp;
using PinataLabs.ImagePastel.Formats.Gif;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Tests.Formats.Png;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats;

/// <summary>
/// Loads files whose embedded ICC profile is cut to a few bytes. An ICC header has 128 bytes (ICC.1:2022, 7.2).
/// </summary>
[Trait("Profile", "Icc")]
public class ShortIccProfileTests
{
    private const int LongestProfile = 200;

    public static TheoryData<string, ColorProfileConversion> Files()
    {
        TheoryData<string, ColorProfileConversion> data = [];
        foreach (string file in new[] { "tiff rgb", "tiff gray", "tiff cmyk", "jpeg", "jpeg cmyk", "png", "gif", "bmp", "webp", "jp2" })
        {
            foreach (ColorProfileConversion conversion in Enum.GetValues<ColorProfileConversion>())
            {
                data.Add(file, conversion);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Decode_ProfileOfAnyShortLength_LeavesPixelsAsTheyAre(string file, ColorProfileConversion conversion)
    {
        IccProfile target = IccProfileFactory.CreateDisplayP3();
        byte[] profile = CreateProfile(file);
        using Image<Rgba32> expected = Image.Load<Rgba32>(CreateFile(file, null), CreateDecoder(file, ColorProfileConversion.None, null));

        // An empty profile makes the colour specification box of a JP2 file invalid.
        foreach (byte[] shortProfile in Shorten(profile).Skip(file == "jp2" ? 1 : 0))
        {
            using Image<Rgba32> image = Image.Load<Rgba32>(CreateFile(file, shortProfile), CreateDecoder(file, conversion, target));

            Assert.Equal(expected[0, 0], image[0, 0]);
        }
    }

    [Theory]
    [InlineData(TiffPhotometricInterpretation.Rgb)]
    [InlineData(TiffPhotometricInterpretation.BlackIsZero)]
    public void Decode_TiffWithShortProfile_KeepsTheProfile(TiffPhotometricInterpretation photometric)
    {
        byte[] profile = IccProfileFactory.CreateSrgb().ToByteArray()[..5];

        using Image<Rgba32> image = Image.Load<Rgba32>(CreateTiff(photometric, profile), new TiffDecoder { ColorProfileConversion = ColorProfileConversion.ToSrgb });

        Assert.Equal(profile, image.Metadata.IccProfile.ToByteArray());
        Assert.Equal(profile, image.Frames.RootFrame.Metadata.IccProfile.ToByteArray());
    }

    [Theory]
    [InlineData("rgb")]
    [InlineData("gray")]
    [InlineData("cmyk")]
    public void ConvertColorProfile_ProfileOfAnyShortLength_ThrowsInvalidImageContentException(string colors)
    {
        IccProfile target = IccProfileFactory.CreateDisplayP3();
        using Image<Rgba32> image = new(1, 1, new Rgba32(128, 64, 32));
        foreach (byte[] shortProfile in Shorten(CreateProfile(colors)))
        {
            image.Metadata.IccProfile = new IccProfile(shortProfile);
            Assert.Throws<InvalidImageContentException>(() => image.Mutate(x => x.ConvertColorProfile(target)));

            image.Metadata.IccProfile = null;
            Assert.Throws<InvalidImageContentException>(() => image.Mutate(x => x.ConvertColorProfile(new IccProfile(shortProfile))));
            Assert.Equal(new Rgba32(128, 64, 32), image[0, 0]);
        }
    }

    // Every length, and from 128 bytes also with a header that gives the short length as the size of the profile.
    private static IEnumerable<byte[]> Shorten(byte[] profile)
    {
        for (int length = 0; length <= LongestProfile; length++)
        {
            byte[] cut = profile[..length];
            yield return cut;
            if (length >= 128)
            {
                byte[] consistent = profile[..length];
                BinaryPrimitives.WriteInt32BigEndian(consistent, length);
                yield return consistent;
            }
        }
    }

    private static byte[] CreateProfile(string colors)
    {
        if (colors.EndsWith("cmyk", StringComparison.Ordinal))
        {
            return File.ReadAllBytes(TestFile.GetInputFileFullPath(TestImages.Icc.TiffCmykTestProfile));
        }

        IccProfile profile = colors.EndsWith("gray", StringComparison.Ordinal) ? IccProfileFactory.CreateGray(IccToneCurve.Gamma(1.8F)) : IccProfileFactory.CreateAdobeRgbCompatible();
        return profile.ToByteArray();
    }

    private static IImageDecoder CreateDecoder(string file, ColorProfileConversion conversion, IccProfile target)
        => file.Split(' ')[0] switch
        {
            "tiff" => new TiffDecoder { ColorProfileConversion = conversion, ColorProfileConversionTarget = target },
            "jpeg" => new JpegDecoder { ColorProfileConversion = conversion, ColorProfileConversionTarget = target },
            "png" => new PngDecoder { ColorProfileConversion = conversion, ColorProfileConversionTarget = target },
            "gif" => new GifDecoder { ColorProfileConversion = conversion, ColorProfileConversionTarget = target },
            "bmp" => new BmpDecoder { ColorProfileConversion = conversion, ColorProfileConversionTarget = target },
            "webp" => new WebpDecoder { ColorProfileConversion = conversion, ColorProfileConversionTarget = target },
            "jp2" => new Jpeg2000Decoder { ColorProfileConversion = conversion, ColorProfileConversionTarget = target },
            _ => throw new ArgumentOutOfRangeException(nameof(file)),
        };

    private static byte[] CreateFile(string file, byte[] profile)
        => file switch
        {
            "tiff rgb" => CreateTiff(TiffPhotometricInterpretation.Rgb, profile),
            "tiff gray" => CreateTiff(TiffPhotometricInterpretation.BlackIsZero, profile),
            "tiff cmyk" => CreateTiff(TiffPhotometricInterpretation.Separated, profile),
            "jpeg" => CreateJpeg(Encode(new JpegEncoder()), profile),
            "jpeg cmyk" => CreateJpeg(File.ReadAllBytes(TestFile.GetInputFileFullPath(TestImages.Jpeg.Baseline.MultiScanBaselineCMYK)), profile),
            "png" => CreatePng(profile),
            "gif" => CreateGif(profile),
            "bmp" => CreateBmp(profile),
            "webp" => Encode(new WebpEncoder { FileFormat = WebpFileFormatType.Lossless }, profile),
            "jp2" => CreateJp2(profile),
            _ => throw new ArgumentOutOfRangeException(nameof(file)),
        };

    private static byte[] Encode(IImageEncoder encoder, byte[] profile = null)
    {
        using Image<Rgb24> image = new(1, 1, new Rgb24(128, 64, 32));
        image.Metadata.IccProfile = profile is null ? null : new IccProfile(profile);
        using MemoryStream stream = new();
        image.Save(stream, encoder);
        return stream.ToArray();
    }

    private static byte[] CreateTiff(TiffPhotometricInterpretation photometric, byte[] profile)
    {
        byte[] pixel = photometric switch
        {
            TiffPhotometricInterpretation.BlackIsZero => [128],
            TiffPhotometricInterpretation.Separated => [200, 40, 90, 30],
            _ => [128, 64, 32],
        };
        TiffTestFileBuilder builder = new();
        var page = builder.AddPage(pixel)
            .AddLong(ExifTagValue.ImageWidth, 1)
            .AddLong(ExifTagValue.ImageLength, 1)
            .AddShort(ExifTagValue.BitsPerSample, Enumerable.Repeat((ushort)8, pixel.Length).ToArray())
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)photometric)
            .AddShort(ExifTagValue.SamplesPerPixel, (ushort)pixel.Length);
        if (profile is not null)
        {
            page.AddEntry(ExifTagValue.IccProfile, ExifDataType.Undefined, (uint)profile.Length, profile);
        }

        return builder.Build();
    }

    // Adds an APP2 segment after the SOI marker (ICC.1:2010, annex B.4).
    private static byte[] CreateJpeg(byte[] jpeg, byte[] profile)
        => profile is null
            ? jpeg
            : [0xFF, 0xD8, 0xFF, 0xE2, .. Jp2BoxWriter.U16(16 + profile.Length), .. "ICC_PROFILE\0"u8, 1, 1, .. profile, .. jpeg.AsSpan(2)];

    private static byte[] CreatePng(byte[] profile)
    {
        List<byte[]> chunks = [PngTestFileBuilder.Header(1, 1, 8, PngColorType.Rgb)];
        if (profile is not null)
        {
            chunks.Add(PngTestFileBuilder.Chunk("iCCP", [.. "icc\0\0"u8, .. PngTestFileBuilder.Zlib(profile)]));
        }

        chunks.Add(PngTestFileBuilder.Chunk("IDAT", PngTestFileBuilder.Zlib([0, 128, 64, 32])));
        chunks.Add(PngTestFileBuilder.End());
        return PngTestFileBuilder.Build(chunks.ToArray());
    }

    private static byte[] CreateGif(byte[] profile)
    {
        // A sub-block of length 0 ends the extension.
        byte[] data = profile is null or { Length: 0 } ? [] : [(byte)profile.Length, .. profile];
        byte[] extension = profile is null ? [] : [0x21, 0xFF, 11, .. "ICCRGBG1012"u8, .. data, 0];
        return
        [
            .. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 128, 64, 32, 0, 0, 0,
            .. extension,
            0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 0x01, 0, 0x3B
        ];
    }

    // A BITMAPV5HEADER with the profile after the only pixel.
    private static byte[] CreateBmp(byte[] profile)
    {
        const int headers = 14 + 124;
        byte[] file = new byte[headers + 4 + (profile?.Length ?? 0)];
        "BM"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), headers);
        Span<byte> info = file.AsSpan(14);
        BinaryPrimitives.WriteInt32LittleEndian(info, 124);
        BinaryPrimitives.WriteInt32LittleEndian(info[4..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(info[8..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(info[12..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(info[14..], 24);
        BinaryPrimitives.WriteInt32LittleEndian(info[20..], 4);
        new byte[] { 32, 64, 128 }.CopyTo(info[124..]);
        if (profile is not null)
        {
            "DEBM"u8.CopyTo(info[56..]);
            BinaryPrimitives.WriteInt32LittleEndian(info[112..], 124 + 4);
            BinaryPrimitives.WriteInt32LittleEndian(info[116..], profile.Length);
            profile.CopyTo(info[128..]);
        }

        return file;
    }

    private static byte[] CreateJp2(byte[] profile)
    {
        byte[] codestream = Jpeg2000Fixtures.ReadBytes("rgb_default.j2k");
        int width = BinaryPrimitives.ReadInt32BigEndian(codestream.AsSpan(8));
        int height = BinaryPrimitives.ReadInt32BigEndian(codestream.AsSpan(12));
        byte[] color = Jp2BoxWriter.EnumeratedColor(16);
        byte[][] boxes = profile is null
            ? [Jp2BoxWriter.ImageHeader(width, height, 3), color]
            : [Jp2BoxWriter.ImageHeader(width, height, 3), Jp2BoxWriter.IccColor(2, profile), color];
        return Jp2BoxWriter.Concat(Jp2BoxWriter.Signature(), Jp2BoxWriter.FileType(), Jp2BoxWriter.Header(boxes), Jp2BoxWriter.Codestream(codestream));
    }
}
