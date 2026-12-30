// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;

namespace PinataLabs.ImagePastel.ColorManagement.Icc;

/// <summary>
/// The target of one or more transforms. It reads the tables of the target profile once, and gives the converted
/// frames copies of the profile that share their bytes, so the cost does not grow with the number of frames.
/// </summary>
internal sealed class IccTransformTarget
{
    private byte[] bytes;
    private IccProfileInfo info;
    private IccRenderingIntent infoIntent;

    /// <summary>
    /// Initializes a new instance of the <see cref="IccTransformTarget"/> class.
    /// </summary>
    /// <param name="profile">The profile, or <see langword="null"/> for sRGB.</param>
    public IccTransformTarget(IccProfile profile) => this.Profile = profile;

    /// <summary>
    /// Gets the profile, or <see langword="null"/> for sRGB.
    /// </summary>
    public IccProfile Profile { get; }

    private byte[] Bytes => this.bytes ??= this.Profile.ToByteArray();

    /// <summary>
    /// Reads the profile for a rendering intent.
    /// </summary>
    /// <param name="intent">The rendering intent.</param>
    /// <param name="model">The model from the PCS to device values.</param>
    /// <returns>The profile information.</returns>
    /// <exception cref="InvalidImageContentException">The profile is corrupt.</exception>
    /// <exception cref="NotSupportedException">The engine does not support the profile.</exception>
    public IccProfileInfo Read(IccRenderingIntent intent, out IccProfileModel model)
    {
        if (this.info is null || this.infoIntent != intent)
        {
            this.info = IccProfileInfo.Read(this.Profile, "target", asSource: false, intent, out _);
            this.infoIntent = intent;
        }

        model = this.info.ReadModel(asSource: false, intent);
        return this.info;
    }

    /// <summary>
    /// Gets whether a profile has the bytes of the target.
    /// </summary>
    /// <param name="source">The profile to compare.</param>
    /// <returns><see langword="true"/> when the bytes are the same.</returns>
    public bool HasBytesOf(IccProfile source)
        => this.Profile is not null && source.ToByteArray().AsSpan().SequenceEqual(this.Bytes);

    /// <summary>
    /// Creates the profile of converted pixels.
    /// </summary>
    /// <returns>A new instance, or <see langword="null"/> for sRGB.</returns>
    public IccProfile CreateCopy() => this.Profile is null ? null : new IccProfile(this.Bytes);
}
