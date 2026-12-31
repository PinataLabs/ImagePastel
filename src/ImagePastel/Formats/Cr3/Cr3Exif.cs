// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Canon;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Makes one Exif profile from the CMT1 (IFD0), CMT2 (Exif) and CMT4 (GPS) blocks. CMT3, the MakerNote, is left
/// out: its offsets count from its own block, so they would point elsewhere in a profile.
/// </summary>
internal static class Cr3Exif
{
    // The storage tags say how a picture is stored, which is wrong for any image that carries this profile.
    private static readonly ExifTag[] ExcludedTags =
    {
        ExifTag.ImageWidth,
        ExifTag.ImageLength,
        ExifTag.BitsPerSample,
        ExifTag.Compression,
        ExifTag.StripOffsets,
        ExifTag.StripByteCounts,

        // An offset into the block it came from. CR2 has no such tag to follow.
        ExifTag.SubIFDs,
    };

    /// <summary>
    /// Reads the profile.
    /// </summary>
    /// <param name="stream">The stream of the file.</param>
    /// <param name="container">The container.</param>
    /// <returns>The profile, or null when the file has none of the three blocks.</returns>
    /// <exception cref="InvalidImageContentException">A block is broken.</exception>
    public static ExifProfile Read(Stream stream, Cr3Container container)
    {
        Cr3Range?[] blocks = { container.Ifd0Block, container.ExifBlock, container.GpsBlock };
        if (container.Ifd0Block is null && container.ExifBlock is null && container.GpsBlock is null)
        {
            return null;
        }

        var values = new List<IExifValue>();
        var invalidTags = new List<ExifTag>();
        var tags = new HashSet<ExifTag>(ExcludedTags);
        foreach (Cr3Range? block in blocks)
        {
            if (block is not { } range)
            {
                continue;
            }

            byte[] bytes = range.ReadBytes(stream, CanonTiffBlock.MaxLength);
            CanonTiffBlock.Check(bytes);
            var reader = new ExifReader(bytes);
            foreach (IExifValue value in reader.ReadValues())
            {
                // The first block that has a tag wins.
                if (tags.Add(value.Tag))
                {
                    values.Add(value);
                }
            }

            invalidTags.AddRange(reader.InvalidTags);
        }

        return new ExifProfile(values, invalidTags);
    }

    /// <summary>
    /// Reads only the camera model, for a caller that ignores the profile.
    /// </summary>
    /// <param name="stream">The stream of the file.</param>
    /// <param name="container">The container.</param>
    /// <returns>The Exif Model, or null when the CMT1 block is missing, broken or has none.</returns>
    public static string ReadModel(Stream stream, Cr3Container container)
    {
        if (container.Ifd0Block is not { } range)
        {
            return null;
        }

        try
        {
            byte[] bytes = range.ReadBytes(stream, CanonTiffBlock.MaxLength);
            CanonTiffBlock.Check(bytes);
            return new ExifReader(bytes).ReadValues().FirstOrDefault(v => v.Tag == ExifTag.Model)?.GetValue() as string;
        }
        catch (InvalidImageContentException)
        {
            // The caller ignores the Exif, so a broken block does not make the file invalid.
            return null;
        }
    }
}
