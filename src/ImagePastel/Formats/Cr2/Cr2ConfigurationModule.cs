// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Registers the image decoders and mime type detectors for the Canon CR2 format. Configure it before
/// <see cref="Tiff.TiffConfigurationModule"/>, so that a CR2 file is not taken for a TIFF file:
/// <see cref="ImageFormatManager"/> offers its detectors newest first and the last one that knows a header
/// wins, so the module configured first does.
/// </summary>
internal sealed class Cr2ConfigurationModule : IConfigurationModule
{
    /// <inheritdoc/>
    public void Configure(Configuration configuration)
    {
        configuration.ImageFormatsManager.SetDecoder(Cr2Format.Instance, new Cr2Decoder());
        configuration.ImageFormatsManager.AddImageFormatDetector(new Cr2ImageFormatDetector());
    }
}
