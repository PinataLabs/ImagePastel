// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// The Canon MakerNote's SensorInfo (tag 0x00E0): the size of the sensor and the area the camera uses.
/// </summary>
internal readonly struct Cr2SensorInfo
{
    /// <summary>
    /// The number of values that hold the sensor size and the active area.
    /// </summary>
    public const int MinValueCount = BottomIndex + 1;

    /// <summary>
    /// The number of values that hold the black mask as well.
    /// </summary>
    public const int MaxValueCount = BlackMaskBottomIndex + 1;

    // ExifTool tag names, "Canon SensorInfo Tags": an int16u array with SensorWidth at index 1,
    // SensorHeight at 2, the Sensor Left, Top, Right and Bottom borders at 5 to 8 and the BlackMask Left,
    // Top, Right and Bottom borders at 9 to 12. A right or bottom border is the last column or row of its
    // area: on every sample, the sensor borders then give the size of the camera's own JPEG.
    private const int WidthIndex = 1;
    private const int HeightIndex = 2;
    private const int LeftIndex = 5;
    private const int TopIndex = 6;
    private const int RightIndex = 7;
    private const int BottomIndex = 8;
    private const int BlackMaskLeftIndex = 9;
    private const int BlackMaskTopIndex = 10;
    private const int BlackMaskRightIndex = 11;
    private const int BlackMaskBottomIndex = 12;

    private Cr2SensorInfo(Size sensorSize, Rectangle activeArea, Rectangle blackMask)
    {
        this.SensorSize = sensorSize;
        this.ActiveArea = activeArea;
        this.BlackMask = blackMask;
    }

    /// <summary>
    /// Gets the size of the whole sensor, masked borders included.
    /// </summary>
    public Size SensorSize { get; }

    /// <summary>
    /// Gets the active area: the photosites that form the image, which is the size of the camera's own JPEG.
    /// </summary>
    public Rectangle ActiveArea { get; }

    /// <summary>
    /// Gets the area beside the image that the camera names for calculating the black level, or an empty
    /// rectangle when it names none. The EOS samples name none; the PowerShot G12 sample does.
    /// </summary>
    public Rectangle BlackMask { get; }

    /// <summary>
    /// Reads the tag's values.
    /// </summary>
    /// <param name="values">
    /// The first values of the tag: <see cref="MaxValueCount"/> of them, or <see cref="MinValueCount"/> when
    /// the tag holds no black mask.
    /// </param>
    /// <returns>The sensor information.</returns>
    /// <exception cref="InvalidImageContentException">
    /// The sensor is empty, the active area is not inside the sensor or is smaller than 2x2, or the black
    /// mask is not inside the sensor.
    /// </exception>
    public static Cr2SensorInfo Parse(ReadOnlySpan<ushort> values)
    {
        int width = values[WidthIndex];
        int height = values[HeightIndex];
        if (width == 0 || height == 0)
        {
            throw new InvalidImageContentException("CR2 SensorInfo gives an empty sensor.");
        }

        // A CFA block is 2x2, so a smaller active area has no complete block.
        if (!TryGetArea(values.Slice(LeftIndex), width, height, out Rectangle activeArea) || activeArea.Width < 2 || activeArea.Height < 2)
        {
            throw new InvalidImageContentException(
                $"CR2 SensorInfo borders do not give an active area of at least 2x2 inside the {width}x{height} sensor.");
        }

        Rectangle blackMask = Rectangle.Empty;
        if (values.Length >= MaxValueCount
            && (values[BlackMaskLeftIndex] | values[BlackMaskTopIndex] | values[BlackMaskRightIndex] | values[BlackMaskBottomIndex]) != 0
            && !TryGetArea(values.Slice(BlackMaskLeftIndex), width, height, out blackMask))
        {
            throw new InvalidImageContentException($"CR2 SensorInfo black mask does not lie inside the {width}x{height} sensor.");
        }

        return new Cr2SensorInfo(new Size(width, height), activeArea, blackMask);
    }

    private static bool TryGetArea(ReadOnlySpan<ushort> borders, int width, int height, out Rectangle area)
    {
        int left = borders[0];
        int top = borders[1];
        int right = borders[2];
        int bottom = borders[3];
        area = Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
        return left <= right && top <= bottom && right < width && bottom < height;
    }
}
