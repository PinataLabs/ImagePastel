// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Fuzz;

/// <summary>
/// The fuzz targets. Each returns what happened when nothing went wrong: fuzzing discards it, replay prints it, so
/// an input the decoder rejected reads differently from one it decoded.
/// </summary>
internal static class FuzzTargets
{
    public const string Codestream = "codestream";
    public const string Jp2 = "jp2";
    public const string Load = "load";

    public static readonly string[] All = [Codestream, Jp2, Load];

    // Big enough for the conformance seeds to decode, small enough that a hostile header costs milliseconds.
    private const long MaxSamples = 1L << 22;
    private const long MaxMemoryBytes = 256L * 1024 * 1024;

    public static bool IsKnown(string target) => Array.IndexOf(All, target) >= 0;

    public static string Run(string target, ReadOnlySpan<byte> data) => target switch
    {
        Codestream => DecodeRaw(data, isJp2: false),
        Jp2 => DecodeRaw(data, isJp2: true),
        Load => LoadImage(data),
        _ => throw new ArgumentException($"Unknown fuzz target '{target}'.", nameof(target)),
    };

    private static string DecodeRaw(ReadOnlySpan<byte> data, bool isJp2)
    {
        Jpeg2000RawDecoderOptions options = new() { MaxSamples = MaxSamples, MaxMemoryBytes = MaxMemoryBytes };
        Jpeg2000RawImage image;
        try
        {
            image = isJp2 ? Jpeg2000RawDecoder.DecodeJp2(data, options) : Jpeg2000RawDecoder.DecodeCodestream(data, options);
        }
        catch (Exception exception) when (IsRawRejection(exception))
        {
            return "rejected: " + exception.GetType().Name;
        }

        foreach (Jpeg2000Component component in image.Components)
        {
            CheckSamples(component);
        }

        return $"decoded {image.Width}x{image.Height}, {image.Components.Count} components";
    }

    private static string LoadImage(ReadOnlySpan<byte> data)
    {
        Jpeg2000Decoder decoder = new() { MaxSamples = MaxSamples, MaxMemoryBytes = MaxMemoryBytes };
        Image image;
        try
        {
            image = Image.Load(data.ToArray(), decoder);
        }
        catch (Exception exception) when (IsLoadRejection(exception))
        {
            return "rejected: " + exception.GetType().Name;
        }

        // The decoder claimed the input, so converting the pixels may not throw.
        using (image)
        using (Image<Rgba64> pixels = image.CloneAs<Rgba64>())
        {
            if (pixels.Width <= 0 || pixels.Height <= 0)
            {
                throw new FuzzAssertionException($"Image.Load returned a {pixels.Width}x{pixels.Height} image.");
            }

            return $"loaded {image.GetType().Name} {pixels.Width}x{pixels.Height}";
        }
    }

    // The raw decoder's documented exceptions: malformed input, a valid feature it does not support, and a
    // limit in the options. Anything else escaping, ArgumentException included, is a finding.
    private static bool IsRawRejection(Exception exception)
        => exception is InvalidImageContentException or NotSupportedException or InvalidMemoryOperationException;

    // Image.Load adds ImageFormatException, the base of InvalidImageContentException and UnknownImageFormatException.
    private static bool IsLoadRejection(Exception exception)
        => exception is ImageFormatException or NotSupportedException or InvalidMemoryOperationException;

    private static void CheckSamples(Jpeg2000Component component)
    {
        if (component.BitDepth is < 1 or > 16)
        {
            throw new FuzzAssertionException($"A component has bit depth {component.BitDepth}.");
        }

        if (component.Samples.Length != (long)component.Width * component.Height)
        {
            throw new FuzzAssertionException($"A {component.Width}x{component.Height} component has {component.Samples.Length} samples.");
        }

        int min = component.IsSigned ? -(1 << (component.BitDepth - 1)) : 0;
        int max = min + (1 << component.BitDepth) - 1;
        foreach (int sample in component.Samples.Span)
        {
            if (sample < min || sample > max)
            {
                throw new FuzzAssertionException($"A decoded sample is {sample}, outside {min} to {max}.");
            }
        }
    }
}
