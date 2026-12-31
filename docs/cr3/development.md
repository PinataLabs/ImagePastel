# Development of lossless CR3 files: levels, HDR PQ and colors

What development takes from a CR3 file, and the measurements behind each choice. [Issue #692](https://github.com/PinataLabs/ImagePastel/issues/692) made them on the eight lossless samples of [the corpus](../../tests/Images/Input/Cr3/README.md). [`crx.md`](crx.md) covers the raw image itself.

The reference is Magick.NET 15.0.0, run as the CR2 tests run it: camera white balance, no automatic brightening. Its output is LibRaw's image, in a slightly larger area than the active area. `libRawDevelopment` in the expected JSON has that area. Errors are ΔE2000, mean and 95th percentile, after an 8x box downscale. The limits are 4 and 8, as for CR2.

## White level

Development uses the level that the samples show, as for CR2: the value where the samples pile up, or 16383 when they do not. `ColorData` has two other levels, normal and specular. Development uses neither of them.

| Sample | Normal | Specular | Found in the samples | Error with normal | Error with specular | Error with 16383 |
|---|---|---|---|---|---|---|
| `eos-1d-x-mark-iii-raw` | 12735 | 14008 | 16383 | 4.29 / 6.48 | 2.86 / 4.36 | 0.93 / 1.89 |
| `eos-m50-raw` | 11435 | 11892 | 16383 | 7.18 / 8.86 | 6.40 / 7.94 | 0.69 / 0.98 |
| `eos-r-raw` | 12735 | 14008 | 16383 | 4.87 / 5.91 | 3.25 / 4.05 | 1.07 / 2.83 |
| `eos-r5-dpr-raw` | 12735 | 14008 | 16383 | see below | see below | 1.06 / 2.24 |
| `eos-r5-mark-ii-raw` | 13535 | 14888 | 16383 | 3.15 / 4.39 | 1.90 / 2.72 | 1.14 / 2.07 |
| `eos-r6-raw` | 12735 | 14008 | 16383 | 4.39 / 6.02 | 2.91 / 3.99 | 0.77 / 1.22 |
| `eos-r8-hdr-raw` | 12735 | 14008 | 16383 | 2.43 / 4.38 | 1.59 / 2.67 | 0.47 / 1.20 |
| `powershot-sx70-hs-raw` | 12500 | 12500 | 16383 | 6.06 / 9.00 | 6.06 / 9.00 | 3.75 / 5.97 |

- **The metadata levels are not where the sensor saturates.** Samples go past them. In the SX70 sample about 2200 photosites are at 12500 or above, and some reach 16383. In the R5 Mark II sample about 500 are at its specular level or above, and 325 of the active area's are at 16383.
- **LibRaw brightens the R5 sample to its own highest sample**, 12879, by a factor of 1.2834. The CR2 tests undo such a factor, and so do these. Its errors for the other two levels were measured before that was undone, so they do not compare and are left out.
- No sample has a pile-up below 16383. The search for one is checked on CR2 files and synthetic data only.
- The search covers only the top quarter of the range above black, from about 12415 for a black level of 512. If a camera clips lower than that, 16383 is used and clipped highlights turn magenta. The metadata levels of the M50 are lower than that, but its samples, like those of the EOS M200, reach 16383. No file that clips so low is known.

## Black levels

`ColorData` gives four values and no order. The code reads them as red, green of the red rows, green of the blue rows, blue. The averages of the masked columns, by place in the CFA block, are the evidence:

| Sample | File | Masked columns |
|---|---|---|
| `eos-r-raw` | 511, 510, 511, 510 | 510.911, 510.334, 510.968, 510.032 |
| `eos-m50-raw` | 510, 511, 511, 511 | 510.267, 511.006, 511.349, 510.952 |
| `eos-r5-dpr-raw` | 512, 512, 511, 512 | 512.030, 511.974, 511.968, 511.992 |

The other five samples have 512 four times. The first and third places are settled by the R and M50 samples. **The order of the second and fourth is still an assumption**: no file, of the 17 samples or the EOS M200, R3 and R6 Mark III files of [`research.md`](research.md), has different values there. In those files the assumption changes nothing.

A file whose `ColorData` version is not known gets the measured averages of its masked columns.

## HDR PQ

An HDR PQ file develops as any other raw file. The reference does the same: `eos-r8-hdr-raw` has the smallest error of all the samples. Only the camera's own pictures in the file are PQ. The photo looks dark, in the reference too, because its highest sample is 3894 of 16383. This rests on one sample.

## Colors

The matrix depends on the model, as [`cr2-colour-matrices.md`](../../build/cr2-colour-matrices.md) describes:

- **Own matrix:** EOS R, RP, R5, R5 Mark II, R6, R6 Mark II, R10, and the 200D II, which is also the 250D, Rebel SL3 and Kiss X10.
- **Matrix of a camera with the same sensor:** EOS R8, R50 and R5 C.
- **Average over the first list:** all others. The M50, the 1D X Mark III and the PowerShot SX70 HS are the samples. `Cr3Metadata.ColorMatrixSource` is then `CanonAverage`.

The largest error is on the SX70, which has no matrix of its own or of a similar sensor. Its blue sky leans to violet. The error is inside the limit, but near it.
