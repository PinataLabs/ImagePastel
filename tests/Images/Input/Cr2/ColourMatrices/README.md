# Colour matrix fit data

Written by `build/cr2-colour-matrices.py`. See `build/cr2-colour-matrices.md` for the method.

- `training-patches.json` holds the XYZ of rawtoaces-data's 190 training patches under D65, and each camera's RGB of them. These are derived numbers, not spectra. They come from rawtoaces-data (Apache-2.0) and the CIE 1931 2 degree observer and standard illuminant D65 (CC BY-SA 4.0). Both are named in `THIRD-PARTY-NOTICES.TXT`.
- `fit-report.json` holds the mean, 95th percentile and max CIEDE2000 of each fitted matrix on those patches.

`CanonColorMatrixTests` recomputes the CIEDE2000 from `training-patches.json` and the matrices in `src`. Nothing here is fetched.
