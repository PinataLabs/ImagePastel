// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using PinataLabs.ImagePastel.Common.Helpers;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.Processing.Processors.Transforms;

namespace PinataLabs.ImagePastel.Formats;

/// <summary>
/// Selects the Exif and XMP that an encoder writes for an image: the image's own or, if it has none, those of the root frame.
/// The TIFF decoder sets them on the frames only.
/// </summary>
internal static class EncoderProfiles
{
    /// <summary>
    /// Gets a copy of the Exif to write, with the resolution of the image metadata.
    /// </summary>
    /// <param name="image">The image to encode.</param>
    /// <returns>The profile, or <see langword="null"/> if there is none to write.</returns>
    public static ExifProfile GetExif(Image image)
    {
        ExifProfile profile = image.Metadata.ExifProfile?.DeepClone();
        if (profile is null)
        {
            return CopyFrameExif(image);
        }

        RemoveSourceCopies(profile);
        if (profile.Values.Count == 0)
        {
            return null;
        }

        profile.Sync(image.Metadata);
        return profile;
    }

    /// <summary>
    /// Gets the XMP to write.
    /// </summary>
    /// <param name="image">The image to encode.</param>
    /// <returns>The profile, or <see langword="null"/> if there is none to write.</returns>
    public static XmpProfile GetXmp(Image image)
    {
        if (image.Metadata.XmpProfile is not null)
        {
            return image.Metadata.XmpProfile;
        }

        XmpProfile frameProfile = image.Frames.RootFrame.Metadata.XmpProfile;
        return frameProfile?.Data?.Length > 0 ? frameProfile : null;
    }

    private static void RemoveSourceCopies(ExifProfile profile)
    {
        // A damaged file can have the same tag more than once, and RemoveValue removes one value.
        foreach (IExifValue entry in profile.Values.Where(value => TiffExifTags.IsSourceCopy(value.Tag)).ToArray())
        {
            profile.RemoveValue(entry.Tag);
        }
    }

    private static ExifProfile CopyFrameExif(Image image)
    {
        ExifProfile frameProfile = image.Frames.RootFrame.Metadata.ExifProfile;
        if (frameProfile is null)
        {
            return null;
        }

        var values = new List<IExifValue>();
        var tags = new HashSet<ExifTag>();
        foreach (IExifValue entry in frameProfile.Values)
        {
            if (TiffExifTags.CanCopy(entry) && !TiffExifTags.IsTiffOnly(entry.Tag) && tags.Add(entry.Tag))
            {
                values.Add(entry.DeepClone());
            }
        }

        if (values.Count == 0)
        {
            return null;
        }

        var profile = new ExifProfile(values, Array.Empty<ExifTag>()) { Parts = frameProfile.Parts };
        SetResolution(profile, image.Metadata);

        // Processors that resize the image do not update these tags in the Exif of the frame.
        TransformProcessorHelpers.UpdateDimensionalMetadata(profile, image.Size());
        return profile;
    }

    private static void SetResolution(ExifProfile profile, ImageMetadata metadata)
    {
        ExifResolutionValues resolution = UnitConverter.GetExifResolutionValues(
            metadata.ResolutionUnits,
            metadata.HorizontalResolution,
            metadata.VerticalResolution);

        // For an aspect ratio, GetExifResolutionValues has no values. Exif stores the ratio in the same tags.
        Replace(profile, ExifTag.XResolution, new Rational(resolution.HorizontalResolution ?? metadata.HorizontalResolution));
        Replace(profile, ExifTag.YResolution, new Rational(resolution.VerticalResolution ?? metadata.VerticalResolution));
        Replace(profile, ExifTag.ResolutionUnit, resolution.ResolutionUnit);
    }

    private static void Replace<TValueType>(ExifProfile profile, ExifTag<TValueType> tag, TValueType value)
    {
        // The entry of the file can have another data type, so it is not reused.
        profile.RemoveValue(tag);
        profile.SetValue(tag, value);
    }
}
