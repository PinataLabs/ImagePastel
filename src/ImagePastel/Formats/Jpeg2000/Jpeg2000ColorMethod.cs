// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>How a colour specification box gives the colour space.</summary>
public enum Jpeg2000ColorMethod
{
    /// <summary>An enumerated colour space (method 1).</summary>
    Enumerated = 1,

    /// <summary>A restricted ICC profile (method 2).</summary>
    RestrictedIcc = 2,

    /// <summary>Any ICC profile (method 3, JPX only).</summary>
    AnyIcc = 3,

    /// <summary>A vendor colour method (method 4, JPX only). Its bytes are in <see cref="Jpeg2000ColorSpecification.Data"/>.</summary>
    Vendor = 4,
}
