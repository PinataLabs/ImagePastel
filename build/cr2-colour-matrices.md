# CR2 camera colour matrices

`build/cr2-colour-matrices.py` fits one 3x3 camera-to-XYZ matrix per Canon model from public spectral data. Run it by hand. CI never runs it.

```
python -I build/cr2-colour-matrices.py            # fetch the inputs, rewrite the three outputs
python -I build/cr2-colour-matrices.py --check    # fetch, refit, exit 1 if a committed output differs
```

It needs Python 3 and nothing else. It caches inputs in `tests/Images/External/Cr2/.cache/colour-matrices` and refuses any file whose SHA-256 differs from the one pinned in the script.

## Inputs

| Input | Source | Licence | Committed |
|---|---|---|---|
| Camera spectral sensitivities (14 files), 190 training reflectances | [rawtoaces-data](https://github.com/AcademySoftwareFoundation/rawtoaces-data) at commit `e9b8503cf8a0641f40e5345d9757bde60c15f423`, 380 to 780 nm in 5 nm steps | Apache-2.0 | No |
| CIE 1931 2 degree colour-matching functions | CIE 2019, DOI 10.25039/CIE.DS.xvudnb9b, CIE_xyz_1931_2deg.csv | CC BY-SA 4.0 | No |
| CIE standard illuminant D65 | CIE 2019, DOI 10.25039/CIE.DS.hjfjmt59, CIE_std_illum_D65.csv | CC BY-SA 4.0 | No |

The script holds the URL and SHA-256 of each file. The sensitivities and training data are not committed because the fit needs only their results.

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
| `src/ImagePastel/Formats/Cr2/Cr2ColorMatrixTable.Data.cs` | The fitted matrices. The only camera numbers that ship in `src/`. |
| `tests/Images/Input/Cr2/ColourMatrices/training-patches.json` | XYZ of the 190 patches and each camera's RGB of them. The tests recompute CIEDE2000 from it. It holds derived numbers, not spectra. |
| `tests/Images/Input/Cr2/ColourMatrices/fit-report.json` | Mean, 95th percentile and max CIEDE2000 per model. |

## Model names

The script names a model as the Exif Model without `Canon `: `EOS 400D` for the data file `Canon_Digital_Rebel_XTi`, `EOS-1Ds Mark II` for `Canon_EOS-1Ds_Mark_II`. `Cr2ColorMatrices` maps the strings that files carry to these names, and lists the sensor siblings with a citation for each.

The data has 14 Canon files that write CR2: the 12 bodies of issue 411, the PowerShot S90, and the EOS M, which the issue did not list. The data also holds the EOS 200D II (the 250D, a CR3 camera) and the EOS R series, which are not CR2 cameras and are left out.
