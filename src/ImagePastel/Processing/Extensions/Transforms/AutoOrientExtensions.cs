// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Processing.Processors.Transforms;

namespace PinataLabs.ImagePastel.Processing;

/// <summary>
/// Defines extensions that allow the application of auto-orientation operations to an <see cref="Image"/>
/// using Mutate/Clone.
/// </summary>
public static class AutoOrientExtensions
{
    /// <summary>
    /// Adjusts an image so that its orientation is suitable for viewing. Adjustments are based on EXIF metadata embedded in the image.
    /// The orientation is that of the image or, if it has none, that of the root frame, which is where a TIFF has it.
    /// Every frame is turned by it. A frame with a different orientation gets the tag that is right for its new pixels.
    /// </summary>
    /// <param name="source">The image to auto rotate.</param>
    /// <returns>The <see cref="IImageProcessingContext"/> to allow chaining of operations.</returns>
    public static IImageProcessingContext AutoOrient(this IImageProcessingContext source)
        => source.ApplyProcessor(new AutoOrientProcessor());
}
