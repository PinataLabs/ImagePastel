# Licence-clean per-camera colour matrices for CR2

Research for ticket #383 (map #381). Question: where can a table of camera-to-XYZ matrices keyed by Canon model come from, such that this Apache-2.0 library may ship it? ADR 0005 applies: no LibRaw, rawspeed or dcraw source or data tables (this includes the `adobe_coeff` table) were read. Only documentation pages, papers and data repositories with a stated licence were used. This is research, not legal advice.

## Short answer

1. **Do not ship Adobe-derived ColorMatrix values, and do not ship the NC-SA camspec data.** Both have unresolved or hostile licence terms (below).
2. **Recommended source: compute the matrices ourselves** from the Apache-2.0 `rawtoaces-data` repository (camera spectral sensitivities, CIE 1931 CMFs, an illuminant SPD, 190 training reflectance patches). A small offline tool fits a 3x3 camera-to-XYZ matrix per model by least squares; the shipped table holds only our own computed numbers. Licence chain: Apache-2.0 end to end, subject to the provenance risk below.
3. **Coverage is partial.** `rawtoaces-data` has 12 Canon bodies that shot CR2. Many CR2-era models have no data, so a fallback is needed.
4. **Canon's MakerNote does not appear to carry a camera-to-XYZ matrix.** It carries white-balance coefficients, black levels and "ColorCalib" terms, not a colour matrix.
5. **Open risk:** the provenance of the Canon spectral data in `rawtoaces-data` is not stated, and it may itself be estimated from Adobe DNG Converter ColorMatrix values.

## Candidate sources

| # | Source | Licence | Canon CR2 coverage | Verdict |
|---|--------|---------|--------------------|---------|
| A | `rawtoaces-data` spectral sensitivities | Apache-2.0 (repo LICENSE; each file header says `"license": "Apache-2.0"`) | 12 CR2 bodies (list below) | Recommended, with provenance caveat |
| B | Jiang et al. / camspec database (28 cameras) | CC BY-NC-SA 4.0, copyright RIT | 1D III, 20D, 300D, 40D, 50D, 500D, 5D II, 600D, 60D (per a pixls.us forum post) | Reject for shipping: NonCommercial and ShareAlike clash with Apache-2.0 |
| C | Adobe DNG Converter ColorMatrix1/2 values | Unknown; no DNG Converter EULA text found | About 1,000 cameras | Do not use until Adobe terms are confirmed |
| D | Solomatov and Akkaynak predicted sensitivities (COLOR-Lab-Eilat repo) | Repo has no licence (GitHub reports none); paper is CC BY 4.0 | Many, but derived from C | Do not use |
| E | Canon MakerNote (ColorData tables) | Format documented by ExifTool tag tables | Per model, but no matrix | Not a matrix source; useful for WB |
| F | Our own measurement (ColorChecker shots) | Ours | Only bodies we own | Validation, not coverage |

### A. rawtoaces-data (Apache-2.0)

- Repo: <https://github.com/AcademySoftwareFoundation/rawtoaces-data>. Its README says "rawtoaces-data is licensed under the Apache-2.0 license". Directory listing and file headers were read through the GitHub API.
- Contents: `data/camera` (spectral sensitivities, 380-780 nm at 5 nm), `data/illuminant` (one file, ISO 7589 studio tungsten), `data/cmf` (CIE 1931), `data/training` (190 reflectance patches; header licence Apache-2.0, creator scitech). Each file has a `license` field in its header.
- Canon CR2-era bodies present: Digital Rebel XTi (400D), EOS-1Ds Mark II, EOS-1Ds Mark III, 5D, 5D Mark II, 5D Mark III, 5D Mark IV, 5DS, 600D, 100D, 200D, 1D X Mark II. Also PowerShot S90 (whose raw format is CR2; confirm scope). The EOS M, R-series and newer files are CR3 or otherwise out of scope.
- Missing CR2-era Canon models include 300D, 350D, 450D, 500D, 550D, 650D, 700D, 750D, 1000D, 1100D, 1200D, 20D, 30D, 40D, 50D, 60D, 70D, 80D, 7D, 7D II, 6D, 6D II and the 1D-series bodies other than 1Ds II/III and 1D X II. This missing list is from general knowledge of Canon's lineup, not a source; verify when building the table.
- Method is standard colour science: integrate sensitivities x illuminant x patch reflectance for camera RGB, integrate CMFs x illuminant x reflectance for XYZ, least-squares fit a 3x3. The repo ships only a tungsten illuminant, so D65 and D50 (or illuminants A and D65 as DNG does) must come from CIE tables; check that the CIE data we bring in is freely usable.

### B. camspec / Jiang et al. (CC BY-NC-SA 4.0)

- Paper: Jiang, Liu, Gu, Susstrunk, "What is the Space of Spectral Sensitivity Functions for Digital Color Cameras?", WACV 2013. Dataset: <https://zenodo.org/records/3245883>, listed as CC BY-NC-SA 4.0. The authors' page <http://www.gujinwei.org/research/camspec/db.html> says the same and credits copyright to the Rochester Institute of Technology. Method: monochromator, integrating sphere and PR655 spectrometer. This is the only directly measured Canon set found.
- The Canon list comes from the pixls.us camspec thread (<https://discuss.pixls.us/t/camera-spectral-sensitivity-data-camspec/20354>); the Zenodo and authors' pages did not show model names in the text I could read.
- Why reject: NonCommercial excludes commercial users of this library, and ShareAlike would pull derived data under CC BY-NC-SA. Whether a few derived matrix numbers count as an adaptation is a legal question I cannot settle. Possible use: a private, unshipped cross-check (ask the owner whether even that is acceptable).

### C. Adobe DNG Converter ColorMatrix values

The ticket asks whether these are facts or restricted.

- SDK: the DNG SDK licence (<https://www.adobe.com/support/downloads/dng/dng_sdk_eula_mac.html>) grants broad use of the SDK software; it does not mention DNG Converter, profiles or matrices. The DNG specification has separate terms and a patent grant for compliant implementations, with a required notice "This product includes DNG technology under license by Adobe." That covers reading DNG, not Adobe's calibration data.
- DNG Converter EULA: I could not find its text. Searches returned only the generic Adobe EULA and the SDK licence. **Unresolved.** The terms ship in the installer.
- Facts argument: a camera's colour matrix describes a physical device, which suggests no copyright in individual numbers. Against that, Adobe tunes and compiles them, and compilation or database rights and EULA contract terms are separate from copyright in a single number. I found no authoritative answer either way.
- raw.pixls.us (CC0 samples) rejects "DNG files created with Adobe DNG Converter" (<https://raw.pixls.us/>), so even the open sample project avoids republishing converter output.
- Verdict: do not ship, and do not use as a build input, until someone reads the DNG Converter licence and the answer is explicit.

### D. Predicted sensitivities from DNG matrices

- Paper: Solomatov and Akkaynak, ICCP 2023 (<https://arxiv.org/html/2304.11549v2>, CC BY 4.0). It extracts ColorMatrix tags from "publicly available RAW samples processed with the Adobe DNG Converter" for about 1,013 cameras, then estimates sensitivities. It reports a median error of about 8%, and for the 5D Mark II errors of 6.2% and 17.2% against two ground truths.
- Code and data repo <https://github.com/COLOR-Lab-Eilat/Spectral-sensitivity-estimation>: the GitHub API reports no licence and the root listing shows no LICENSE file. Without a licence, default copyright applies. I did not read the repo's code or data.
- Verdict: unusable for shipping, and it depends on C.

### E. Canon MakerNote

- ExifTool's Canon tag documentation (<https://exiftool.org/TagNames/Canon.html>) lists `ColorData1` to `ColorData12` per model family. They hold `WB_RGGBLevels` and `ColorTemp` per preset, black levels (`PerChannelBlackLevel`, `AverageBlackLevel`), `RawMeasuredRGGB`, and `ColorCalib` or `ColorCoefs`.
- `ColorCalib` is documented as `int16s[4]`: "the order of the coefficients is A, B, C, Temperature". Three coefficients plus a colour temperature reads as a white-balance curve, not a 3x3 matrix. The page does not say so outright, and ExifTool extracts these only with its Unknown option, so treat "not a matrix" as likely, not confirmed.
- Useful for other slices (as-shot WB, black levels). `Cr2Metadata` can truthfully report "no matrix in file". Only the documentation page was read, not ExifTool code.

### F. Own measurement

Shooting a ColorChecker under known light gives ground truth with a licence we own, but only for bodies we have. Best used to validate source A's derived matrices on one or two bodies.

## Provenance risk in source A

Every Canon file in `rawtoaces-data` says `document_creator: wetadigital` and `measurement_equipment: "lightsaber"`, created in November 2025. "Lightsaber" does not appear in the Solomatov and Akkaynak paper, and I could not establish what it is. The files carry no description of method. If the Canon curves were estimated from DNG Converter ColorMatrix values (the approach of source D), they would carry source C's open question even though the repo says Apache-2.0, because a licensor cannot grant rights it does not hold. Ask the rawtoaces-data maintainers how the Canon curves were produced.

## Recommended source and fallback

**Recommended:** source A, computed offline by our own tool, subject to the provenance answer. The checked-in table stores our computed numbers with a note naming the inputs and their Apache-2.0 licence, and NOTICE credits rawtoaces-data.

**Fallback for models without data**, in order:
1. Same sensor family: borrow from a sibling body that has data, only where documentation shows a shared sensor generation. Flag as "borrowed" in `Cr2Metadata`.
2. Canon mean matrix: average of the computed matrices across all Canon bodies in source A. Flag as "generic".
3. Last resort: a fixed generic matrix (for instance, sRGB-like primaries), flagged as "generic". This matches the map's rule that unknown cameras fall back and are flagged, never rejected.

## New questions that may become tickets

- What is the real provenance of the Canon curves in `rawtoaces-data`? (Ask the maintainers; decides whether A is clean.)
- What do Adobe's DNG Converter terms say about its output colour data? (Someone with the installer reads the EULA.) Decides whether the best-coverage source is ever usable.
- Which sensor families can borrow matrices from each other, using documentation only?
- Is a mean-Canon matrix visually acceptable for unknown models, and which validation images do we use?
- Which bodies do we own for ColorChecker validation?
- Are PowerShot CR2 files in scope?

## Sources

- <https://github.com/AcademySoftwareFoundation/rawtoaces-data> and <https://github.com/AcademySoftwareFoundation/rawtoaces> (Apache-2.0)
- <https://zenodo.org/records/3245883> and <http://www.gujinwei.org/research/camspec/db.html> (CC BY-NC-SA 4.0)
- <https://discuss.pixls.us/t/camera-spectral-sensitivity-data-camspec/20354> (Canon model list)
- <https://arxiv.org/html/2304.11549v2> and <https://github.com/COLOR-Lab-Eilat/Spectral-sensitivity-estimation> (no licence)
- <https://www.adobe.com/support/downloads/dng/dng_sdk_eula_mac.html> (DNG SDK licence)
- <https://exiftool.org/TagNames/Canon.html> (Canon MakerNote tables)
- <https://raw.pixls.us/> (CC0 samples; rejects DNG Converter output)
