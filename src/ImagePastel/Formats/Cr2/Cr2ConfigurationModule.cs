// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Registers the decoder and format detector for Canon CR2 files. There is no encoder, so CR2 files cannot
/// be saved. A CR2 file is also a TIFF file, so CR2 detection takes precedence over TIFF detection.
/// </summary>
public sealed class Cr2ConfigurationModule : IConfigurationModule
{
    /// <inheritdoc/>
    public void Configure(Configuration configuration)
    {
        configuration.ImageFormatsManager.SetDecoder(Cr2Format.Instance, new Cr2Decoder());
        configuration.ImageFormatsManager.AddImageFormatDetectorBefore<Tiff.TiffImageFormatDetector>(new Cr2ImageFormatDetector());
    }
}
