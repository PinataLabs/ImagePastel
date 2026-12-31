// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Metadata.Profiles.Icc;

/// <summary>
/// A placeholder <see cref="IccMultiProcessElement"/> (might be used for future ICC versions)
/// </summary>
internal sealed class IccEAcsProcessElement : IccMultiProcessElement, IEquatable<IccEAcsProcessElement>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="IccEAcsProcessElement"/> class.
    /// </summary>
    /// <param name="inChannelCount">Number of input channels</param>
    /// <param name="outChannelCount">Number of output channels</param>
    /// <param name="expansionSignature">The signature of the future element that this element marks</param>
    public IccEAcsProcessElement(int inChannelCount, int outChannelCount, uint expansionSignature)
        : base(IccMultiProcessElementSignature.EAcs, inChannelCount, outChannelCount)
        => this.ExpansionSignature = expansionSignature;

    /// <summary>
    /// Gets the signature of the future element that this element marks
    /// </summary>
    public uint ExpansionSignature { get; }

    /// <inheritdoc />
    public override bool Equals(IccMultiProcessElement other)
        => base.Equals(other) && other is IccEAcsProcessElement element && this.ExpansionSignature == element.ExpansionSignature;

    /// <inheritdoc />
    public bool Equals(IccEAcsProcessElement other)
    {
        return this.Equals((IccMultiProcessElement)other);
    }
}
