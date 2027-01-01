# Development of CR3 files: levels, HDR PQ and colors

What development takes from a CR3 file, and the measurements behind each choice. [Issue #692](https://github.com/PinataLabs/ImagePastel/issues/692) made them on the eight lossless samples of [the corpus](../../tests/Images/Input/Cr3/README.md), and [issue #704](https://github.com/PinataLabs/ImagePastel/issues/704) repeated them on the nine C-RAW samples. C-RAW needs no rule of its own: [below](#c-raw) is what was measured. [`crx.md`](crx.md) covers the raw image itself.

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

## C-RAW

C-RAW files develop by the rules above. All models but the PowerShot V1 have a lossless sample too, and the errors of the two are close. The columns are as under [White level](#white-level).

| Sample | Error with normal | Error with specular | Error with 16383 | Lossless, 16383 |
|---|---|---|---|---|
| `eos-1d-x-mark-iii-craw` | 4.32 / 6.50 | 2.89 / 4.36 | 0.97 / 1.91 | 0.93 / 1.89 |
| `eos-m50-craw` | 6.56 / 8.84 | 5.85 / 7.92 | 0.55 / 0.90 | 0.69 / 0.98 |
| `eos-r-craw` | 5.06 / 6.13 | 3.38 / 4.27 | 1.09 / 2.78 | 1.07 / 2.83 |
| `eos-r-dpr-craw` | 5.31 / 6.61 | 3.54 / 4.65 | 1.15 / 2.84 | 1.07 / 2.83 |
| `eos-r5-mark-ii-craw` | 3.09 / 4.38 | 1.88 / 2.70 | 1.14 / 2.05 | 1.14 / 2.07 |
| `eos-r6-craw` | 4.39 / 6.03 | 2.91 / 3.98 | 0.77 / 1.23 | 0.77 / 1.22 |
| `eos-r8-hdr-craw` | 2.26 / 3.63 | 1.49 / 2.26 | 0.45 / 1.16 | 0.47 / 1.20 |
| `powershot-sx70-hs-craw` | 6.08 / 9.00 | 6.08 / 9.00 | 3.77 / 5.96 | 3.75 / 5.97 |
| `powershot-v1-craw` | no reference | no reference | no reference | no sample |

**PowerShot V1.** LibRaw has no color matrix for this model, and its black level is wrong, so its picture cannot be a reference. It writes the same pixels for raw color and for sRGB. Compared with our camera RGB, its black level is about 3 for red, 53 for green and 100 for blue. The file says 512, and the masked columns have 512.2. With that difference taken out, the two pictures agree in camera RGB. The gain of each channel differs by 3 percent, which is the difference between a range that starts at 0 and one that starts at 512, and the remaining error is 0.18 / 0.65. So levels, white balance and crop are checked. The colors are not: they use the average matrix, and only a comparison by eye with the camera's JPEG supports them.

**White level.** The search finds no pile-up in any C-RAW sample, so all use 16383. The steps of C-RAW spread a clipped highlight over nearby values, which can hide a real pile-up. To measure that, crops of five lossless samples were made brighter, clipped at 13500, 15000 or 16383, and coded with the steps of the cameras by the test encoder:

| Coded as | Clip below 16383 found | Wrong level found |
|---|---|---|
| Lossless | 34 of 34 | 0 of 75 |
| C-RAW, version `0x100` | 23 of 34 | 0 of 75 |
| C-RAW, version `0x200`, QP 36 | 15 of 34 | 0 of 75 |

A clip that is missed leaves 16383 as the white level, so clipped highlights can keep a tint. This needs a CR3 camera that clips below 16383, and none is known. If one turns up, its C-RAW files need a wider search.

**Black levels.** The masked columns agree with the file within 0.8 counts, and do not change the order of the levels:

| Sample | File | Masked columns |
|---|---|---|
| `eos-r-craw` | 511, 510, 511, 510 | 511.059, 510.544, 511.129, 510.218 |
| `eos-m50-craw` | 510, 511, 511, 511 | 510.232, 510.981, 511.460, 511.172 |
| `eos-r-dpr-craw` | 511, 511, 511, 511 | 511.724, 511.241, 511.737, 511.050 |

**HDR PQ.** `eos-r8-hdr-craw` develops as the lossless HDR PQ sample does, and has the smallest error again.

**Dual Pixel.** `eos-r-dpr-craw` gives its first image, the normal picture. The small raw image that the other C-RAW files have is not used.
