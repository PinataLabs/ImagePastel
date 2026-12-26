// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Numerics;

namespace PinataLabs.ImagePastel.Processing.Processors.Transforms;

/// <summary>
/// Defines a rotation applicable to an <see cref="Image"/>.
/// </summary>
public sealed class RotateProcessor : AffineTransformProcessor
{
    /// <summary>
    /// Initializes a new instance of the <see cref="RotateProcessor"/> class.
    /// </summary>
    /// <param name="degrees">The angle of rotation in degrees.</param>
    /// <param name="sourceSize">The source image size</param>
    public RotateProcessor(float degrees, Size sourceSize)
        : this(degrees, KnownResamplers.Bicubic, sourceSize)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RotateProcessor"/> class.
    /// </summary>
    /// <param name="degrees">The angle of rotation in degrees.</param>
    /// <param name="sampler">The sampler to perform the rotating operation.</param>
    /// <param name="sourceSize">The source image size</param>
    public RotateProcessor(float degrees, IResampler sampler, Size sourceSize)
        : this(
            degrees,
            TransformUtils.CreateRotationMatrixDegrees(degrees, sourceSize),
            sampler,
            sourceSize)
    {
    }

    // Helper constructor
    private RotateProcessor(float degrees, Matrix3x2 rotationMatrix, IResampler sampler, Size sourceSize)
        : base(rotationMatrix, sampler, GetRotatedSize(degrees, rotationMatrix, sourceSize))
        => this.Degrees = degrees;

    /// <summary>
    /// Gets the angle of rotation in degrees.
    /// </summary>
    public float Degrees { get; }

    /// <inheritdoc />
    public override ICloningImageProcessor<TPixel> CreatePixelSpecificCloningProcessor<TPixel>(Configuration configuration, Image<TPixel> source, Rectangle sourceRectangle)
        => new RotateProcessor<TPixel>(configuration, this, source, sourceRectangle);

    /// <summary>
    /// Returns whether an angle, wrapped to the 0-360 degree range, is the given right angle.
    /// </summary>
    /// <param name="degrees">The angle of rotation in degrees.</param>
    /// <param name="rightAngle">The right angle to compare with: 0, 90, 180 or 270.</param>
    /// <returns>The <see cref="bool"/>.</returns>
    internal static bool IsRightAngle(float degrees, int rightAngle)
    {
        float wrapped = WrapDegrees(degrees);

        // A tiny negative angle wraps to just below 360.
        return MathF.Abs(wrapped - rightAngle) < Constants.Epsilon
            || (rightAngle == 0 && 360 - wrapped < Constants.Epsilon);
    }

    /// <summary>
    /// Wraps a given angle in degrees so that it falls withing the 0-360 degree range
    /// </summary>
    /// <param name="degrees">The angle of rotation in degrees.</param>
    /// <returns>The <see cref="float"/>.</returns>
    private static float WrapDegrees(float degrees)
    {
        degrees %= 360;

        while (degrees < 0)
        {
            degrees += 360;
        }

        return degrees;
    }

    private static Size GetRotatedSize(float degrees, Matrix3x2 rotationMatrix, Size sourceSize)
    {
        Guard.IsTrue(sourceSize.Width > 0 && sourceSize.Height > 0, nameof(sourceSize), "Source size dimensions cannot be 0!");

        // The matrix is calculated in float, which does not hold every integer above 2^24.
        if (IsRightAngle(degrees, 0) || IsRightAngle(degrees, 180))
        {
            return sourceSize;
        }

        if (IsRightAngle(degrees, 90) || IsRightAngle(degrees, 270))
        {
            return new Size(sourceSize.Height, sourceSize.Width);
        }

        return TransformUtils.GetTransformedSize(sourceSize, rotationMatrix);
    }
}
