# Lossless JPEG test images

Lossless JPEG files (ITU T.81 process 14, SOF3) and the PGM/PPM sources they were encoded from.
A decoder is correct when its output equals the source, sample for sample.
For a file named `-pt<N>`, the expected sample is `(source >> N) << N`:
the encoder divides by 2^Pt and the decoder multiplies by 2^Pt (ITU T.81 A.4 and H.2.2).

Do not edit these files by hand. Regenerate them with:

```
python build/lossless-jpeg-test-images.py
```

The script synthesises the sources, runs the commands below, and checks each JPEG against its source with `djpeg`.
Tests read the committed files. No test runs `cjpeg` or `djpeg`.

## Generator

`cjpeg` from libjpeg-turbo version 3.2.1 (build 20261026).
libjpeg-turbo is covered by the IJG licence and the Modified (3-clause) BSD licence.
Only its output is stored here. None of its code is in this repository.

## Sources

| File | Size | Components | Precision |
|---|---|---|---|
| `gray2.pgm` | 37×29 | 1 | 2 |
| `gray8.pgm` | 37×29 | 1 | 8 |
| `gray12.pgm` | 37×29 | 1 | 12 |
| `gray16.pgm` | 37×29 | 1 | 16 |
| `rgb8.ppm` | 35×27 | 3 | 8 |
| `rgb16.ppm` | 35×27 | 3 | 16 |

Each source has four bands: a gradient, noise, a noisy diagonal gradient, and full-range jumps.
At 16 bits the jumps produce the difference 32768, which is difference category 16 (ITU T.81 Table H.2).

## Scan scripts

`noninterleaved.scans` puts each component in its own scan, with predictors 1, 4 and 7.
`partial.scans` interleaves components 0 and 1 (predictor 5), then codes component 2 alone (predictor 2).

## Commands

Run in this directory. The file name gives the source, the predictor (`psv`), the point transform (`pt`)
and the restart interval in rows (`restart<N>`) or in MCUs (`restart<N>b`).

```
cjpeg -precision 8 -lossless 1 -outfile gray8-psv1.jpg gray8.pgm
cjpeg -precision 8 -lossless 2 -outfile gray8-psv2.jpg gray8.pgm
cjpeg -precision 8 -lossless 3 -outfile gray8-psv3.jpg gray8.pgm
cjpeg -precision 8 -lossless 4 -outfile gray8-psv4.jpg gray8.pgm
cjpeg -precision 8 -lossless 5 -outfile gray8-psv5.jpg gray8.pgm
cjpeg -precision 8 -lossless 6 -outfile gray8-psv6.jpg gray8.pgm
cjpeg -precision 8 -lossless 7 -outfile gray8-psv7.jpg gray8.pgm
cjpeg -precision 16 -lossless 1 -outfile gray16-psv1.jpg gray16.pgm
cjpeg -precision 16 -lossless 2 -outfile gray16-psv2.jpg gray16.pgm
cjpeg -precision 16 -lossless 3 -outfile gray16-psv3.jpg gray16.pgm
cjpeg -precision 16 -lossless 4 -outfile gray16-psv4.jpg gray16.pgm
cjpeg -precision 16 -lossless 5 -outfile gray16-psv5.jpg gray16.pgm
cjpeg -precision 16 -lossless 6 -outfile gray16-psv6.jpg gray16.pgm
cjpeg -precision 16 -lossless 7 -outfile gray16-psv7.jpg gray16.pgm
cjpeg -precision 8 -lossless 1 -outfile rgb8-psv1.jpg rgb8.ppm
cjpeg -precision 8 -lossless 2 -outfile rgb8-psv2.jpg rgb8.ppm
cjpeg -precision 8 -lossless 3 -outfile rgb8-psv3.jpg rgb8.ppm
cjpeg -precision 8 -lossless 4 -outfile rgb8-psv4.jpg rgb8.ppm
cjpeg -precision 8 -lossless 5 -outfile rgb8-psv5.jpg rgb8.ppm
cjpeg -precision 8 -lossless 6 -outfile rgb8-psv6.jpg rgb8.ppm
cjpeg -precision 8 -lossless 7 -outfile rgb8-psv7.jpg rgb8.ppm
cjpeg -precision 2 -lossless 1 -outfile gray2-psv1.jpg gray2.pgm
cjpeg -precision 2 -lossless 4 -outfile gray2-psv4.jpg gray2.pgm
cjpeg -precision 12 -lossless 2 -outfile gray12-psv2.jpg gray12.pgm
cjpeg -precision 12 -lossless 5 -outfile gray12-psv5.jpg gray12.pgm
cjpeg -precision 12 -lossless 7 -outfile gray12-psv7.jpg gray12.pgm
cjpeg -precision 16 -lossless 4 -outfile rgb16-psv4.jpg rgb16.ppm
cjpeg -precision 16 -lossless 6 -outfile rgb16-psv6.jpg rgb16.ppm
cjpeg -precision 2 -lossless 7,1 -outfile gray2-psv7-pt1.jpg gray2.pgm
cjpeg -precision 8 -lossless 1,2 -outfile gray8-psv1-pt2.jpg gray8.pgm
cjpeg -precision 8 -lossless 4,3 -outfile gray8-psv4-pt3.jpg gray8.pgm
cjpeg -precision 12 -lossless 6,5 -outfile gray12-psv6-pt5.jpg gray12.pgm
cjpeg -precision 16 -lossless 5,4 -outfile gray16-psv5-pt4.jpg gray16.pgm
cjpeg -precision 16 -lossless 7,15 -outfile gray16-psv7-pt15.jpg gray16.pgm
cjpeg -precision 8 -lossless 3,1 -outfile rgb8-psv3-pt1.jpg rgb8.ppm
cjpeg -precision 16 -lossless 2,7 -outfile rgb16-psv2-pt7.jpg rgb16.ppm
cjpeg -precision 8 -lossless 4 -restart 1 -outfile gray8-psv4-restart1.jpg gray8.pgm
cjpeg -precision 16 -lossless 6,2 -restart 3 -outfile gray16-psv6-pt2-restart3.jpg gray16.pgm
cjpeg -precision 8 -lossless 5 -restart 2 -outfile rgb8-psv5-restart2.jpg rgb8.ppm
cjpeg -precision 8 -lossless 7 -restart 70B -outfile rgb8-psv7-restart70b.jpg rgb8.ppm
cjpeg -precision 8 -scans noninterleaved.scans -outfile rgb8-noninterleaved.jpg rgb8.ppm
cjpeg -precision 8 -scans partial.scans -outfile rgb8-partial.jpg rgb8.ppm
cjpeg -precision 8 -scans noninterleaved.scans -restart 1 -outfile rgb8-noninterleaved-restart1.jpg rgb8.ppm
```

## Subsampled files

`cjpeg` ignores `-sample` in lossless mode, so it cannot write a subsampled lossless JPEG.
The script encodes these files itself, from ITU T.81 Annex H: one interleaved scan, 8-bit precision,
a 37×29 frame, and two Huffman tables.
Each component has its own source PGM, at the component's size (ITU T.81 A.1.1).
The script also decodes each file with `djpeg`, which repeats samples to upsample, and checks every component against its source.

| File | Sampling (HxV per component) | Predictor | Restart interval | Sources |
|---|---|---|---|---|
| `h2v1-psv4.jpg` | 2x1, 1x1, 1x1 | 4 | none | `h2v1-psv4-c<i>.pgm` |
| `h2v2-psv6-restart1.jpg` | 2x2, 1x1, 1x1 | 6 | 1 MCU row | `h2v2-psv6-restart1-c<i>.pgm` |
| `h1v2-h2v1-h1v1-psv7.jpg` | 1x2, 2x1, 1x1 | 7 | none | `h1v2-h2v1-h1v1-psv7-c<i>.pgm` |
