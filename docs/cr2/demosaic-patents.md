# Patent check for CR2 demosaicing: DLMMSE, MHC, AHD

Ticket: [#400](https://github.com/PinataLabs/ImagePastel/issues/400), part of map [#381](https://github.com/PinataLabs/ImagePastel/issues/381). Survey it builds on: [#386](https://github.com/PinataLabs/ImagePastel/issues/386). Date of check: 2026-12-10.

**This is not legal advice.** It is a desk check of public patent records. Status and expiry dates come from Google Patents, which labels them "assumptions, not legal conclusions". No source code from LibRaw, rawspeed, dcraw, RawTherapee, darktable or SixLabors/ImageSharp was read. Only patent records and paper metadata were used.

## Answers

| Question | Answer | Confidence |
|---|---|---|
| 1. Any patent on DLMMSE (Zhang, Wu; IEEE TIP 2005)? | None found. | Medium. The search used names and keywords through a web search engine and Google Patents record pages. The Google Patents and USPTO inventor-search interfaces could not be driven with the tools available, so it is not an exhaustive inventor search. |
| 2. US 7,502,505 (Malvar-He-Cutler): status, expiry, live continuations | Still in force today. Adjusted expiry **2027-01-25**, about 6.5 weeks after this check. Both related US filings have expired. | High on the date (single source, but the arithmetic is plausible: see below). Medium-high that nothing else live reads on MHC. |
| 3. Does Cisco US 8,340,407 read on AHD? | **No**, for AHD as published. The claims require homogeneity neighbourhoods that use the same pixel locations as the interpolation regions. AHD uses a fixed circular neighbourhood. | Medium-high. The independent claims were read only as a summary, not as verbatim text. |

## 1. DLMMSE

Paper: Lei Zhang and Xiaolin Wu, "Color demosaicking via directional linear minimum mean square-error estimation", IEEE Trans. Image Processing 14(12), 2005, pp. 2167-2178. The authors are at McMaster University (Wu) and Hong Kong Polytechnic University (Zhang).

- Searches combining both names with "patent", "demosaicing", "demosaicking" and "color filter array" returned only papers, the IPOL reproduction (2011), and the authors' later papers (for example the 2011 J. Electronic Imaging paper with Buades and Li). No patent record by either author on this topic appeared.
- "Lei Zhang" is a very common name. A hit would have needed an affiliation check, but no hit came up to check.
- Not done: a direct Google Patents or USPTO inventor query for `inventor:"Xiaolin Wu"` plus `demosaic*`. The Google Patents search page returns no content to the fetch tool. **Follow-up for a human**: run that query, and the same for `inventor:"Lei Zhang"` with assignee Hong Kong Polytechnic University, before shipping.
- Residual risk is a patent by an unrelated party on "directional LMMSE green interpolation" in general, or on a sub-step. None surfaced.

Conclusion: no patent found. Keep DLMMSE as the default.

## 2. Malvar-He-Cutler (MHC)

Source: [Google Patents US7502505B2](https://patents.google.com/patent/US7502505B2/en).

| Item | Value |
|---|---|
| Title | High-quality gradient-corrected linear interpolation for demosaicing of color images |
| Inventors | Henrique S. Malvar, Li-wei He, Ross Cutler |
| Assignee | Microsoft Corp; now Microsoft Technology Licensing LLC (assigned 2014-12-09) |
| Application | US 10/801,450, filed and priority 2004-03-15 |
| Granted | 2009-03-10 |
| Status | Active |
| Adjusted expiry | **2027-01-25** |

Reading of the dates: the plain 20-year term from filing would end 2024-03-15. The 2027-01-25 date therefore implies about 1,046 days of patent term adjustment, which is plausible for a patent that took five years to grant. Google lists no maintenance-fee events for it, so the 12-year fee (due around 2021) cannot be confirmed from that page. If it was never paid, the patent lapsed earlier, which only helps. Either way the latest date is 2027-01-25.

Related US filings, both from the same 2004-03-15 priority:

| Patent | Title | Relation | Status | Adjusted expiry |
|---|---|---|---|---|
| [US7643676B2](https://patents.google.com/patent/US7643676B2/en) | System and method for adaptive interpolation of images from patterned sensors (Malvar) | Continuation-in-part of US 10/801,450 | Expired | 2026-06-23 |
| [US8165389B2](https://patents.google.com/patent/US8165389B2/en) | Adaptive interpolation with artifact reduction of images (Malvar) | Continuation-in-part of US 11/046,324 | Expired (fee related) | 2026-12-01 |

Foreign family members of US7502505 (EP1577833A1, KR101143147B1, JP4520886B2, CN100571402C) were listed on the Google page. Their status was not shown and was not checked. They do not affect a US-law decision, but a non-US distribution could care. Treat as unchecked.

Both CIPs are adaptive-selection variants (horizontal, vertical or non-directional filter chosen by gradient), not plain MHC. They are expired, so they do not matter for the decision.

Conclusion: MHC may ship from **2027-01-26**, the day after adjusted expiry. Until then it is still covered. Re-check the status on or after that date, because Google's date is an estimate.

## 3. AHD and Cisco US 8,340,407

Source: [Google Patents US8340407B2](https://patents.google.com/patent/US8340407B2/en).

| Item | Value |
|---|---|
| Title | System and method for image demosaicing |
| Inventor | Mark Kalman |
| Assignee | Cisco Technology Inc (via Pure Digital Technologies, assigned 2010-02-09) |
| Application | US 12/353,539, filed and priority 2009-01-14 |
| Granted | 2012-12-25 |
| Status | Active; maintenance fees paid at 4, 8 and 12 years (2016-06-27, 2020-06-25, 2024-06-14) |
| Adjusted expiry | 2031-10-28 |

Independent claims (1 method, 16 medium, 31 system) each require, in summary:

1. Generate a first and a second interpolation array from different interpolation regions.
2. Generate first and second homogeneity arrays **whose neighbourhoods use the same pixel locations as those interpolation regions**.
3. Where the first homogeneity value at a pixel exceeds the second, output that pixel's RGB from the first interpolation array.

The description defines a homogeneity value as the number of pixels in a homogeneity neighbourhood whose values are within a threshold of the centre pixel. It says the invention uses five directional regions (horizontal, vertical, two diagonals, bilinear). It explicitly contrasts prior art that used linear interpolation regions with **circular** homogeneity neighbourhoods. It says that mismatch causes "homogeneity noise" and that matching the neighbourhood to the interpolation region is the fix.

AHD as published (Hirakawa and Parks, IEEE TIP 14(3), 2005): two candidate images (horizontal and vertical interpolation), a homogeneity map in CIELab space counted over a fixed neighbourhood around each pixel, and a per-pixel choice of the candidate with the larger count. That is the prior-art pattern the Cisco description distinguishes. The Cisco description text read did not mention Hirakawa. The Google page cites Hirakawa et al. as a non-patent reference.

Answer: **No, AHD as published does not read on the claims**, because the neighbourhood is not tied to the interpolation region's pixel locations. Why medium-high and not high:

- The claims were read only as a short summary, not verbatim. A claim-construction question (does a square or circular neighbourhood "use the same pixel locations" in some sense?) needs the exact wording and the prosecution history.
- An AHD implementation that departs from the paper, for example by restricting the neighbourhood to the direction of interpolation, could move toward the claims. If AHD is ever adopted, follow the paper's neighbourhood and do not add direction-matched neighbourhoods.
- AHD is not in the current plan (default is DLMMSE), so this has no effect on the decisions unless AHD is added.

Other check: no patent by Hirakawa or Parks on AHD was found (searches by name, with assignee guesses). This is not an exhaustive inventor search.

Incidental: [US7088392B2](https://patents.google.com/patent/US7088392B2/en) (Agilent, direction voting) is expired (adjusted 2023-08-21). Hamilton-Adams US 5,629,734 expiry was established in the #386 survey and was not re-checked here.

## Effect on the current decisions

- **Default = DLMMSE**: unchanged. No patent found. Run the inventor query named in section 1 once before release.
- **Fast = MHC after expiry, else Hamilton-Adams**: unchanged. Expiry is 2027-01-25, so the "else" branch only applies to a release before that date. Re-verify status after 2027-01-25.
- AHD: patent risk is low as published, but it is not needed.

## Sources

- Google Patents: US7502505B2, US7643676B2, US8165389B2, US8340407B2, US7088392B2 (links above). Fetched 2026-12-10.
- Zhang and Wu 2005 and the IPOL 2011 reproduction, found via [PolyU](https://www.comp.polyu.edu.hk/~cslzhang/paper/LMMSEdemosaicing.pdf) and [IPOL](https://www.ipol.im/pub/art/2011/g_zwld/article.pdf), used for authorship and affiliation only.
- Hirakawa and Parks, IEEE TIP 14(3), 2005, pp. 360-369: citation only. The paper was not read for this ticket. The AHD description above relies on the survey in #386 and on the Cisco description's account of prior art.
