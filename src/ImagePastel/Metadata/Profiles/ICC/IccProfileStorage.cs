// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Metadata.Profiles.Icc;

/// <summary>
/// The place in a file where a profile is stored. The profiles of all pages that point to it share one instance, so an
/// <see cref="IccReadBudget"/> can count it once.
/// </summary>
internal sealed class IccProfileStorage
{
    /// <summary>
    /// Initializes a new instance of the <see cref="IccProfileStorage"/> class.
    /// </summary>
    /// <param name="length">The number of bytes that the place adds to the budget.</param>
    public IccProfileStorage(long length) => this.Length = length;

    /// <summary>
    /// Gets the number of bytes that the place adds to the budget. This is less than the length of the profile when
    /// profiles overlap in the file.
    /// </summary>
    public long Length { get; }
}
