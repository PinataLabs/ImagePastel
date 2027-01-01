// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Bmp;
using PinataLabs.ImagePastel.Formats.Gif;
using PinataLabs.ImagePastel.Formats.Ico;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Formats.Pbm;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Formats.Tga;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Iptc;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats;

/// <summary>
/// Tests that a save does not change the image.
/// </summary>
public class EncoderSideEffectTests
{
    private static readonly Dictionary<string, IImageEncoder> Encoders = new()
    {
        { "bmp", new BmpEncoder() },
        { "cur", new CurEncoder() },
        { "gif", new GifEncoder() },
        { "ico", new IcoEncoder() },
        { "jpeg", new JpegEncoder() },
        { "jxl", new JxlEncoder() },
        { "pbm", new PbmEncoder() },
        { "png", new PngEncoder() },
        { "tga", new TgaEncoder() },
        { "tiff", new TiffEncoder() },
        { "webp lossy", new WebpEncoder { FileFormat = WebpFileFormatType.Lossy } },
        { "webp lossless", new WebpEncoder { FileFormat = WebpFileFormatType.Lossless } },
        { "webp", new WebpEncoder() },
    };

    public enum Location
    {
        Image,
        Frames,
        Both,
    }

    public static IEnumerable<object[]> Saves
        => from format in Encoders.Keys
           from location in Enum.GetValues<Location>()
           from async in new[] { false, true }
           select new object[] { format, location, async };

    [Theory]
    [MemberData(nameof(Saves))]
    public async Task Save_DoesNotChangeTheProfiles(string format, Location location, bool async)
    {
        using Image<Rgba32> image = CreateImage(location);
        List<string> before = Describe(image);

        await Save(image, format, async);

        Assert.Equal(before, Describe(image));

        // The tags cannot be read from the first state, so this also shows that reading still gives every value.
        foreach (ExifProfile profile in GetExifProfiles(image))
        {
            Assert.Equal("Canon", profile.GetValue(ExifTag.Make)?.Value);
            Assert.Equal(ExifTag.Artist, Assert.Single(profile.InvalidTags));
        }
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public async Task Save_DoesNotChangeEditedExif(string format, Location location, bool async)
    {
        using Image<Rgba32> image = CreateImage(location);
        foreach (ExifProfile profile in GetExifProfiles(image))
        {
            profile.SetValue(ExifTag.XResolution, new Rational(300, 1));
            profile.SetValue(ExifTag.PixelXDimension, 1000);
        }

        List<string> before = Describe(image);

        await Save(image, format, async);

        Assert.Equal(before, Describe(image));
    }

    [Fact]
    public void Save_DoesNotAddFormatMetadata()
    {
        // Adding to the metadata is not safe when two threads save one image.
        using Image<Rgba32> image = CreateImage(Location.Image);

        foreach (IImageEncoder encoder in Encoders.Values)
        {
            image.Save(new MemoryStream(), encoder);
        }

        ImageMetadata metadata = image.Metadata;
        Assert.Null(metadata.GetFormatMetadataOrNull(BmpFormat.Instance));
        Assert.Null(metadata.GetFormatMetadataOrNull(CurFormat.Instance));
        Assert.Null(metadata.GetFormatMetadataOrNull(GifFormat.Instance));
        Assert.Null(metadata.GetFormatMetadataOrNull(IcoFormat.Instance));
        Assert.Null(metadata.GetFormatMetadataOrNull(JpegFormat.Instance));
        Assert.Null(metadata.GetFormatMetadataOrNull(JxlFormat.Instance));
        Assert.Null(metadata.GetFormatMetadataOrNull(PbmFormat.Instance));
        Assert.Null(metadata.GetFormatMetadataOrNull(PngFormat.Instance));
        Assert.Null(metadata.GetFormatMetadataOrNull(TgaFormat.Instance));
        Assert.Null(metadata.GetFormatMetadataOrNull(TiffFormat.Instance));
        Assert.Null(metadata.GetFormatMetadataOrNull(WebpFormat.Instance));
        foreach (ImageFrame frame in image.Frames)
        {
            Assert.Null(frame.Metadata.GetFormatMetadataOrNull(GifFormat.Instance));
            Assert.Null(frame.Metadata.GetFormatMetadataOrNull(JxlFormat.Instance));
            Assert.Null(frame.Metadata.GetFormatMetadataOrNull(TiffFormat.Instance));
        }
    }

    private static Image<Rgba32> CreateImage(Location location)
    {
        var image = new Image<Rgba32>(4, 4);
        image.Frames.CreateFrame();
        if (location != Location.Frames)
        {
            image.Metadata.ExifProfile = CreateExif();
            image.Metadata.XmpProfile = CreateXmp();
            image.Metadata.IptcProfile = CreateIptc();
        }

        if (location != Location.Image)
        {
            foreach (ImageFrame frame in image.Frames)
            {
                frame.Metadata.ExifProfile = CreateExif();
                frame.Metadata.XmpProfile = CreateXmp();
                frame.Metadata.IptcProfile = CreateIptc();
            }
        }

        return image;
    }

    /// <summary>
    /// Creates a profile whose values are not read yet: Make with the text "Canon", and Artist with an unknown type.
    /// The thumbnail offset and the bytes at the end are lost if the profile is written again.
    /// </summary>
    private static ExifProfile CreateExif()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Encoding.ASCII.GetBytes("II*\0"));
        writer.Write(8);
        writer.Write((ushort)2);
        WriteEntry(ExifTagValue.Make, (ushort)ExifDataType.Ascii, 6, 38);
        WriteEntry(ExifTagValue.Artist, 99, 1, 0);
        writer.Write(0);
        writer.Write(Encoding.ASCII.GetBytes("Canon\0, not read"));
        return new ExifProfile(stream.ToArray()) { Parts = ExifParts.IfdTags | ExifParts.ExifTags };

        void WriteEntry(ExifTagValue tag, ushort type, int count, int value)
        {
            writer.Write((ushort)tag);
            writer.Write(type);
            writer.Write(count);
            writer.Write(value);
        }
    }

    private static XmpProfile CreateXmp() => new(Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"));

    private static IptcProfile CreateIptc()
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Byline, "author");
        profile.UpdateData();
        return profile;
    }

    private static async Task Save(Image image, string format, bool async)
    {
        using var stream = new MemoryStream();
        if (async)
        {
            await image.SaveAsync(stream, Encoders[format]);
        }
        else
        {
            image.Save(stream, Encoders[format]);
        }

        Assert.NotEqual(0, stream.Length);
    }

    private static IEnumerable<ExifProfile> GetExifProfiles(Image image)
        => image.Frames.Cast<ImageFrame>().Select(frame => frame.Metadata.ExifProfile).Prepend(image.Metadata.ExifProfile).Where(profile => profile is not null);

    // Values is not read here, because that changes the other members.
    private static List<string> Describe(Image image)
    {
        var lines = GetExifProfiles(image)
            .Select(profile => $"{Convert.ToHexString(profile.ToByteArray())} {profile.Parts} {string.Join(',', profile.InvalidTags)}")
            .ToList();
        lines.AddRange(image.Frames.Cast<ImageFrame>()
            .Select(frame => (frame.Metadata.XmpProfile, frame.Metadata.IptcProfile))
            .Prepend((image.Metadata.XmpProfile, image.Metadata.IptcProfile))
            .Where(profiles => profiles.XmpProfile is not null)
            .Select(profiles => $"{Convert.ToHexString(profiles.XmpProfile.ToByteArray())} {Convert.ToHexString(profiles.IptcProfile.Data)}"));
        return lines;
    }
}
