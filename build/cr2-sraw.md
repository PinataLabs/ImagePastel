# CR2 sRAW and mRAW colours

`build/cr2-sraw.py` refits how a Canon sRAW or mRAW file stores its colours. Every number that `Cr2SRawConverter`, `Cr2YccImage` and `Cr2ColorData.ReadSRawColor` use comes from this fit, apart from one white level that a file outside the corpus gives (see [Clipped highlights](#clipped-highlights)). Run it by hand. CI never runs it.

```
python -I build/cr2-sraw.py --tools-dir DIR            # refit, rewrite the report
python -I build/cr2-sraw.py --tools-dir DIR --check    # refit, exit 1 if the committed report differs
```

It needs Python 3 on Windows and nothing else. It takes about two minutes. `build/cr2-corpus.py` fetches the pinned LibRaw 0.22.3 build and the samples, each checked against its SHA-256. The script writes `tests/Images/Input/Cr2/SRaw/fit-report.json`.

## Sources

No code of LibRaw, rawspeed or dcraw was read (ADR 0005). The script uses three things:

- The four sRAW and mRAW samples, read with the script's own lossless JPEG reader, which follows ITU T.81.
- The output of LibRaw's `dcraw_emu`, run as a black box. The `-dsrawrgb1` and `-dsrawrgb2` switches are in its usage text.
- The raw sample of the same scene and exposure as each sRAW sample. LibRaw's sRAW handling plays no part in that check.

ExifTool 13.67 names MakerNote tag 0x4001 `ColorData` and its first value the version. It does not name the levels that this fit finds.

## What the samples show

| Sample | Sampling | ColorData version | Levels (R, G, G, B) at index |
|---|---|---|---|
| eos-40d-sraw2 | 2x1 | 3 | 838, 1170, 1170, 505 at 0x4E |
| eos-50d-sraw2 | 2x1 | 6 | 601, 1170, 1170, 753 at 0x4E |
| eos-50d-mraw | 2x2 | 6 | 602, 1170, 1170, 749 at 0x4E |
| eos-5d-mark-iii-sraw2 | 2x1 | 10 | 836, 1170, 1170, 437 at 0x7B |

### The stored samples

The strip is a lossless JPEG of three components: luma at 2x1 (sRAW) or 2x2 (mRAW), and two colour differences at 1x1. An MCU holds its luma samples and then Cb and Cr. The slices of tag 0xC640 count samples, so an MCU of four samples takes four of a slice's width. The scan holds every MCU row of the first slice, then every MCU row of the slice to its right.

Read this way, every colour difference equals what `dcraw_emu -dsrawrgb2` writes, on all four samples. No luma sample is more than 2 counts away, and none of the sampled ones more than half a count. (LibRaw's luma carries a gain of up to 1.00002, so the difference grows with brightness.)

The mRAW sample needs one deviation from T.81. T.81 predicts each component along its own lines. The mRAW sample predicts a luma sample from the luma sample coded before it, and the first luma sample of an MCU row from the first of the MCU row above. With T.81's order, 7,122,994 of the 7,126,416 luma samples are wrong. With the coded order, none is. **Only the eos-50d-mraw sample supports this.** For 2x1 the two orders are the same.

The 50D mRAW sample stores 3344 columns. Its image is the left 3272.

### The conversion

LibRaw's converted output, fitted per channel as `gain * (Y + p Cb + q Cr) + offset` on a 65535 scale:

| Sample | Channel | gain | p | q | rms | max |
|---|---|---|---|---|---|---|
| eos-40d-sraw2 | R | 3.73823 | 0.00004 | 1.00000 | 1.15 | 2.1 |
| | G | 5.21865 | -0.18994 | -0.49994 | 1.90 | 4.6 |
| | B | 2.25389 | 0.99993 | -0.00015 | 1.16 | 2.0 |
| eos-5d-mark-iii-sraw2 | R | 3.73047 | 0.00003 | 1.00005 | 1.16 | 2.8 |
| | G | 5.21877 | -0.18989 | -0.49994 | 1.89 | 5.0 |
| | B | 1.94923 | 1.00005 | 0.00004 | 1.16 | 2.3 |
| eos-50d-sraw2 | R | 2.67965 | 0.01284 | 5.59835 | 1.38 | 3.4 |
| | G | 5.21889 | -1.37664 | -2.86865 | 1.88 | 5.0 |
| | B | 3.35931 | 7.09125 | -0.02415 | 1.53 | 4.4 |
| eos-50d-mraw | R | 2.68360 | 0.01282 | 5.59837 | 1.37 | 4.2 |
| | G | 5.21881 | -1.37643 | -2.86859 | 1.90 | 5.2 |
| | B | 3.33980 | 7.09099 | -0.02439 | 1.48 | 4.3 |

The residuals are those of rounding: LibRaw's output is whole numbers at four to five times the stored scale.

Three facts come out of it.

- **Two matrices.** The 40D and 5D Mark III store `R = Y + Cr`, `B = Y + Cb`, `G = Y - 0.18992 Cb - 0.49994 Cr`. The code takes the 0 and 1 as exact and the green row as the mean of the two samples. The 50D stores smaller colour differences. The code uses the mean of its two samples. `Cr2SRawMatrix` names the two as `FullDifference` and `QuarterDifference`.
- **The levels.** `gain * 1024 / level` is 4.5675 for every channel of every sample. So LibRaw's output is the stored image times `level / 1024`, on a scale where 14348 is white. The stored image times `level / 1024` is therefore in one unit for all three channels. The check against the raw file shows that the unit is the count of the raw mosaic above black.
- **Black and zero.** The three offsets of a sample solve to one luma value of black and one zero for each colour difference. The 40D has black at 512.8 and zero at 16384.1 and 16383.8. The 5D Mark III has 0.8, 16384.2 and 16383.7. The 50D sRAW sample has 1.0, 16382.0 and 16382.0. The 50D mRAW sample has 1.0, 16380.0 and 16380.0. The code takes black as 512 or 0, since the fraction is the same 0.8 on every sample and so belongs to LibRaw's rounding. It takes zero as 16384 less 2 per luma row on the 50D.

### Clipped highlights

The camera stores a blown highlight as one luma value.

| Sample | Luma | Pixels | Cb, Cr there (less 16384) |
|---|---|---|---|
| eos-5d-mark-iii-sraw2 | 13450 | 199 | 0, 0 |
| eos-50d-sraw2 | 12932 | 64 | 19, 24 |
| eos-50d-mraw | 12930 to 12932 | 95 at 12931 | 18, 24 |
| eos-40d-sraw2 | none (highest luma 8126) | | |

The raw samples of the same cameras saturate at 13417 counts above black (5D Mark III) and at 12117 to 12409 (50D). So the clip of luma is the saturation of the sensor, and the decoder uses it as the saturation level.

No value of the ColorData holds the clip level of any sample.

**A file with few or no clipped pixels.** The decoder finds the clip as a spike in the histogram, and a few blown pixels make none. White is then a fixed value for the ColorData version. A white above the real clip leaves the blown pixels tinted. A white below it only cuts the brightest tones. So the value is the lowest clip of the files of that version:

| ColorData version | White without a spike | From |
|---|---|---|
| 6 | 12930 | The two 50D samples, 12930 to 12932, ISO 100 |
| 10 | 13354 | The 5D Mark III sample, 13450, ISO 200. Two files outside the corpus: the mRAW file of the same scene, 13447 to 13450, and an EOS 6D sRAW file, 13354 to 13359, ISO 100 |
| 3 | 512 + 14348 | No clipped sample. LibRaw's white |
| Others | 14348 | No sample. LibRaw's white |

The files outside the corpus are in the [raw.pixls.us archive](https://raw.pixls.us/data/Canon/), where the corpus comes from: `EOS 5D Mark III/5G4A9395.CR2` (SHA-256 `bca87871cd91523e0ff4450a51a1a677de9241c3110b213b99198b9ed3751f66`) and `EOS 6D/EOS_6D_sRAW.CR2` (`a4f71895b4c5087791ed2cb97b30790ae9d52a9e7b66f0c9ea91cf3e4a12335b`). The script does not fetch them.

**Which pixels are blown.** Undoing the camera's scaling tints a colourless highlight, so the decoder raises every channel of a blown pixel to white. Luma alone does not name one: a bright, even, coloured surface can also make a spike. A blown pixel has no colour of its own, but at the edge of a highlight it takes some from its neighbours. The script therefore takes, for each pixel at or above the clip, the stored colour differences that the pixel's colour is the mean of, and keeps the least coloured one. The number is the largest distance of a channel from luma, as a share of the range from black to white:

| File | Blown pixels | Median | 95th percentile | Largest |
|---|---|---|---|---|
| eos-5d-mark-iii-sraw2 | 199 | 0.0000 | 0.0153 | 0.0373 |
| eos-50d-sraw2 | 64 | 0.0115 | 0.0126 | 0.0142 |
| eos-50d-mraw | 178 | 0.0121 | 0.0131 | 0.0284 |
| 5G4A9395.CR2 (5D Mark III mRAW) | 315 | 0.0000 | 0.0014 | 0.0503 |
| EOS_6D_sRAW.CR2 | 645 | 0.0000 | 0.0000 | 0.0374 |

The decoder accepts a share up to 1/16 (0.0625). Every blown pixel of the five files develops to white with the as-shot, the daylight and a custom white balance. Measured on the mean colour instead of the least coloured neighbour, the largest share is 0.19, which would let real colours through.

### Where a colour difference lies

`dcraw_emu -dsrawrgb1` interpolates the colour differences. On every sample, a pixel at an odd column holds the mean of the two stored values beside it, to within the rounding. On the mRAW sample, a pixel on an odd row holds the mean of the values above and below. So LibRaw takes a colour difference to belong to the left pixel of its pair and to the upper line.

The samples say little on their own. The script fits the fine detail of each colour difference against the fine detail of luma at the left pixel, at the right pixel, and at their mean. The share that stays unexplained:

| Sample | Cb: left, right, mean | Cr: left, right, mean |
|---|---|---|
| eos-40d-sraw2 | 0.70, 1.00, 0.87 | 0.66, 0.79, 0.60 |
| eos-50d-sraw2 | 0.97, 1.00, 0.99 | 1.00, 1.00, 1.00 |
| eos-50d-mraw | 0.99, 1.00, 1.00 | 1.00, 1.00, 1.00 |
| eos-5d-mark-iii-sraw2 | 1.00, 0.96, 0.99 | 0.98, 0.98, 0.97 |

Only the Cb of the 40D sample speaks clearly, and it says left. Its Cr does not separate left from the mean. **The vertical placing in an mRAW file rests on LibRaw's choice alone.**

### The raw file of the same scene

Each sRAW sample has a raw sample of the same scene at the same exposure. The script converts the stored image as the decoder does, without LibRaw, and compares the means of a 24 by 16 grid of cells with the means of the raw mosaic less black. Cells that hold a sample above 80% of the highest are left out.

| Sample | Mean ratio R, G, B | Spread ratio R, G, B | Correlation of cells R, G, B |
|---|---|---|---|
| eos-40d-sraw2 | 0.995, 1.005, 1.010 | 0.996, 0.998, 1.001 | 0.999, 0.999, 0.999 |
| eos-50d-sraw2 | 1.016, 0.997, 1.023 | 0.985, 0.992, 0.995 | 0.998, 0.997, 0.997 |
| eos-50d-mraw | 1.010, 0.966, 1.018 | 0.990, 0.991, 0.988 | 0.988, 0.988, 0.988 |
| eos-5d-mark-iii-sraw2 | 1.008, 1.015, 1.010 | 1.037, 1.033, 1.026 | 0.821, 0.794, 0.767 |

The framing of the 5D Mark III pair differs, so its cells do not line up and only its means count. The correlations between channels also agree with the raw file to three decimals on every sample (see the report). With the `FullDifference` matrix on the 50D they do not: every pair of channels comes out at 0.9999.

## What is not known

- ColorData versions other than 3, 6 and 10. `Cr2SRawColor.Unknown` takes them to be as version 10. No sample supports that, and the files below contradict it for versions 7 and 9.
- Whether the clip of luma changes with the ISO setting. Each camera has clipped files at one ISO setting only.
- The index 0x7B and the coded-order prediction each rest on one sample of the corpus.
- The EOS-1D Mark III drops leading samples of each line of its mosaic. Whether its sRAW files do is not known. No sample exists.

## Files of other cameras

The layout follows the ColorData version, not the camera's name. The same fit was run once by hand on files of other cameras from the raw.pixls.us archive:

| Camera | ColorData version | What LibRaw's output fits | Read by the decoder |
|---|---|---|---|
| EOS 5D Mark II sRAW, mRAW | 6 | `QuarterDifference`, levels at 0x4E, zero at 16383.6 and 16382.6 | As the 50D. The zero is 1.6 and 2.6 counts too low, which does not show |
| EOS 6D, 70D sRAW, 5D Mark III mRAW | 10 | `FullDifference`, levels at 0x7B, zero at 16384 | Right |
| EOS 7D sRAW, mRAW, 1D Mark IV sRAW | 7 | `QuarterDifference`, levels at 0x4E | Wrong: as version 10, so the photo is almost grey |
| EOS 60D sRAW | 9 | `QuarterDifference`, levels at 0x4E | Wrong: as version 10, so the photo is almost grey |
| EOS 6D, 70D mRAW | 10 | Not fitted | Not at all: the frame header gives 2736x4104 for an image of 4104x2736, and the decoder throws `InvalidImageContentException` |
