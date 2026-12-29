// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Registers the decoder and format detector for Canon CR3 files. There is no encoder, so CR3 files cannot
/// be saved.
/// </summary>
public sealed class Cr3ConfigurationModule : IConfigurationModule
{
    /// <inheritdoc/>
    public void Configure(Configuration configuration)
    {
        configuration.ImageFormatsManager.SetDecoder(Cr3Format.Instance, new Cr3Decoder());
        configuration.ImageFormatsManager.AddImageFormatDetector(new Cr3ImageFormatDetector());
    }
}
