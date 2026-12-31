// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using PinataLabs.ImagePastel.Formats.Raw;

namespace PinataLabs.ImagePastel.Formats.Canon;

/// <summary>
/// Chooses the colour matrix for a Canon raw file from its Exif Model. A model with a fitted matrix uses it. A model
/// that shares its sensor with one that has one, as published documentation says, borrows it. Any other model uses
/// an average.
/// </summary>
/// <remarks>
/// CR2 and CR3 have separate instances, so that a camera added to one never changes how files of the other develop.
/// </remarks>
internal sealed class CanonColorMatrices
{
    // Other names of the table's models, as Canon writes them to the Exif Model of regional versions. The pairs
    // come from rawtoaces-data's data/aliases.json (Apache-2.0, same commit as the fit) where it lists them, and
    // from the Exif Model strings of the sample files in tests/Images/Input/Cr2 where they show the pattern.
    private static readonly (string Alias, string Model)[] Cr2Aliases =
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
    private static readonly (string Model, string Sibling, string Source)[] Cr2Siblings =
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

    // Other names of the CR3 models. The 200D II is one camera, sold as EOS Kiss X10 in Japan, EOS Rebel SL3 in the
    // Americas and EOS 250D or 200D II elsewhere: Canon Camera Museum, https://global.canon/en/c-museum/product/dslr883.html.
    // The table has the short names "R5m2" and "R6m2" of the spectral data, and a sample file writes "R5m2" too. The
    // names with "Mark II" are CanonModelID values in https://exiftool.org/TagNames/Canon.html.
    private static readonly (string Alias, string Model)[] Cr3Aliases =
    {
        ("EOS 250D", "EOS 200D II"),
        ("EOS Rebel SL3", "EOS 200D II"),
        ("EOS Kiss X10", "EOS 200D II"),
        ("EOS R5 Mark II", "EOS R5m2"),
        ("EOS R6 Mark II", "EOS R6m2"),
    };

    // As Cr2Siblings. rawtoaces-data's data/aliases.json lists these pairs too, as "different model, same sensor".
    private static readonly (string Model, string Sibling, string Source)[] Cr3Siblings =
    {
        ("EOS R8", "EOS R6m2", "DPReview, \"Canon EOS R8 review\": \"Canon says that both the sensor and processor in the EOS R8 are the same as those of the EOS R6 II\". https://www.dpreview.com/reviews/4114947729/1"),
        ("EOS R50", "EOS R10", "Cameralabs, \"Canon EOS R50 review\": \"the R50 shares the same 24 Megapixel sensor as the R10\". https://www.cameralabs.com/canon-eos-r50-review/"),
        ("EOS R5 C", "EOS R5", "rawtoaces-data, data/aliases.json: \"different model, same sensor\". https://github.com/AcademySoftwareFoundation/rawtoaces-data/blob/e9b8503cf8a0641f40e5345d9757bde60c15f423/data/aliases.json"),
    };

    private readonly Dictionary<string, RawColorMatrix> matrices;
    private readonly Dictionary<string, (string Model, CanonColorMatrixSource Source)> names;

    private CanonColorMatrices(
        (string Model, RawColorMatrix Matrix)[] table,
        (string Alias, string Model)[] aliases,
        (string Model, string Sibling, string Source)[] siblings)
    {
        this.matrices = table.ToDictionary(e => e.Model, e => e.Matrix, StringComparer.Ordinal);
        this.names = BuildNames(table, aliases, siblings);
        this.Models = Array.ConvertAll(table, e => e.Model);
        this.SiblingList = siblings;
        this.Average = ComputeAverage(table);
    }

    /// <summary>
    /// Gets the matrices for cameras that write CR2.
    /// </summary>
    public static CanonColorMatrices Cr2 { get; } = new(CanonColorMatrixTable.Cr2, Cr2Aliases, Cr2Siblings);

    /// <summary>
    /// Gets the matrices for cameras that write CR3. Their average is over CR3 cameras, because it fits a CR3 camera
    /// that is not in it better than the CR2 average does: see build/cr2-colour-matrices.md.
    /// </summary>
    public static CanonColorMatrices Cr3 { get; } = new(CanonColorMatrixTable.Cr3, Cr3Aliases, Cr3Siblings);

    /// <summary>
    /// Gets the models that have a fitted matrix, named as the Exif Model without the "Canon " prefix.
    /// </summary>
    public IReadOnlyList<string> Models { get; }

    /// <summary>
    /// Gets the sibling pairs, as model, the table model it borrows from, and the page that says they share a sensor.
    /// </summary>
    public IReadOnlyList<(string Model, string Sibling, string Source)> SiblingList { get; }

    /// <summary>
    /// Gets the mean of the fitted matrices. It averages them white balanced, where each maps (1, 1, 1) to the
    /// white, so the mean does too, then goes back to camera RGB with the mean D65 response.
    /// </summary>
    public RawColorMatrix Average { get; }

    /// <summary>
    /// Gets the fitted matrix of a model.
    /// </summary>
    /// <param name="model">The model, as <see cref="Models"/> names it.</param>
    /// <param name="matrix">The matrix.</param>
    /// <returns>True when the model has a fitted matrix.</returns>
    public bool TryGet(string model, out RawColorMatrix matrix) => this.matrices.TryGetValue(model, out matrix);

    /// <summary>
    /// Gets the matrix for a model.
    /// </summary>
    /// <param name="model">The Exif Model, such as "Canon EOS 5D Mark III". It may be null.</param>
    /// <param name="source">Which matrix the model got.</param>
    /// <returns>The matrix.</returns>
    public RawColorMatrix Resolve(string model, out CanonColorMatrixSource source)
    {
        if (model is not null && this.names.TryGetValue(Normalize(model), out (string Model, CanonColorMatrixSource Source) found))
        {
            source = found.Source;
            return this.matrices[found.Model];
        }

        source = CanonColorMatrixSource.Average;
        return this.Average;
    }

    /// <summary>
    /// Gives development the matrix for a model and the white balance of the file.
    /// </summary>
    /// <param name="model">The Exif Model, or null when the file has none.</param>
    /// <param name="asShotWhiteBalance">The as-shot white balance as red, green and blue multipliers, or null when the file has none.</param>
    /// <param name="source">Which matrix the model got.</param>
    /// <returns>The parameters for <see cref="RawDeveloper"/>.</returns>
    public RawDevelopmentParameters CreateParameters(string model, Vector3? asShotWhiteBalance, out CanonColorMatrixSource source)
    {
        RawColorMatrix matrix = this.Resolve(model, out source);
        RawWhiteBalanceMultipliers? multipliers = asShotWhiteBalance is { } asShot
            ? new RawWhiteBalanceMultipliers(asShot.X, asShot.Y, asShot.Z)
            : null;
        return new RawDevelopmentParameters(matrix, multipliers);
    }

    private static Dictionary<string, (string Model, CanonColorMatrixSource Source)> BuildNames(
        (string Model, RawColorMatrix Matrix)[] table,
        (string Alias, string Model)[] aliases,
        (string Model, string Sibling, string Source)[] siblings)
    {
        var names = new Dictionary<string, (string, CanonColorMatrixSource)>(StringComparer.Ordinal);
        foreach ((string model, _) in table)
        {
            names[Normalize(model)] = (model, CanonColorMatrixSource.Model);
        }

        foreach ((string alias, string model) in aliases)
        {
            names[Normalize(alias)] = (model, CanonColorMatrixSource.Model);
        }

        foreach ((string model, string sibling, _) in siblings)
        {
            names[Normalize(model)] = (sibling, CanonColorMatrixSource.SensorSibling);
        }

        return names;
    }

    private static RawColorMatrix ComputeAverage((string Model, RawColorMatrix Matrix)[] table)
    {
        double[] white = RawColorMath.WhiteXyz(0.3127, 0.3290);
        var balanced = new double[9];
        var response = new double[3];
        foreach ((_, RawColorMatrix entry) in table)
        {
            double[] matrix = entry.ToRowMajor();
            double[] neutral = RawColorMath.Transform(RawColorMath.Invert(matrix), white);
            double[] model = RawColorMath.Multiply(matrix, RawColorMath.Diagonal(neutral));
            for (int i = 0; i < 9; i++)
            {
                balanced[i] += model[i] / table.Length;
            }

            for (int i = 0; i < 3; i++)
            {
                response[i] += neutral[i] / table.Length;
            }
        }

        double[] average = RawColorMath.Multiply(balanced, RawColorMath.Diagonal(new[] { 1 / response[0], 1 / response[1], 1 / response[2] }));
        float[] f = Array.ConvertAll(average, v => (float)v);
        return new RawColorMatrix(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8]);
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
