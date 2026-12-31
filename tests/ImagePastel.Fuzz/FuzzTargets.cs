// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using PinataLabs.ImagePastel.Advanced;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Formats.Ico;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Cr3;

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

    public const string Cr2 = "cr2";
    public const string Cr2Fields = "cr2-fields";
    public const string LosslessJpeg = "lossless-jpeg";
    public const string Ico = "ico";
    public const string Cr3 = "cr3";

    public static readonly string[] All = [Codestream, Jp2, Load, Cr2, Cr2Fields, LosslessJpeg, Ico, Cr3];

    private const long MaxSamples = 1L << 22;
    private const long MaxMemoryBytes = 256L * 1024 * 1024;

    // CrxWriter is far slower than the decoder.
    private const int MaxCr3RoundTripSamples = 1 << 14;

    public static bool IsKnown(string target) => Array.IndexOf(All, target) >= 0;

    public static string Run(string target, ReadOnlySpan<byte> data) => target switch
    {
        Codestream => DecodeRaw(data, isJp2: false),
        Jp2 => DecodeRaw(data, isJp2: true),
        Load => LoadImage(data),
        Cr2 => DecodeCr2(data.ToArray()),
        Cr2Fields => DecodeCr2(Cr2Patcher.Apply(data)),
        LosslessJpeg => DecodeLosslessJpeg(data),
        Ico => DecodeIcon(data.ToArray()),
        Cr3 => DecodeCr3(data.ToArray()),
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

    private static string DecodeCr2(byte[] file)
    {
        string preview = DecodeCr2(file, new Cr2Decoder { Target = Cr2DecodeTarget.EmbeddedPreview }, out _);
        string mosaic = DecodeCr2(file, new Cr2Decoder { Target = Cr2DecodeTarget.RawMosaic }, out Cr2RawKind? mosaicKind);
        string developed = DecodeCr2(file, new Cr2Decoder(), out Cr2RawKind? photoKind);
        DecodeCr2(file, new Cr2Decoder { Development = new RawDevelopmentOptions { Demosaic = RawDemosaicQuality.Fast } }, out Cr2RawKind? fastPhotoKind);

        if (photoKind != fastPhotoKind || (photoKind == Cr2RawKind.Raw && mosaicKind is null))
        {
            throw new FuzzAssertionException($"The raw mosaic decodes as '{mosaicKind}', but it develops as '{photoKind}', and with fast demosaicing as '{fastPhotoKind}'.");
        }

        return $"preview {preview}; mosaic {mosaic}; developed {developed}";
    }

    private static string DecodeCr2(byte[] file, Cr2Decoder decoder, out Cr2RawKind? decodedKind)
    {
        decodedKind = null;
        IImageInfo info;
        try
        {
            info = decoder.Identify(Bounded.For(file), new MemoryStream(file), CancellationToken.None);
        }
        catch (Exception exception) when (IsContentRejection(exception))
        {
            info = null;
        }

        bool isUnsupported = IsUnsupportedCr2(file, decoder.Target, info);
        Image image;
        try
        {
            image = decoder.Decode(Bounded.For(file), new MemoryStream(file), CancellationToken.None);
        }
        catch (Exception exception) when (IsContentRejection(exception) || (isUnsupported && exception is NotSupportedException))
        {
            return "rejected: " + exception.GetType().Name;
        }

        using (image)
        {
            CheckIdentified(image, info);
            if (isUnsupported)
            {
                throw new FuzzAssertionException($"The {decoder.Target} target decodes a file that it does not support.");
            }

            Cr2Metadata metadata = image.Metadata.GetCr2Metadata();
            Size expected = decoder.Target switch
            {
                Cr2DecodeTarget.Developed => metadata.ActiveArea.Size,
                Cr2DecodeTarget.RawMosaic => metadata.SensorSize,
                _ => image.Size(),
            };
            if (image.Size() != expected)
            {
                throw new FuzzAssertionException($"The {decoder.Target} image is {image.Size()}, but its metadata says {expected}.");
            }

            decodedKind = metadata.RawKind;
            return Loaded(image);
        }
    }

    // #579, #692.
    private static string DecodeCr3(byte[] file)
    {
        bool isMovieOrBurst = IsCr3MovieOrBurst(file);
        Cr3Decoder developer = new();
        Cr3Decoder previewer = new() { Target = Cr3DecodeTarget.EmbeddedPreview };
        IImageInfo developed = IdentifyCr3(file, developer, isMovieOrBurst);
        IImageInfo identified = IdentifyCr3(file, previewer, isMovieOrBurst);
        Cr3Decoder ignoring = new() { IgnoreMetadata = true };
        IImageInfo ignored = IdentifyCr3(file, ignoring, isMovieOrBurst);

        if (developed is null)
        {
            // The preview target reads the same boxes and metadata, and then the preview.
            if (identified is not null)
            {
                throw new FuzzAssertionException("Identify accepts with the preview target a file that it rejects without.");
            }
        }
        else
        {
            CheckCr3Metadata(developed);
        }

        string mosaic = DecodeCr3Mosaic(file, ignored, isMovieOrBurst, out Exception mosaicRejection);
        string photo = DevelopCr3(file, developer, developed, isMovieOrBurst, mosaicRejection);
        ignoring.Development = new RawDevelopmentOptions { Demosaic = RawDemosaicQuality.Fast };
        string fastPhoto = DevelopCr3(file, ignoring, ignored, isMovieOrBurst, mosaicRejection);

        // The two demosaicers do not need the same memory.
        string outOfMemory = nameof(InvalidMemoryOperationException);
        if (developed is not null && photo != fastPhoto && !photo.EndsWith(outOfMemory, StringComparison.Ordinal) && !fastPhoto.EndsWith(outOfMemory, StringComparison.Ordinal))
        {
            throw new FuzzAssertionException($"The photo is {photo}, but {fastPhoto} with fast demosaicing and no metadata.");
        }

        // An HDR PQ file identifies with the preview target as with the default one, because its HEVC preview is not
        // read, and a JPEG has fewer bits for each pixel than a developed image.
        bool isHevc = identified is not null
            && developed is not null
            && identified.PixelType.BitsPerPixel == developed.PixelType.BitsPerPixel
            && file.AsSpan().IndexOf("HEVC"u8) >= 0;

        Image image;
        try
        {
            image = previewer.Decode(Bounded.For(file), new MemoryStream(file), CancellationToken.None);
        }
        catch (Exception exception) when (IsContentRejection(exception) || ((isMovieOrBurst || isHevc) && exception is NotSupportedException))
        {
            return $"identified {Describe(developed)}; {mosaic}; {photo}; preview rejected: {exception.GetType().Name}";
        }

        using (image)
        {
            CheckIdentified(image, identified);
            if (developed is null || ignored is null)
            {
                throw new FuzzAssertionException("The preview decodes, but the file does not identify.");
            }

            CheckSameMetadata(identified.Metadata, image.Metadata);
            CheckReload(image);
            return $"identified {Describe(developed)}; {mosaic}; {photo}; preview {Loaded(image)}";
        }
    }

    // #684.
    private static string DecodeCr3Mosaic(byte[] file, IImageInfo info, bool isMovieOrBurst, out Exception rejection)
    {
        Configuration configuration = OneThread(file);
        RawMosaic mosaic;
        try
        {
            using BufferedReadStream stream = new(configuration, new MemoryStream(file));
            mosaic = new Cr3DecoderCore(configuration, Cr3DecodeTarget.Developed, ignoreMetadata: true).DecodeMosaic(stream, CancellationToken.None);
        }
        catch (Exception exception) when (IsContentRejection(exception) || (exception is NotSupportedException && (info is not null || isMovieOrBurst)))
        {
            rejection = exception;
            return $"mosaic rejected: {exception.GetType().Name}";
        }

        rejection = null;
        using (mosaic)
        {
            if (info is null)
            {
                throw new FuzzAssertionException("The mosaic decodes, but the file does not identify.");
            }

            Cr3Metadata metadata = info.Metadata.GetCr3Metadata();
            Buffer2D<ushort> samples = mosaic.Samples;
            if (samples.Size() != metadata.SensorSize || metadata.RawKind != Cr3RawKind.Raw)
            {
                throw new FuzzAssertionException($"The {samples.Size()} mosaic is from a {metadata.RawKind} image of {metadata.SensorSize}.");
            }

            for (int y = 0; y < samples.Height; y++)
            {
                if (samples.DangerousGetRowSpan(y).IndexOfAnyExceptInRange<ushort>(0, 16383) >= 0)
                {
                    throw new FuzzAssertionException($"Row {y} of the mosaic has a sample above 14 bits.");
                }
            }

            if ((long)samples.Width * samples.Height <= MaxCr3RoundTripSamples)
            {
                CheckCr3RoundTrip(configuration, samples);
            }

            return $"mosaic {samples.Width}x{samples.Height}";
        }
    }

    private static void CheckCr3RoundTrip(Configuration configuration, Buffer2D<ushort> samples)
    {
        ushort[] expected = samples.DangerousGetSingleSpan().ToArray();
        byte[] coded = CrxWriter.Write(expected, samples.Width);
        Cr3RawImage image = new(samples.Size(), samples.Size(), 14, CfaPattern.Rggb, 0, true, CrxWriter.HeadersLength(1), new Cr3Range(0, coded.Length));
        using Buffer2D<ushort> actual = CrxDecoder.Decode(configuration, new MemoryStream(coded), image, CancellationToken.None);
        if (!actual.DangerousGetSingleSpan().SequenceEqual(expected))
        {
            throw new FuzzAssertionException($"The {samples.Size()} mosaic changes in a round trip.");
        }
    }

    // Developing reads the file as DecodeMosaic does, so it cannot accept what that rejects.
    private static string DevelopCr3(byte[] file, Cr3Decoder decoder, IImageInfo info, bool isMovieOrBurst, Exception mosaicRejection)
    {
        bool isUnsupported = info is null
            ? isMovieOrBurst
            : mosaicRejection is NotSupportedException || info.Metadata.GetCr3Metadata().RawKind == Cr3RawKind.CRaw;
        Image photo;
        try
        {
            photo = decoder.Decode(OneThread(file), new MemoryStream(file), CancellationToken.None);
        }
        catch (Exception exception) when (IsContentRejection(exception) || (isUnsupported && exception is NotSupportedException))
        {
            return $"photo rejected: {exception.GetType().Name}";
        }

        using (photo)
        {
            if (mosaicRejection is not null)
            {
                throw new FuzzAssertionException($"The file develops, but its mosaic is rejected: {mosaicRejection.Message}");
            }

            CheckIdentified(photo, info);
            Cr3Metadata metadata = photo.Metadata.GetCr3Metadata();
            if (metadata.WhiteLevel is not (> 0 and <= 16383) || metadata.BlackLevels is null)
            {
                throw new FuzzAssertionException($"The photo has the white level {metadata.WhiteLevel} and the black levels {metadata.BlackLevels}.");
            }

            // Identify does not measure the black levels that ColorData lacks.
            info.Metadata.GetCr3Metadata().BlackLevels ??= metadata.BlackLevels;
            CheckSameMetadata(info.Metadata, photo.Metadata);
            return $"developed {photo.Width}x{photo.Height}";
        }
    }

    // The coverage of an input is the same each time.
    private static Configuration OneThread(byte[] file)
    {
        Configuration configuration = Bounded.For(file).Clone();
        configuration.MaxDegreeOfParallelism = 1;
        return configuration;
    }

    private static IImageInfo IdentifyCr3(byte[] file, Cr3Decoder decoder, bool isMovieOrBurst)
    {
        try
        {
            return decoder.Identify(Bounded.For(file), new MemoryStream(file), CancellationToken.None);
        }
        catch (Exception exception) when (IsContentRejection(exception) || (isMovieOrBurst && exception is NotSupportedException))
        {
            return null;
        }
    }

    // What a file must hold to be refused as a CRM movie, a RAW burst or a frame of one. It is read from the bytes and
    // not by the library, so that no other file can be refused that way.
    private static bool IsCr3MovieOrBurst(ReadOnlySpan<byte> file)
    {
        if (file.IndexOf("CanonCRM"u8) >= 0 || file.IndexOf("CanonCR3_001/01.09.00/01.00.00"u8) >= 0)
        {
            return true;
        }

        // canon_cr3 readme, "CMP1": the encoding type is the high half of byte 26 of the box's payload, and 3 in a
        // frame of a burst. A size of 1 before the type means that a 64-bit size comes before the payload.
        for (int at; (at = file.IndexOf("CMP1"u8)) >= 0; file = file[(at + 4)..])
        {
            int encoding = at + 4 + 26 + (at >= 4 && BinaryPrimitives.ReadUInt32BigEndian(file[(at - 4)..]) == 1 ? 8 : 0);
            if (encoding < file.Length && file[encoding] >> 4 == 3)
            {
                return true;
            }
        }

        return false;
    }

    private static void CheckCr3Metadata(IImageInfo info)
    {
        Cr3Metadata metadata = info.Metadata.GetCr3Metadata();
        Rectangle active = metadata.ActiveArea;
        Vector3 balance = metadata.AsShotWhiteBalance;
        if (active.Width < 2 || active.Height < 2 || !new Rectangle(Point.Empty, metadata.SensorSize).Contains(active))
        {
            throw new FuzzAssertionException($"The active area {active} does not lie inside the {metadata.SensorSize} sensor.");
        }

        if (info.Width != active.Width || info.Height != active.Height)
        {
            throw new FuzzAssertionException($"Identify says {info.Width}x{info.Height}, but the active area is {active.Width}x{active.Height}.");
        }

        if (metadata.BitsPerSample is < 1 or > 16
            || !(balance.X > 0 && balance.Y > 0 && balance.Z > 0)
            || !float.IsFinite(balance.X + balance.Y + balance.Z)
            || (metadata.WhiteBalanceSource == Cr3WhiteBalanceSource.Fallback && balance != Vector3.One))
        {
            throw new FuzzAssertionException($"The metadata has {metadata.BitsPerSample} bits and the white balance {balance} from {metadata.WhiteBalanceSource}.");
        }
    }

    private static void CheckSameMetadata(ImageMetadata expected, ImageMetadata actual)
    {
        Cr3Metadata e = expected.GetCr3Metadata();
        Cr3Metadata a = actual.GetCr3Metadata();
        if (e.RawKind != a.RawKind
            || e.SensorSize != a.SensorSize
            || e.ActiveArea != a.ActiveArea
            || e.CfaPattern != a.CfaPattern
            || e.BitsPerSample != a.BitsPerSample
            || e.AsShotWhiteBalance != a.AsShotWhiteBalance
            || e.WhiteBalanceSource != a.WhiteBalanceSource
            || e.BlackLevels != a.BlackLevels
            || e.ColorMatrixSource != a.ColorMatrixSource
            || expected.ExifProfile?.Values.Count != actual.ExifProfile?.Values.Count
            || !(expected.XmpProfile?.ToByteArray() ?? []).AsSpan().SequenceEqual(actual.XmpProfile?.ToByteArray() ?? []))
        {
            throw new FuzzAssertionException("Identify and Decode give different metadata.");
        }
    }

    // The library wrote this file from the preview and the raw file's profiles, so nothing is a rejection here.
    private static void CheckReload(Image image)
    {
        using MemoryStream saved = new();
        image.Save(saved, new JpegEncoder());
        saved.Position = 0;
        using Image reloaded = Image.Load(saved);
        if (reloaded.Size() != image.Size())
        {
            throw new FuzzAssertionException($"The {image.Size()} preview reloads as {reloaded.Size()}.");
        }
    }

    private static string Describe(IImageInfo info)
    {
        if (info is null)
        {
            return "nothing";
        }

        Cr3Metadata metadata = info.Metadata.GetCr3Metadata();
        return $"{metadata.RawKind} {info.Width}x{info.Height}, white balance {metadata.WhiteBalanceSource}, {info.Metadata.ExifProfile?.Values.Count ?? 0} Exif values";
    }

    private static string DecodeLosslessJpeg(ReadOnlySpan<byte> data)
    {
        byte[] file = data.ToArray();
        JpegDecoder decoder = new();
        IImageInfo info;
        try
        {
            info = decoder.Identify(Bounded.For(file), new MemoryStream(file), CancellationToken.None);
        }
        catch (Exception exception) when (IsJpegRejection(exception))
        {
            info = null;
        }

        Image image;
        try
        {
            image = decoder.Decode(Bounded.For(file), new MemoryStream(file), CancellationToken.None);
        }
        catch (Exception exception) when (IsJpegRejection(exception))
        {
            return "rejected: " + exception.GetType().Name;
        }

        using (image)
        {
            CheckIdentified(image, info);
            return Loaded(image);
        }
    }

    private static string DecodeIcon(byte[] data)
    {
        PngChecksums.Repair(data);
        Configuration configuration = Bounded.For(data);
        IcoDecoder decoder = new();
        IImageInfo info = Accept(() => decoder.Identify(configuration, new MemoryStream(data), CancellationToken.None));
        using Image<Rgba32> best = Accept(() => decoder.Decode<Rgba32>(configuration, new MemoryStream(data), CancellationToken.None));
        if (best is not null)
        {
            CheckIdentified(best, info);
        }

        using IconFile file = Accept(() => IconFile.Load(configuration, new MemoryStream(data)));
        if (file is null)
        {
            return best is null ? "rejected" : $"{Loaded(best)}, but not every entry";
        }

        // IconFile decodes the entry that the decoder chooses, so it cannot accept more.
        if (best is null || !file.Entries.Any(e => HaveSamePixels(best, (Image<Rgba32>)e.Image, ignoreTransparentColors: false)))
        {
            throw new FuzzAssertionException("IconFile loads the file, but no entry is the image that the decoder returns.");
        }

        if (file.Entries.Any(e => e.Image.Width > 256 || e.Image.Height > 256))
        {
            return $"{Loaded(best)}, too large to save";
        }

        // The library wrote these files, so nothing is a rejection here.
        foreach (IconEntryEncoding? encoding in new IconEntryEncoding?[] { null, IconEntryEncoding.Bmp, IconEntryEncoding.Png })
        {
            using MemoryStream saved = new();
            file.Save(saved, encoding);
            saved.Position = 0;
            using IconFile reloaded = IconFile.Load(configuration, saved);
            CheckRoundTrip(file, reloaded, ignoreTransparentColors: encoding != IconEntryEncoding.Png);
        }

        return $"{Loaded(best)}, {file.Entries.Count} entries";
    }

    // InvalidMemoryOperationException is not a rejection: the icon decoder documents InvalidImageContentException for it.
    private static T Accept<T>(Func<T> load)
        where T : class
    {
        try
        {
            return load();
        }
        catch (Exception exception) when (exception is ImageFormatException or NotSupportedException)
        {
            return null;
        }
    }

    private static void CheckRoundTrip(IconFile expected, IconFile actual, bool ignoreTransparentColors)
    {
        if (expected.Format != actual.Format || expected.Entries.Count != actual.Entries.Count)
        {
            throw new FuzzAssertionException($"{expected.Entries.Count} {expected.Format.Name} entries were saved, but {actual.Entries.Count} {actual.Format.Name} entries come back.");
        }

        for (int i = 0; i < expected.Entries.Count; i++)
        {
            IconEntry e = expected.Entries[i];
            IconEntry a = actual.Entries[i];
            if (e.Hotspot != a.Hotspot || !HaveSamePixels((Image<Rgba32>)e.Image, (Image<Rgba32>)a.Image, ignoreTransparentColors))
            {
                throw new FuzzAssertionException($"Entry {i} changes in a round trip.");
            }
        }
    }

    // A BMP entry does not keep the colour of fully transparent pixels.
    private static bool HaveSamePixels(Image<Rgba32> expected, Image<Rgba32> actual, bool ignoreTransparentColors)
    {
        if (expected.Size() != actual.Size())
        {
            return false;
        }

        for (int y = 0; y < expected.Height; y++)
        {
            Span<Rgba32> e = expected.DangerousGetPixelRowMemory(y).Span;
            Span<Rgba32> a = actual.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < e.Length; x++)
            {
                if (e[x] != a[x] && (!ignoreTransparentColors || e[x].A != 0 || a[x].A != 0))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static string Loaded(Image image) => $"loaded {image.GetType().GenericTypeArguments[0].Name} {image.Width}x{image.Height}";

    // Identify reads part of what Decode reads, so it cannot reject a file that decodes.
    private static void CheckIdentified(Image image, IImageInfo info)
    {
        if (info is null)
        {
            throw new FuzzAssertionException($"A {image.Width}x{image.Height} image decodes, but Identify rejects it.");
        }

        if (info.Width != image.Width || info.Height != image.Height)
        {
            throw new FuzzAssertionException($"Identify says {info.Width}x{info.Height}, but the image is {image.Width}x{image.Height}.");
        }
    }

    // #392. OperationCanceledException is legal for these decoders too, but the targets pass no token that can be cancelled.
    private static bool IsContentRejection(Exception exception)
        => exception is InvalidImageContentException or InvalidMemoryOperationException;

    // An sRAW or mRAW file has no raw mosaic, and develops only if the layout of its colours is known (#413).
    private static bool IsUnsupportedCr2(byte[] file, Cr2DecodeTarget target, IImageInfo info)
        => info?.Metadata.GetCr2Metadata().RawKind is Cr2RawKind.SRaw or Cr2RawKind.MRaw
            && (target == Cr2DecodeTarget.RawMosaic
                || (target == Cr2DecodeTarget.Developed && !Cr2SRawLayouts.IsKnown(file, info.Metadata.ExifProfile)));

    // #387, #429: a changed byte can turn the frame marker into one the decoder does not support, such as SOF7.
    private static bool IsJpegRejection(Exception exception)
        => exception is InvalidImageContentException or InvalidMemoryOperationException or NotSupportedException;

    private static bool IsRawRejection(Exception exception)
        => exception is InvalidImageContentException or NotSupportedException or InvalidMemoryOperationException;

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

    // A nested class, so that Program can use the target names without running library code. See Program.Fuzz.
    private static class Bounded
    {
        // No input that a fuzzer makes is this long, but a replayed camera file is.
        private const int CameraFileLength = 1 << 20;

        private static readonly Configuration Small = Create(16);

        private static readonly Configuration Camera = Create(128);

        // A file of a few KB can claim a huge image that decodes to zeros. A low limit keeps such files from slowing the fuzzer.
        public static Configuration For(byte[] file) => file.Length < CameraFileLength ? Small : Camera;

        private static Configuration Create(int limitMegabytes) => new()
        {
            MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = limitMegabytes, MaximumPoolSizeMegabytes = 2 * limitMegabytes }),
        };
    }
}
