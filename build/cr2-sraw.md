# CR2 sRAW and mRAW colours

`build/cr2-sraw.py` refits how a Canon sRAW or mRAW file stores its colours. Every number that `Cr2SRawConverter`, `Cr2YccImage` and `Cr2SRawLayout` use comes from this fit, apart from two white levels that files outside the corpus give (see [Clipped highlights](#clipped-highlights)). Run it by hand. CI never runs it.

```
python -I build/cr2-sraw.py --tools-dir DIR            # refit, rewrite the report
python -I build/cr2-sraw.py --tools-dir DIR --check    # refit, exit 1 if the committed report differs
```

It needs Python 3 on Windows and nothing else. It takes about seven minutes. `build/cr2-corpus.py` fetches the pinned LibRaw 0.22.3 build and the samples, each checked against its SHA-256. Four raw files (143 MiB) are used by this script alone, so the script pins them itself and they are not in the corpus. The script writes `tests/Images/Input/Cr2/SRaw/fit-report.json`.

## Sources

No code of LibRaw, rawspeed or dcraw was read (ADR 0005). The script uses three things:

- The ten sRAW and mRAW samples, read with the script's own lossless JPEG reader, which follows ITU T.81.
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
| eos-7d-sraw2 | 2x1 | 7 | 844, 1170, 1170, 488 at 0x4E |
| eos-60d-sraw2 | 2x1 | 9 | 667, 1170, 1170, 620 at 0x4E |
| eos-7d-mark-ii-mraw | 2x2 | 11 | 552, 1170, 1170, 747 at 0x7B |
| eos-5ds-sraw2 | 2x1 | 12 | 578, 1170, 1170, 525 at 0x80 |
| eos-5d-mark-iv-mraw | 2x2 | 13 | 590, 1170, 1170, 792 at 0x80 |
| eos-6d-mark-ii-sraw2 | 2x1 | 15 | 605, 1170, 1170, 622 at 0x80 |

### The stored samples

The strip is a lossless JPEG of three components: luma at 2x1 (sRAW) or 2x2 (mRAW), and two colour differences at 1x1. An MCU holds its luma samples and then Cb and Cr. The slices of tag 0xC640 count samples, so an MCU of four samples takes four of a slice's width. The scan holds every MCU row of the first slice, then every MCU row of the slice to its right.

Read this way, every colour difference equals what `dcraw_emu -dsrawrgb2` writes, on all ten samples. No luma sample is more than 2 counts away. (LibRaw's luma carries a gain of up to 1.00002, so the difference grows with brightness.)

The mRAW samples need one deviation from T.81. T.81 predicts each component along its own lines. An mRAW file predicts a luma sample from the luma sample coded before it, and the first luma sample of an MCU row from the first of the MCU row above. With T.81's order, almost every luma sample of the three mRAW samples is wrong (7,122,994 of 7,126,416 on the 50D). With the coded order, none is. For 2x1 the two orders are the same.

**The frame can have another shape than the image.** The frame header of an mRAW file gives the size of the image up to ColorData version 9 and for the EOS 5D Mark III. For the other files of version 10 and later it does not:

| Camera | Frame | Image |
|---|---|---|
| EOS 6D, 70D, 7D Mark II, 1D X Mark II | 2736x4104 | 4104x2736 |
| EOS 5D Mark IV | 2520x6720 | 5040x3360 |
| EOS 80D | 4032x3402 | 4536x3024 |
| EOS 5DS, 5DS R | 3888x7200 | 6480x4320 |
| EOS 6D Mark II | 3888x3770 | 4680x3132 |

The two always hold the same number of MCUs, and the slices always tile the width of the image. So the scan is one run of MCUs. The width of the frame only says where a row of the scan ends, which matters to the prediction. The decoder requires both facts and that neither side cuts an MCU. This was checked against LibRaw's stored samples on the 7D Mark II and 5D Mark IV samples, and on files of the EOS 6D and 70D. For the 1D X Mark II and the last three rows only the headers of the mRAW files were read.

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
| eos-7d-sraw2 | R | 3.76561 | 0.01167 | 5.59726 | 1.58 | 3.9 |
| | G | 5.21873 | -1.37669 | -2.86865 | 1.90 | 4.7 |
| | B | 2.17576 | 7.08918 | -0.02507 | 1.32 | 3.1 |
| eos-60d-sraw2 | R | 2.97657 | 0.01196 | 5.59758 | 1.44 | 3.5 |
| | G | 5.21881 | -1.37680 | -2.86887 | 1.90 | 5.0 |
| | B | 2.76561 | 7.09086 | -0.02425 | 1.40 | 4.3 |
| eos-7d-mark-ii-mraw | R | 2.46091 | 0.00003 | 0.99999 | 1.15 | 2.1 |
| | G | 5.21877 | -0.18991 | -0.49997 | 1.90 | 4.6 |
| | B | 3.33197 | 1.00001 | -0.00004 | 1.16 | 2.1 |
| eos-5ds-sraw2 | R | 2.57816 | 0.00009 | 1.00018 | 1.16 | 2.6 |
| | G | 5.21879 | -0.18985 | -0.49978 | 1.90 | 5.2 |
| | B | 2.33986 | 1.00003 | 0.00004 | 1.15 | 2.6 |
| eos-5d-mark-iv-mraw | R | 2.63281 | -0.00001 | 0.99998 | 1.15 | 2.0 |
| | G | 5.21878 | -0.18998 | -0.50002 | 1.91 | 5.3 |
| | B | 3.53125 | 1.00000 | 0.00001 | 1.15 | 2.0 |
| eos-6d-mark-ii-sraw2 | R | 2.69922 | -0.00001 | 0.99999 | 1.15 | 2.0 |
| | G | 5.21885 | -0.18991 | -0.49999 | 1.90 | 4.8 |
| | B | 2.77344 | 1.00001 | 0.00000 | 1.16 | 2.9 |

The residuals are those of rounding: LibRaw's output is whole numbers at four to five times the stored scale.

Three facts come out of it.

- **Two matrices.** The 40D, and every camera from the 5D Mark III on, store `R = Y + Cr`, `B = Y + Cb`, `G = Y - 0.18992 Cb - 0.49994 Cr`. The code takes the 0 and 1 as exact and the green row as the mean of the 40D and 5D Mark III samples. The 50D, 7D and 60D store smaller colour differences. The code uses the mean of the two 50D samples. The later samples fit the same rows to within 0.002. `Cr2SRawMatrix` names the two as `FullDifference` and `QuarterDifference`.
- **The levels.** `gain * 1024 / level` is 4.564 to 4.570 for every channel of every sample, and 4.5675 for green. So LibRaw's output is the stored image times `level / 1024`, on a scale where 14348 is white. The stored image times `level / 1024` is therefore in one unit for all three channels. The check against the raw file shows that the unit is the count of the raw mosaic above black.
- **Black and zero.** The three offsets of a sample solve to one luma value of black and one zero for each colour difference. The 40D has black at 512.8 and zero at 16384.1 and 16383.8. The 5D Mark III has 0.8, 16384.2 and 16383.7. The 50D sRAW sample has 1.0, 16382.0 and 16382.0. The 50D mRAW sample has 1.0, 16380.0 and 16380.0. The code takes black as 512 or 0, since the fraction is 0.8 to 1.0 on every sample and so belongs to LibRaw's rounding. It takes zero as 16384 less 2 per luma row on the 50D. The later `FullDifference` samples have black at 0.8 and zero at 16383.8 to 16384.0. For the 7D and 60D see [the zero of the smaller colour differences](#the-zero-of-the-smaller-colour-differences).

### The zero of the smaller colour differences

With the `QuarterDifference` matrix, one count of a colour difference is up to seven counts of a channel, so the zero shows in the shadows of a dark photo. LibRaw's zero is not the same for every camera of one ColorData version. The files themselves show the zero in another way: where the scene is black, the stored colour differences are the zero. `darkestGroups` in the report is their mean over the darkest pixels.

| File | ColorData version | LibRaw's zero (less 16384) | Cb, Cr of the darkest pixels (less 16384) |
|---|---|---|---|
| eos-50d-sraw2 | 6 | -2.0 | -0.9, -1.1 |
| eos-50d-mraw | 6 | -4.0 | -1.6, -2.2 |
| EOS 5D Mark II sRAW | 6 | -0.4 | -2.8, 0.0 |
| EOS 5D Mark II mRAW | 6 | -1.4 | -1.7, -2.6 |
| eos-7d-sraw2 | 7 | -2.0 | -1.1, -1.0 |
| EOS 7D mRAW | 7 | -4.0 | -1.8, -1.4 |
| EOS-1D Mark IV sRAW | 7 | -0.5 | -1.3, -1.3 |
| EOS-1D Mark IV mRAW | 7 | -1.5 | -1.7, -1.8 |
| eos-60d-sraw2 | 9 | -0.5 | -0.2, -1.3 |
| EOS 60D mRAW | 9 | -1.5 | -0.5, -1.7 |

The files agree on about 1 count per luma row, which also lies between LibRaw's two values. Versions 7 and 9 take that. Version 6 keeps LibRaw's 2 per luma row for the 50D. The darkest pixels suggest 1 there too, so the deepest shadows of version 6 files may have a slight tint.

### Clipped highlights

The camera stores a blown highlight as one luma value.

| Sample | Luma | Pixels | Cb, Cr there (less 16384) |
|---|---|---|---|
| eos-5d-mark-iii-sraw2 | 13450 | 199 | 0, 0 |
| eos-50d-sraw2 | 12932 | 64 | 19, 24 |
| eos-50d-mraw | 12930 to 12932 | 95 at 12931 | 18, 24 |
| eos-5ds-sraw2 | 13408 | 200456 | 0, 0 |
| eos-5d-mark-iv-mraw | 14708 | 66 | 384, 384 |
| eos-7d-sraw2 | 11098 | 10 | 298, 141 |
| The other four | none (highest luma 8126 to 11060) | | |

The raw samples of two of the cameras saturate at 13417 counts above black (5D Mark III) and at 12117 to 12409 (50D). So the clip of luma is the saturation of the sensor, and the decoder uses it as the saturation level.

No value of the ColorData holds the clip level of any sample.

**A file with few or no clipped pixels.** The decoder finds the clip as a spike in the histogram, and a few blown pixels make none. White is then a fixed value for the ColorData version. A white above the real clip leaves the blown pixels tinted. A white below it only cuts the brightest tones. So the value is the lowest clip of the files of that version:

| ColorData version | White without a spike | From |
|---|---|---|
| 6 | 12930 | The two 50D samples, 12930 to 12932, ISO 100 |
| 10 | 13354 | The 5D Mark III sample, 13450, ISO 200. Two files outside the corpus: the mRAW file of the same scene, 13447 to 13450, and an EOS 6D sRAW file, 13354 to 13359, ISO 100 |
| 12 | 13408 | The 5DS sample, ISO 1000 |
| 13 | 13920 | The 5D Mark IV sample, 14708. Two files outside the corpus: an EOS-1D X Mark II sRAW file, 13920, and an EOS 80D sRAW file, 14708 |
| 3 | 512 + 14348 | No clipped sample. LibRaw's white |
| 7 | 14348 | LibRaw's white. The clip of the 7D files is that of a coloured highlight, see below |
| 9, 11, 15 | 14348 | No clipped sample. LibRaw's white |

**The EOS 7D** clips its highlights with a colour: at luma 11098 and 11080 in its sRAW and mRAW files of one scene, with Cb and Cr about 300 and 141 above 16384. The scene is lit by lamps and the camera was set to daylight. Where a white highlight would clip is not known. With white at 11080 the photo is 0.37 EV brighter than LibRaw's, and the 1D Mark IV files, which have the same version and no clip, too. So the code keeps LibRaw's white. The blown lamp reflections of this file then come out a warm white (255, 240, 201) instead of white. They are 10 pixels of 4.5 million.

The files outside the corpus are CC0 files of the [raw.pixls.us archive](https://raw.pixls.us/data/Canon/), where the corpus comes from: `EOS 5D Mark III/5G4A9395.CR2` (SHA-256 `bca87871cd91523e0ff4450a51a1a677de9241c3110b213b99198b9ed3751f66`), `EOS 6D/EOS_6D_sRAW.CR2` (`a4f71895b4c5087791ed2cb97b30790ae9d52a9e7b66f0c9ea91cf3e4a12335b`), `EOS-1D X Mark II/AZ1I2272.CR2` (`35b66b2fc26a015ee622af7269eaf3e694fa6f5b6126ade27d910957d417d81a`) and `EOS 80D/IMG_0096.CR2` (`f9c5404b57248c21e9b269721aa0d721c3b1281c94ebdee3c50bf32db42613a8`). The script does not fetch them.

**Which pixels are blown.** Undoing the camera's scaling tints a colourless highlight, so the decoder raises every channel of a blown pixel to white. Luma alone does not name one: a bright, even, coloured surface can also make a spike. A blown pixel has no colour of its own, but at the edge of a highlight it takes some from its neighbours. The script therefore takes, for each pixel at or above the clip, the stored colour differences that the pixel's colour is the mean of, and keeps the least coloured one. The number is the largest distance of a channel from luma, as a share of the range from black to white:

| File | Blown pixels | Median | 95th percentile | Largest |
|---|---|---|---|---|
| eos-5d-mark-iii-sraw2 | 199 | 0.0000 | 0.0153 | 0.0373 |
| eos-50d-sraw2 | 64 | 0.0115 | 0.0126 | 0.0142 |
| eos-50d-mraw | 178 | 0.0121 | 0.0131 | 0.0284 |
| 5G4A9395.CR2 (5D Mark III mRAW) | 315 | 0.0000 | 0.0014 | 0.0503 |
| EOS_6D_sRAW.CR2 | 645 | 0.0000 | 0.0000 | 0.0374 |
| eos-5ds-sraw2 | 200533 | 0.0000 | 0.0000 | 0.0762 |
| eos-5d-mark-iv-mraw | 66 | 0.0261 | 0.0281 | 0.0288 |
| AZ1I2272.CR2 (1D X Mark II sRAW) | 1213 | 0.0629 | 0.0629 | 0.0725 |
| IMG_0096.CR2 (80D sRAW) | 55934 | 0.0001 | 0.0001 | 0.0496 |

The decoder accepts a share up to 1/12 (0.083). Every blown pixel of the files whose blown pixels were counted after development (the first five and the 1D X Mark II) develops to white with the as-shot, the daylight and a custom white balance. Measured on the mean colour instead of the least coloured neighbour, the largest share is 0.19, which would let real colours through.

### Where a colour difference lies

`dcraw_emu -dsrawrgb1` interpolates the colour differences. On every sample, a pixel at an odd column holds the mean of the two stored values beside it, to within the rounding. On the mRAW samples, a pixel on an odd row holds the mean of the values above and below. So LibRaw takes a colour difference to belong to the left pixel of its pair and to the upper line.

The samples say little on their own. The script fits the fine detail of each colour difference against the fine detail of luma at the left pixel, at the right pixel, and at their mean. The share that stays unexplained:

| Sample | Cb: left, right, mean | Cr: left, right, mean |
|---|---|---|
| eos-40d-sraw2 | 0.70, 1.00, 0.87 | 0.66, 0.79, 0.60 |
| eos-50d-sraw2 | 0.97, 1.00, 0.99 | 1.00, 1.00, 1.00 |
| eos-50d-mraw | 0.99, 1.00, 1.00 | 1.00, 1.00, 1.00 |
| eos-5d-mark-iii-sraw2 | 1.00, 0.96, 0.99 | 0.98, 0.98, 0.97 |
| eos-7d-sraw2 | 0.97, 0.99, 0.97 | 0.93, 0.96, 0.91 |
| eos-60d-sraw2 | 1.00, 1.00, 1.00 | 0.98, 0.99, 0.98 |
| eos-7d-mark-ii-mraw | 1.00, 0.97, 1.00 | 0.95, 0.99, 0.95 |
| eos-5ds-sraw2 | 0.98, 0.98, 0.98 | 0.84, 0.87, 0.81 |
| eos-5d-mark-iv-mraw | 0.86, 0.86, 0.83 | 0.95, 0.94, 0.93 |
| eos-6d-mark-ii-sraw2 | 0.99, 1.00, 0.99 | 1.00, 1.00, 1.00 |

Only the Cb of the 40D sample speaks clearly, and it says left. Its Cr does not separate left from the mean. **The vertical placing in an mRAW file rests on LibRaw's choice alone.**

### The raw file of the same scene

Each sRAW sample has a raw sample of the same scene at the same exposure. The script converts the stored image as the decoder does, without LibRaw, and compares the means of a 24 by 16 grid of cells with the means of the raw mosaic less black. Cells that hold a sample above 80% of the highest are left out.

| Sample | Mean ratio R, G, B | Spread ratio R, G, B | Correlation of cells R, G, B |
|---|---|---|---|
| eos-40d-sraw2 | 0.995, 1.005, 1.010 | 0.996, 0.998, 1.001 | 0.999, 0.999, 0.999 |
| eos-50d-sraw2 | 1.016, 0.997, 1.023 | 0.985, 0.992, 0.995 | 0.998, 0.997, 0.997 |
| eos-50d-mraw | 1.010, 0.966, 1.018 | 0.990, 0.991, 0.988 | 0.988, 0.988, 0.988 |
| eos-5d-mark-iii-sraw2 | 1.008, 1.015, 1.010 | 1.037, 1.033, 1.026 | 0.821, 0.794, 0.767 |
| eos-7d-sraw2 | 0.976, 0.982, 0.982 | 0.930, 0.940, 0.932 | 0.619, 0.574, 0.559 |
| eos-60d-sraw2 | 0.974, 0.982, 0.985 | 0.999, 1.001, 1.001 | 0.951, 0.951, 0.950 |
| eos-7d-mark-ii-mraw | 0.938, 0.948, 0.945 | 0.938, 0.946, 0.946 | 0.999, 0.999, 0.999 |
| eos-5ds-sraw2 | 0.992, 1.020, 1.035 | 1.005, 1.037, 1.090 | 0.986, 0.986, 0.979 |
| eos-5d-mark-iv-mraw | 0.867, 0.866, 0.856 | 0.835, 0.843, 0.845 | 0.886, 0.880, 0.885 |
| eos-6d-mark-ii-sraw2 | 1.045, 1.048, 1.046 | 1.046, 1.042, 1.035 | 0.997, 0.997, 0.997 |

The framing of the 5D Mark III, 7D, 60D and 5D Mark IV pairs differs, so their cells do not line up and only their means count. The three ratios of a sample agree with each other to within 0.052, and to within 0.011 on five of the six later samples (0.043 on the 5DS). A wrong level or matrix would part them. A ratio off 1 in all three channels, as on the 5D Mark IV, is a difference of light or framing between the two shots. The correlations between channels also agree with the raw file on the first four samples to three decimals (see the report). With the `FullDifference` matrix on the 50D they do not: every pair of channels comes out at 0.9999.

## What is not known

- How ColorData versions without a sample store the colours. The decoder does not develop such files. See [Other versions](#other-versions).
- Whether the clip of luma changes with the ISO setting. Each camera has clipped files at one ISO setting only. It does change with the camera within one version: 13450 and 13354 in version 10, 14708 and 13920 in version 13.
- Where a white highlight clips in versions 7, 9, 11 and 15. A clip below luma 12288 is not looked for, because `RawWhiteLevel` reads the top quarter of the range only.
- The raw file of the EOS-1D Mark III stores two samples before the first pixel. Whether its sRAW files do is not known. No sample exists, and the decoder does not develop these files.

## Files of other cameras

The layout follows the ColorData version, not the camera's name. The header of every sRAW and mRAW file in the raw.pixls.us archive was read on 2026-12-28: 32 files of 16 cameras, all CC0. Each has the 1170 pair at the index in this table, and nowhere else in the first 300 values. One or more files of most cameras were also fitted and developed. The last column is the difference from Magick.NET as the tests measure it (mean and 95th percentile of CIEDE2000, at 1/8 size), with the limits 4 and 8.

| ColorData version | Camera | Matrix | Index | File | Difference |
|---|---|---|---|---|---|
| 3 | EOS 40D | Full | 0x4E | eos-40d-sraw2 | 0.90, 1.20 |
| 6 | EOS 50D | Quarter | 0x4E | eos-50d-sraw2, eos-50d-mraw | 1.04, 2.27 and 1.11, 2.27 |
| 6 | EOS 5D Mark II | Quarter | 0x4E | sRAW, mRAW | 2.39, 3.49 and 2.77, 5.02 |
| 7 | EOS 7D | Quarter | 0x4E | eos-7d-sraw2, mRAW | 1.79, 4.09 and 2.77, 7.18 |
| 7 | EOS-1D Mark IV | Quarter | 0x4E | sRAW, mRAW | 0.80, 1.54 and 0.68, 1.40 |
| 9 | EOS 60D | Quarter | 0x4E | eos-60d-sraw2, mRAW | 0.44, 0.67 and 0.40, 0.59 |
| 10 | EOS 5D Mark III | Full | 0x7B | eos-5d-mark-iii-sraw2, mRAW | 1.43, 2.25 and 1.41, 2.23 |
| 10 | EOS 6D | Full | 0x7B | sRAW, mRAW | 1.53, 2.10 and 1.51, 2.12 |
| 10 | EOS 70D | Full | 0x7B | sRAW, mRAW | 1.05, 1.53 and 1.06, 1.52 |
| 11 | EOS 7D Mark II | Full | 0x7B | eos-7d-mark-ii-mraw, sRAW | 0.21, 1.34 and 0.23, 1.37 |
| 12 | EOS 5DS | Full | 0x80 | eos-5ds-sraw2 | 0.90, 1.75 |
| 12 | EOS 5DS R | Full, not checked | 0x80 | Header only | |
| 13 | EOS 5D Mark IV | Full | 0x80 | eos-5d-mark-iv-mraw, sRAW | 0.67, 1.62 and 0.69, 1.65 |
| 13 | EOS-1D X Mark II | Full | 0x80 | sRAW | 0.82, 1.35 |
| 13 | EOS 80D | Full | 0x80 | sRAW | 0.48, 0.93 |
| 15 | EOS 6D Mark II | Full | 0x80 | eos-6d-mark-ii-sraw2 | 0.20, 0.48 |

The 7D's difference comes from the zero of the colour differences: with LibRaw's zero for the 7D it is 1.02, 1.46 and 1.12, 1.50, and that of the 1D Mark IV rises to 1.88, 4.24 and 3.03, 7.31.

### Other versions

ExifTool 13.67 names two more versions of cameras of the 40D's time: 2 (EOS-1D Mark III) and 4 (EOS-1Ds Mark III). The archive has no sRAW file of either. The corpus's raw file of the 1D Mark III does not hold the four levels. The layout of such a file, and of any other version without a sample, is not known. A guess goes wrong in silence:

- With the layout of the 5D Mark III, a file that has the layout of the 40D gives a hazy photo, because its black is at 512.
- With the same layout, a file that has the `QuarterDifference` matrix gives an almost grey photo.

Nothing cheap in the file tells these cases apart with certainty. The index of the levels does not: 0x4E goes with both matrices. The colours do not: small colour differences are either the other matrix or a scene without colour, such as fog or a page of text. A guess would give such a scene false colours.

So the decoder does not guess. The `Developed` target throws `NotSupportedException` for a version without a row in `Cr2SRawLayout`, and for a file without ColorData. The message names the `EmbeddedPreview` target, which gives the camera's JPEG. `Identify` works too. To support such a camera, add a sample file and fit it with this script.

A file of a known version whose four levels are zero or cut off is damaged, and gives `InvalidImageContentException`.
