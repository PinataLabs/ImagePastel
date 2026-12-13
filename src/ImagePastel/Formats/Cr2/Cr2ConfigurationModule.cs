// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Registers the image decoders and mime type detectors for the Canon CR2 format. A CR2 header is a TIFF
/// header too, so the CR2 detector is placed ahead of any TIFF detector.
/// </summary>
internal sealed class Cr2ConfigurationModule : IConfigurationModule
{
    /// <inheritdoc/>
    public void Configure(Configuration configuration)
    {
        configuration.ImageFormatsManager.SetDecoder(Cr2Format.Instance, new Cr2Decoder());
        configuration.ImageFormatsManager.AddImageFormatDetectorBefore<Tiff.TiffImageFormatDetector>(new Cr2ImageFormatDetector());
    }
}
