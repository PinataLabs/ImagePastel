// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Processing.Processors.Transforms;

/// <summary>
/// Adjusts an image so that its orientation is suitable for viewing. Adjustments are based on EXIF metadata embedded in the image.
/// </summary>
/// <typeparam name="TPixel">The pixel format.</typeparam>
internal class AutoOrientProcessor<TPixel> : ImageProcessor<TPixel>
    where TPixel : unmanaged, IPixel<TPixel>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AutoOrientProcessor{TPixel}"/> class.
    /// </summary>
    /// <param name="configuration">The configuration which allows altering default behaviour or extending the library.</param>
    /// <param name="source">The source <see cref="Image{TPixel}"/> for the current processor instance.</param>
    /// <param name="sourceRectangle">The source area to process for the current processor instance.</param>
    public AutoOrientProcessor(Configuration configuration, Image<TPixel> source, Rectangle sourceRectangle)
        : base(configuration, source, sourceRectangle)
    {
    }

    /// <summary>
    /// Gets the orientations. The index is the number of clockwise quarter turns that make the image upright,
    /// plus 4 if the image must be flipped horizontally before them.
    /// </summary>
    private static ReadOnlySpan<ushort> OrientationsByTurn =>
    [
        ExifOrientationMode.TopLeft,
        ExifOrientationMode.RightTop,
        ExifOrientationMode.BottomRight,
        ExifOrientationMode.LeftBottom,
        ExifOrientationMode.TopRight,
        ExifOrientationMode.RightBottom,
        ExifOrientationMode.BottomLeft,
        ExifOrientationMode.LeftTop
    ];

    /// <inheritdoc/>
    protected override void BeforeImageApply()
    {
        ExifProfile imageProfile = this.Source.Metadata.ExifProfile;
        ushort imageOrientation = GetOrientation(imageProfile);
        ushort orientation = imageOrientation == ExifOrientationMode.Unknown
            ? GetOrientation(this.Source.Frames.RootFrame.Metadata.ExifProfile)
            : imageOrientation;

        if (orientation is ExifOrientationMode.Unknown or ExifOrientationMode.TopLeft)
        {
            if (HasOrientationTag(imageProfile))
            {
                SetOrientation(imageProfile, ExifOrientationMode.TopLeft);
            }

            return;
        }

        this.MakeUpright(orientation, new OrientationTags(this.Source, orientation, imageOrientation));
    }

    /// <inheritdoc/>
    protected override void OnFrameApply(ImageFrame<TPixel> sourceBase)
    {
        // All processing happens at the image level within BeforeImageApply();
    }

    private static bool HasOrientationTag(ExifProfile profile) => profile?.GetValue(ExifTag.Orientation) is not null;

    private static ushort GetOrientation(ExifProfile profile)
        => profile?.GetValue(ExifTag.Orientation)?.Value is ushort orientation and >= ExifOrientationMode.TopLeft and <= ExifOrientationMode.LeftBottom
            ? orientation
            : ExifOrientationMode.Unknown;

    private static void SetOrientation(ExifProfile profile, ushort orientation)
    {
        // A damaged profile can have the tag more than once.
        while (profile.RemoveValue(ExifTag.Orientation))
        {
        }

        profile.SetValue(ExifTag.Orientation, orientation);
    }

    /// <summary>
    /// Gets the orientation of pixels that were turned as <paramref name="applied"/> requires, but have <paramref name="orientation"/>.
    /// </summary>
    /// <param name="orientation">The orientation of the pixels before the turn.</param>
    /// <param name="applied">The orientation that the turn makes upright.</param>
    /// <returns>The orientation with which the turned pixels display as before.</returns>
    private static ushort GetRemainingOrientation(ushort orientation, ushort applied)
    {
        int turn = OrientationsByTurn.IndexOf(orientation);
        int appliedTurn = OrientationsByTurn.IndexOf(applied);

        // A flip reverses the direction of the quarter turns on one side of it.
        int flip = (turn ^ appliedTurn) & 4;
        int quarterTurns = (flip == 0 ? turn - appliedTurn : turn + appliedTurn) & 3;
        return OrientationsByTurn[flip | quarterTurns];
    }

    private void MakeUpright(ushort orientation, OrientationTags tags)
    {
        Size size = this.SourceRectangle.Size;
        switch (orientation)
        {
            case ExifOrientationMode.TopRight:
                this.Turn(orientation, new FlipProcessor(FlipMode.Horizontal), tags);
                break;

            case ExifOrientationMode.BottomRight:
                this.Turn(orientation, new RotateProcessor((int)RotateMode.Rotate180, size), tags);
                break;

            case ExifOrientationMode.BottomLeft:
                this.Turn(orientation, new FlipProcessor(FlipMode.Vertical), tags);
                break;

            // The rotation is first because it allocates memory, so it can fail. The horizontal flip does not allocate.
            case ExifOrientationMode.LeftTop:
                this.MakeUpright(ExifOrientationMode.RightTop, tags);
                this.MakeUpright(ExifOrientationMode.TopRight, tags);
                break;

            case ExifOrientationMode.RightTop:
                this.Turn(orientation, new RotateProcessor((int)RotateMode.Rotate90, size), tags);
                break;

            case ExifOrientationMode.RightBottom:
                this.MakeUpright(ExifOrientationMode.LeftBottom, tags);
                this.MakeUpright(ExifOrientationMode.TopRight, tags);
                break;

            case ExifOrientationMode.LeftBottom:
                this.Turn(orientation, new RotateProcessor((int)RotateMode.Rotate270, size), tags);
                break;
        }
    }

    private void Turn(ushort orientation, IImageProcessor processor, OrientationTags tags)
    {
        processor.Execute(this.Configuration, this.Source, this.SourceRectangle);

        // Set last: RotateProcessor removes the tags, and a transform that fails must leave them as they were.
        tags.Update(orientation);
    }

    /// <summary>
    /// The orientation of the image and of each frame, or <see cref="ExifOrientationMode.Unknown"/> for one that needs no tag.
    /// </summary>
    private sealed class OrientationTags
    {
        private readonly Image<TPixel> source;
        private readonly ushort[] frameOrientations;
        private ushort imageOrientation;

        public OrientationTags(Image<TPixel> source, ushort orientation, ushort ownImageOrientation)
        {
            this.source = source;
            this.imageOrientation = HasOrientationTag(source.Metadata.ExifProfile) ? orientation : ExifOrientationMode.Unknown;
            this.frameOrientations = new ushort[source.Frames.Count];
            for (int i = 0; i < this.frameOrientations.Length; i++)
            {
                ExifProfile profile = source.Frames[i].Metadata.ExifProfile;
                ushort own = GetOrientation(profile);
                if (own != ExifOrientationMode.Unknown)
                {
                    this.frameOrientations[i] = own;
                }
                else if (ownImageOrientation == ExifOrientationMode.Unknown)
                {
                    // A page without the tag displays as it is stored.
                    this.frameOrientations[i] = ExifOrientationMode.TopLeft;
                }
                else if (HasOrientationTag(profile))
                {
                    this.frameOrientations[i] = ownImageOrientation;
                }
            }
        }

        public void Update(ushort applied)
        {
            if (this.imageOrientation != ExifOrientationMode.Unknown)
            {
                this.imageOrientation = GetRemainingOrientation(this.imageOrientation, applied);
                SetOrientation(this.source.Metadata.ExifProfile, this.imageOrientation);
            }

            for (int i = 0; i < this.frameOrientations.Length; i++)
            {
                if (this.frameOrientations[i] != ExifOrientationMode.Unknown)
                {
                    this.frameOrientations[i] = GetRemainingOrientation(this.frameOrientations[i], applied);
                    ImageFrameMetadata metadata = this.source.Frames[i].Metadata;
                    metadata.ExifProfile ??= new ExifProfile();
                    SetOrientation(metadata.ExifProfile, this.frameOrientations[i]);
                }
            }
        }
    }
}
