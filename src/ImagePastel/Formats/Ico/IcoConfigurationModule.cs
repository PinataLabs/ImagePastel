// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// Registers the encoders, decoder and format detector for Windows icons and cursors.
/// </summary>
public sealed class IcoConfigurationModule : IConfigurationModule
{
    /// <inheritdoc/>
    public void Configure(Configuration configuration)
    {
        var decoder = new IcoDecoder();
        configuration.ImageFormatsManager.SetEncoder(IcoFormat.Instance, new IcoEncoder());
        configuration.ImageFormatsManager.SetEncoder(CurFormat.Instance, new CurEncoder());
        configuration.ImageFormatsManager.SetDecoder(IcoFormat.Instance, decoder);
        configuration.ImageFormatsManager.SetDecoder(CurFormat.Instance, decoder);
        configuration.ImageFormatsManager.AddImageFormatDetector(new IcoImageFormatDetector());
    }
}
