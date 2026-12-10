// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// Registers the image decoder and image format detector for the JPEG 2000 format. There is no encoder.
/// </summary>
public sealed class Jpeg2000ConfigurationModule : IConfigurationModule
{
    /// <inheritdoc/>
    public void Configure(Configuration configuration)
    {
        configuration.ImageFormatsManager.SetDecoder(Jpeg2000Format.Instance, new Jpeg2000Decoder());
        configuration.ImageFormatsManager.AddImageFormatDetector(new Jpeg2000ImageFormatDetector());
    }
}
