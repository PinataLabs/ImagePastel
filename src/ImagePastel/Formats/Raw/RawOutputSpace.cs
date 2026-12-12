// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.ColorManagement.Icc;
using PinataLabs.ImagePastel.ColorSpaces.Conversion;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// What development needs to know about an output colour space: its primaries and white point, its transfer
/// curve and its pixel profile. The values match the profiles <see cref="IccProfileFactory"/> creates.
/// </summary>
internal sealed class RawOutputSpace
{
    private const float AdobeRgbGamma = 563 / 256F;

    // CIE D65 as ITU-R BT.709 and IEC 61966-2-1 give it.
    private static readonly (double X, double Y) D65 = (0.3127, 0.3290);

    // ROMM RGB, ISO 22028-2:2013: primaries and D50 white (x 0.3457, y 0.3585).
    private static readonly (double X, double Y)[] ProPhotoPrimaries = { (0.7347, 0.2653), (0.1596, 0.8404), (0.0366, 0.0001) };
    private static readonly (double X, double Y) ProPhotoWhite = (0.3457, 0.3585);

    // Adobe RGB (1998) Color Image Encoding, section 4.3.
    private static readonly (double X, double Y)[] AdobeRgbPrimaries = { (0.64, 0.33), (0.21, 0.71), (0.15, 0.06) };

    private static readonly RawOutputSpace[] Spaces =
    {
        new(RawOutputColorSpace.Srgb, IccStandardRgb.Rec709Primaries, D65, RawTransfer.Srgb, 0, null),
        new(RawOutputColorSpace.LinearSrgb, IccStandardRgb.Rec709Primaries, D65, RawTransfer.Linear, 0, IccProfileFactory.CreateLinearSrgb),
        new(RawOutputColorSpace.DisplayP3, IccStandardRgb.P3Primaries, D65, RawTransfer.Srgb, 0, IccProfileFactory.CreateDisplayP3),
        new(RawOutputColorSpace.AdobeRgb, AdobeRgbPrimaries, D65, RawTransfer.Gamma, AdobeRgbGamma, IccProfileFactory.CreateAdobeRgbCompatible),
        new(RawOutputColorSpace.ProPhotoRgb, ProPhotoPrimaries, ProPhotoWhite, RawTransfer.Gamma, 1.8F, CreateProPhotoProfile),
        new(RawOutputColorSpace.Rec2020, IccStandardRgb.Rec2020Primaries, D65, RawTransfer.Rec709, 0, IccProfileFactory.CreateRec2020),
        new(RawOutputColorSpace.CameraRgb, null, D65, RawTransfer.Linear, 0, null),
    };

    private readonly (double X, double Y)[] primaries;
    private readonly (double X, double Y) white;
    private readonly Func<IccProfile> createProfile;

    private RawOutputSpace(
        RawOutputColorSpace space,
        (double X, double Y)[] primaries,
        (double X, double Y) white,
        RawTransfer transfer,
        float gamma,
        Func<IccProfile> createProfile)
    {
        this.Space = space;
        this.primaries = primaries;
        this.white = white;
        this.Transfer = transfer;
        this.Gamma = gamma;
        this.createProfile = createProfile;
    }

    public RawOutputColorSpace Space { get; }

    public RawTransfer Transfer { get; }

    public float Gamma { get; }

    /// <summary>
    /// Gets a value indicating whether values pass through a colour matrix. Camera RGB does not.
    /// </summary>
    public bool UsesMatrix => this.primaries != null;

    public static RawOutputSpace For(RawOutputColorSpace space)
        => (int)space >= 0 && (int)space < Spaces.Length ? Spaces[(int)space] : throw new ArgumentOutOfRangeException(nameof(space), space, "Unknown output colour space.");

    /// <summary>
    /// Creates the pixel profile.
    /// </summary>
    /// <returns>The profile, or null for sRGB and camera RGB, which carry none.</returns>
    public IccProfile CreateProfile() => this.createProfile?.Invoke();

    /// <summary>
    /// Gets the matrix from XYZ under D65 to this space's linear RGB. A space with another white point gets a
    /// Bradford adaptation to it first.
    /// </summary>
    /// <returns>The matrix, row-major.</returns>
    public double[] XyzD65ToLinear()
    {
        double[] d65 = RawColorMath.WhiteXyz(D65.X, D65.Y);
        double[] spaceWhite = RawColorMath.WhiteXyz(this.white.X, this.white.Y);
        double[] toXyz = RawColorMath.RgbToXyz(this.primaries, spaceWhite);
        double[] fromXyz = RawColorMath.Invert(toXyz);
        return this.white == D65 ? fromXyz : RawColorMath.Multiply(fromXyz, RawColorMath.BradfordAdaptation(d65, spaceWhite));
    }

    /// <summary>
    /// Encodes linear values in place with the space's transfer curve. Inputs are not negative.
    /// </summary>
    /// <param name="row">The values.</param>
    public void Encode(Span<float> row)
    {
        switch (this.Transfer)
        {
            case RawTransfer.Srgb:
                for (int i = 0; i < row.Length; i++)
                {
                    float v = row[i];
                    row[i] = v <= 0.0031308F ? 12.92F * v : (1.055F * MathF.Pow(v, 1 / 2.4F)) - 0.055F;
                }

                break;
            case RawTransfer.Rec709:
                for (int i = 0; i < row.Length; i++)
                {
                    float v = row[i];
                    row[i] = v < 0.018F ? 4.5F * v : (1.099F * MathF.Pow(v, 0.45F)) - 0.099F;
                }

                break;
            case RawTransfer.Gamma:
                float exponent = 1 / this.Gamma;
                for (int i = 0; i < row.Length; i++)
                {
                    row[i] = MathF.Pow(row[i], exponent);
                }

                break;
        }
    }

    private static IccProfile CreateProPhotoProfile()
        => IccProfileFactory.CreateRgb(
            new RgbPrimariesChromaticityCoordinates(
                new CieXyChromaticityCoordinates((float)ProPhotoPrimaries[0].X, (float)ProPhotoPrimaries[0].Y),
                new CieXyChromaticityCoordinates((float)ProPhotoPrimaries[1].X, (float)ProPhotoPrimaries[1].Y),
                new CieXyChromaticityCoordinates((float)ProPhotoPrimaries[2].X, (float)ProPhotoPrimaries[2].Y)),
            new CieXyChromaticityCoordinates((float)ProPhotoWhite.X, (float)ProPhotoWhite.Y),
            IccToneCurve.Gamma(1.8F),
            description: "ProPhoto RGB");
}
