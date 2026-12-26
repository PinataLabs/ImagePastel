// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text;
using PinataLabs.ImagePastel.Formats.Raw;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Chooses the colour matrix for a CR2 file from its Exif Model. A model with a fitted matrix uses it. A model
/// that shares its sensor with one that has one, as published documentation says, borrows it. Any other model
/// uses the Canon average.
/// </summary>
internal static class Cr2ColorMatrices
{
    // Other names of the table's models, as Canon writes them to the Exif Model of regional versions. The pairs
    // come from rawtoaces-data's data/aliases.json (Apache-2.0, same commit as the fit) where it lists them, and
    // from the Exif Model strings of the sample files in tests/Images/Input/Cr2 where they show the pattern.
    private static readonly (string Alias, string Model)[] Aliases =
    {
        ("EOS DIGITAL REBEL XTi", "EOS 400D"),
        ("EOS 400D DIGITAL", "EOS 400D"),
        ("EOS Kiss Digital X", "EOS 400D"),
        ("EOS REBEL T3i", "EOS 600D"),
        ("EOS Kiss X5", "EOS 600D"),
        ("EOS REBEL SL1", "EOS 100D"),
        ("EOS Kiss X7", "EOS 100D"),
        ("EOS Rebel SL2", "EOS 200D"),
        ("EOS Kiss X9", "EOS 200D"),
    };

    // A model that shares its sensor with one in the table, each with the page that says so. A regional name of such
    // a model has the page that says it is the same camera.
    private static readonly (string Model, string Sibling, string Source)[] Siblings =
    {
        ("EOS 5DS R", "EOS 5DS", "Adorama, \"Canon 5Ds vs 5DsR\": \"The Canon 5DS and 5DS-R offer the same 50.6 Megapixel full-frame sensor\". https://www.adorama.com/alc/canon-5ds-vs-5dsr-canon-cancels-low-pass-filter-effect-with-second-low-pass-filter"),
        ("EOS 550D", "EOS 600D", "DxOMark, \"Canon EOS 600D in depth review\": \"The EOS 600D uses the same 18-megapixel sensor already seen in the EOS 550D.\" https://www.dxomark.com/canon-eos-600d-in-depth-review/"),
        ("EOS REBEL T2i", "EOS 600D", "Canon Camera Museum, \"EOS Rebel T2i\": one camera, sold as EOS Kiss X4 in Japan, EOS Rebel T2i in the Americas and EOS 550D in Europe, Asia and Oceania. https://global.canon/en/c-museum/product/dslr804.html"),
        ("EOS Kiss X4", "EOS 600D", "Canon Camera Museum, \"EOS Rebel T2i\": one camera, sold as EOS Kiss X4 in Japan, EOS Rebel T2i in the Americas and EOS 550D in Europe, Asia and Oceania. https://global.canon/en/c-museum/product/dslr804.html"),
        ("EOS 800D", "EOS 200D", "TechRadar, \"Canon EOS Rebel SL2 / EOS 200D review\": the sensor is \"the same sensor we've seen recently in both the EOS Rebel T7i / EOS 800D and EOS 77D\". https://www.techradar.com/reviews/canon-eos-rebel-sl2-eos-200d-review"),
        ("EOS REBEL T7i", "EOS 200D", "Canon Camera Museum, \"EOS Rebel T7i\": one camera, sold as EOS Kiss X9i in Japan, EOS Rebel T7i in the Americas and EOS 800D in Europe, Asia and Oceania. https://global.canon/en/c-museum/product/dslr853.html"),
        ("EOS Kiss X9i", "EOS 200D", "Canon Camera Museum, \"EOS Rebel T7i\": one camera, sold as EOS Kiss X9i in Japan, EOS Rebel T7i in the Americas and EOS 800D in Europe, Asia and Oceania. https://global.canon/en/c-museum/product/dslr853.html"),
        ("EOS 77D", "EOS 200D", "TechRadar, as for the EOS 800D, and DPReview, \"Canon EOS 77D Review\": the 24MP sensor is also in the Rebel T7i. https://www.dpreview.com/reviews/canon-eos-77d-review"),
        ("EOS 9000D", "EOS 200D", "Canon Camera Museum, \"EOS 77D\": one camera, sold as EOS 9000D in Japan, EOS 77D elsewhere. https://global.canon/en/c-museum/product/dslr852.html"),
        ("PowerShot G11", "PowerShot S90", "Cameralabs, \"Canon PowerShot S90\": the S90 \"employs the same CCD sensor as the G11\". https://www.cameralabs.com/Canon_PowerShot_S90/3"),
        ("PowerShot G12", "PowerShot S90", "DPReview, \"Canon Powershot G12 Quick Review\": \"the G12 shares the same 10MP sensor as the G11\", and the G11 shares the S90's sensor, see above. https://www.dpreview.com/reviews/canong12/2"),
    };

    private static readonly Dictionary<string, (string Model, Cr2ColorMatrixSource Source)> Names = BuildNames();

    /// <summary>
    /// Gets the sibling pairs, as model, the table model it borrows from, and the page that says they share a sensor.
    /// </summary>
    public static IReadOnlyList<(string Model, string Sibling, string Source)> SiblingList => Siblings;

    /// <summary>
    /// Gets the matrix for a model.
    /// </summary>
    /// <param name="model">The Exif Model, such as "Canon EOS 5D Mark III". It may be null.</param>
    /// <param name="source">Which matrix the model got.</param>
    /// <returns>The matrix.</returns>
    public static RawColorMatrix Resolve(string model, out Cr2ColorMatrixSource source)
    {
        if (model is not null && Names.TryGetValue(Normalize(model), out (string Model, Cr2ColorMatrixSource Source) found)
            && Cr2ColorMatrixTable.TryGet(found.Model, out RawColorMatrix matrix))
        {
            source = found.Source;
            return matrix;
        }

        source = Cr2ColorMatrixSource.CanonAverage;
        return Cr2ColorMatrixTable.CanonAverage;
    }

    /// <summary>
    /// Chooses the matrix for a file, records which one in <paramref name="metadata"/> and gives development what
    /// it needs from the container.
    /// </summary>
    /// <param name="metadata">The file's CR2 metadata, whose <see cref="Cr2Metadata.ColorMatrixSource"/> is set.</param>
    /// <param name="model">The Exif Model, or null when the file has none or the caller ignored the Exif profile.</param>
    /// <returns>The parameters for <see cref="RawDeveloper"/>.</returns>
    public static RawDevelopmentParameters CreateParameters(Cr2Metadata metadata, string model)
    {
        Guard.NotNull(metadata, nameof(metadata));

        RawColorMatrix matrix = Resolve(model, out Cr2ColorMatrixSource source);
        metadata.ColorMatrixSource = source;

        RawWhiteBalanceMultipliers? asShot = metadata.WhiteBalanceSource == Cr2WhiteBalanceSource.AsShot
            ? new RawWhiteBalanceMultipliers(metadata.AsShotWhiteBalance.X, metadata.AsShotWhiteBalance.Y, metadata.AsShotWhiteBalance.Z)
            : null;
        return new RawDevelopmentParameters(matrix, asShot);
    }

    private static Dictionary<string, (string Model, Cr2ColorMatrixSource Source)> BuildNames()
    {
        var names = new Dictionary<string, (string, Cr2ColorMatrixSource)>(StringComparer.Ordinal);
        foreach (string model in Cr2ColorMatrixTable.Models)
        {
            names[Normalize(model)] = (model, Cr2ColorMatrixSource.Model);
        }

        foreach ((string alias, string model) in Aliases)
        {
            names[Normalize(alias)] = (model, Cr2ColorMatrixSource.Model);
        }

        foreach ((string model, string sibling, _) in Siblings)
        {
            names[Normalize(model)] = (sibling, Cr2ColorMatrixSource.SensorSibling);
        }

        return names;
    }

    /// <summary>
    /// Reduces a model name to its upper-case letters and digits without the "Canon" make, so that "Canon EOS-1Ds
    /// Mark II" and "EOS 1DS MARK II" are one key.
    /// </summary>
    private static string Normalize(string model)
    {
        var builder = new StringBuilder(model.Length);
        foreach (char c in model)
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToUpperInvariant(c));
            }
        }

        const string make = "CANON";
        return builder.Length > make.Length && builder.ToString(0, make.Length) == make
            ? builder.ToString(make.Length, builder.Length - make.Length)
            : builder.ToString();
    }
}
