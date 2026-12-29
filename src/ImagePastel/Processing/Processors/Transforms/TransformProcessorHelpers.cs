// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Processing.Processors.Transforms;

/// <summary>
/// Contains helper methods for working with transforms.
/// </summary>
internal static class TransformProcessorHelpers
{
    /// <summary>
    /// Updates the pixel dimensions in the Exif profiles of a transformed image and its frames.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="image">The image to update</param>
    public static void UpdateDimensionalMetadata<TPixel>(Image<TPixel> image)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        UpdateDimensionalMetadata(image.Metadata.ExifProfile, image.Size());
        foreach (ImageFrame<TPixel> frame in image.Frames)
        {
            UpdateDimensionalMetadata(frame.Metadata.ExifProfile, image.Size());
        }
    }

    /// <summary>
    /// Updates the pixel dimensions that an Exif profile has.
    /// </summary>
    /// <param name="profile">The profile to update, or <see langword="null"/>.</param>
    /// <param name="size">The size of the image.</param>
    public static void UpdateDimensionalMetadata(ExifProfile profile, Size size)
    {
        if (profile is null)
        {
            return;
        }

        // Only set the value if it already exists.
        if (profile.GetValue(ExifTag.PixelXDimension) != null)
        {
            profile.SetValue(ExifTag.PixelXDimension, size.Width);
        }

        if (profile.GetValue(ExifTag.PixelYDimension) != null)
        {
            profile.SetValue(ExifTag.PixelYDimension, size.Height);
        }
    }
}
