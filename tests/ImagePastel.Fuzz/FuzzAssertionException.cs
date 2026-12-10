// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Fuzz;

/// <summary>A broken property of a decoded image. The harness owns the type, so no oracle can mistake it for a rejection.</summary>
internal sealed class FuzzAssertionException : Exception
{
    public FuzzAssertionException(string message)
        : base(message)
    {
    }
}
