# CR2 and CR3 camera colour matrices

`build/cr2-colour-matrices.py` fits one 3x3 camera-to-XYZ matrix per Canon model from public spectral data. Run it by hand. CI never runs it.

```
python -I build/cr2-colour-matrices.py            # fetch the inputs, rewrite the outputs
python -I build/cr2-colour-matrices.py --check    # fetch, refit, exit 1 if a committed output differs
```

It needs Python 3 and nothing else. It caches inputs in `tests/Images/External/Cr2/.cache/colour-matrices` and refuses any file whose SHA-256 differs from the one pinned in the script.

## Inputs

| Input | Source | Licence | Committed |
|---|---|---|---|
| Camera spectral sensitivities (14 files for CR2, 8 for CR3), 190 training reflectances | [rawtoaces-data](https://github.com/AcademySoftwareFoundation/rawtoaces-data) at commit `e9b8503cf8a0641f40e5345d9757bde60c15f423`, 380 to 780 nm in 5 nm steps | Apache-2.0 | No |
| CIE 1931 2 degree colour-matching functions | CIE 2019, DOI 10.25039/CIE.DS.xvudnb9b, CIE_xyz_1931_2deg.csv | CC BY-SA 4.0 | No |
| CIE standard illuminant D65 | CIE 2019, DOI 10.25039/CIE.DS.hjfjmt59, CIE_std_illum_D65.csv | CC BY-SA 4.0 | No |

The script holds the URL and SHA-256 of each file. The sensitivities and training data are not committed because the fit needs only their results.

The script stops if a sensitivity file does not name the Apache-2.0 licence, or names a creator that is not expected. All eight CR3 files name `wetadigital` as creator and `lightsaber` as measurement equipment, the origin that [issue 401](https://github.com/PinataLabs/ImagePastel/issues/401) accepted. Of the CR2 files, those of the EOS 400D and the PowerShot S90 name `scitech`, and the other twelve `wetadigital`. The training reflectances, which every matrix uses, also name `scitech`. Issue 401 asked for a separate review of data with another origin. The maintainer did that on 2027-01-01 and accepted the `scitech` files under the Apache-2.0 licence that rawtoaces-data publishes them with.

## Method

For a camera with sensitivities S(l), the D65 spectrum E(l) and a training patch with reflectance R(l):

- Camera RGB of the patch is the sum over wavelength of S E R. Camera RGB of the perfect white (R = 1) is `w`.
- XYZ of the patch is the sum of the colour-matching functions times E R, divided by the sum of y-bar times E. The perfect white has Y = 1. X and Z are then scaled so that it lands exactly on the D65 white (x, y) = (0.3127, 0.3290) that `RawDeveloper` uses.
- The camera RGB of each patch is divided by `w` per channel ("white balanced"). The script fits the matrix `B` that maps white balanced RGB to XYZ by linear least squares, **minimising the sum of squared errors in XYZ**, with the constraint `B (1, 1, 1) = D65 white`. The constraint is solved exactly with a Lagrange multiplier, one row at a time. It makes a white balanced neutral map to white, not nearly to white.
- The matrix that ships is `M = B diag(1/w~)`, where `w~ = w / w_green`. It applies to camera RGB in the sensitivity file's own scale, and maps the camera's D65 neutral `w~` to the D65 white.

This is the convention `RawDevelopmentParameters` documents. `RawDeveloper` builds its working matrix as `M diag(M^-1 W)`, which does not depend on the channel scale of `M`, so only the balanced matrix `B` matters when the file brings its own as-shot white balance. The scale matters for the Daylight white balance, which reads the neutral from `M^-1 W`.

The error that is reported is CIEDE2000 between the XYZ the matrix predicts and the XYZ of the training patch, both converted to Lab with the D65 white. XYZ is what is minimised, Lab is what is reported. Linear least squares is closed form and exactly repeatable, and Lab is judged only by the test. A fit that minimised Lab directly would lower the mean a little and need a nonlinear solver.

The illuminant is D65 because the matrix is defined for D65. rawtoaces-data ships only a tungsten illuminant (ISO 7589), so the CIE D65 table is the one that is fetched.

## Outputs

| File | What |
|---|---|
| `src/ImagePastel/Formats/Canon/CanonColorMatrixTable.Data.cs` | The fitted matrices. The only camera numbers that ship in `src/`. |
| `training-patches.json` in `tests/Images/Input/Cr2/ColourMatrices` and `tests/Images/Input/Cr3/ColourMatrices` | XYZ of the 190 patches and each camera's RGB of them. The tests recompute CIEDE2000 from it. It holds derived numbers, not spectra. |
| `fit-report.json` in the same two folders | Mean, 95th percentile and max CIEDE2000 per model. |
| `tests/Images/Input/Cr3/ColourMatrices/average-report.json` | The comparison of the two averages below. |

## Model names

The script names a model as the Exif Model without `Canon `: `EOS 400D` for the data file `Canon_Digital_Rebel_XTi`, `EOS-1Ds Mark II` for `Canon_EOS-1Ds_Mark_II`. `CanonColorMatrices` maps the strings that files carry to these names, and lists the sensor siblings with a citation for each.

The data has 14 Canon files that write CR2: the 12 bodies of issue 411, the PowerShot S90, and the EOS M, which the issue did not list. The other eight Canon files are cameras that write CR3: the EOS R, RP, R5, R5 Mark II (`R5m2`), R6, R6 Mark II (`R6m2`), R10 and 200D II (250D, Rebel SL3, Kiss X10).

## The average for a model without a matrix

CR2 and CR3 have separate tables, names and averages, so a CR3 camera never changes how a CR2 file develops. The EOS 6D Mark II shows the cost. `data/aliases.json` says that it shares its sensor with the EOS RP, but it writes CR2, so it keeps the CR2 average.

For CR3 the script compares two averages: that of the CR2 table, and that of the CR3 table. It treats each CR3 body in turn as a camera without a matrix. The CR3 average is then over the other seven bodies. The table gives CIEDE2000 on the body's training patches. "As shot" uses the body's own white balance, as a developed image does by default. "Daylight" takes the white balance from the average too, as `RawWhiteBalance.Daylight` does.

| Body | As shot, CR2 average (mean / p95 / max) | As shot, other CR3 bodies (mean / p95 / max) | Daylight, CR2 average (mean) | Daylight, other CR3 bodies (mean) |
|---|---|---|---|---|
| EOS R | 2.34 / 4.05 / 5.44 | 1.67 / 2.93 / 3.72 | 3.77 | 4.27 |
| EOS RP | 1.33 / 2.47 / 3.96 | 1.10 / 2.32 / 3.99 | 2.06 | 2.95 |
| EOS R5 | 1.02 / 2.26 / 3.61 | 1.52 / 3.08 / 7.60 | 4.37 | 5.61 |
| EOS R5m2 | 1.15 / 2.37 / 3.94 | 1.70 / 3.51 / 7.53 | 2.37 | 2.53 |
| EOS R6 | 1.62 / 2.92 / 4.46 | 1.09 / 2.46 / 3.78 | 2.20 | 1.49 |
| EOS R6m2 | 1.27 / 2.48 / 3.96 | 1.31 / 2.78 / 4.46 | 3.82 | 4.02 |
| EOS R10 | 2.43 / 4.28 / 6.05 | 1.58 / 2.93 / 4.45 | 5.51 | 4.87 |
| EOS 200D II | 2.49 / 4.35 / 5.34 | 1.63 / 2.98 / 4.06 | 3.79 | 2.66 |
| Mean of the bodies | 1.70 / 3.15 / 4.60 | 1.45 / 2.87 / 4.95 | 3.48 | 3.55 |

CR3 files use the CR3 average. As shot, it has the lower mean error over the eight bodies, it is better on five of them, and its worst body has a mean of 1.70 and not 2.49. It is worse on the EOS R5, R5 Mark II and, by 0.04, R6 Mark II, and its largest single errors are higher. With daylight white balance the two are about equal.

Eight bodies are few, so the advantage could change with more data. No PowerShot is among them, so the error of the average on a PowerShot is not known.
