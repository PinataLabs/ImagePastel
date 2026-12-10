# Demosaicing algorithms for the CR2 decoder

Research for [#386](https://github.com/PinataLabs/ImagePastel/issues/386), part of the CR2 wayfinder map [#381](https://github.com/PinataLabs/ImagePastel/issues/381). Researched 2026-12-10.

Method: published papers, patent databases (Google Patents legal-status pages) and benchmark papers only. No source code from LibRaw, rawspeed, dcraw, RawTherapee, darktable or SixLabors/ImageSharp was read. "Usable under ADR 0005" means the algorithm can be written from a public document (paper or patent text) without reading copyleft code (see [ADR 0005](https://github.com/PinataLabs/ImagePastel/pull/380)).

Patent statuses are from Google Patents, which itself says its status field "is an assumption, not a legal conclusion". This is research, not legal advice. Adjusted expiry dates include term adjustments and can be wrong.

## Summary table

| Algorithm | Source | Patent status | Quality (published numbers) | Complexity / memory | SIMD / parallel | Usable under ADR 0005? |
|---|---|---|---|---|---|---|
| Bilinear | Textbook | None | Worst of the set. 28.80 dB mean over 80 images (Kodak, McMaster, BSD100, Urban100) in one 2026 preprint | 3x3, trivial | Excellent | Yes |
| Hamilton-Adams (gradient-directed green, colour-difference R/B) | US 5,629,734 (Kodak, filed 1995-03-17) | Expired | Sharper than MHC in Getreuer's examples; mixed per image | 5x5, one pass, few line buffers | Good, but per-pixel direction branch needs masks | Yes: the patent text is the public document |
| Malvar-He-Cutler (MHC) | [Malvar, He, Cutler, ICASSP 2004](https://ieeexplore.ieee.org/document/1326587); [Getreuer, IPOL 2011](https://www.ipol.im/pub/art/2011/g_mhcd/article.pdf) | US 7,502,505 B2 (Microsoft), filed 2004-03-15, adjusted expiry 2027-01-25, listed Active. Continuations US 7,643,676 B2 (listed expired) and US 8,165,389 B2 (lapsed for fees, adjusted expiry 2026-12-01) | 30.07 dB vs bilinear 28.80 dB, 80 images (2026 preprint). About 1 to 2 dB below the best edge-aware methods | Eight fixed 5x5 integer filters, divide by shift. No branches | Excellent: fixed taps, trivially vectorised | Yes, but ship only after the patent expires (see below) |
| PPG (Patterned Pixel Grouping) | Chuan-kai Lin, Portland State, 2004. Web write-up, no peer-reviewed paper found | None found | Fewer colour artefacts than VNG (Wikipedia, citing Lin). No PSNR table found | Cheap, 3 passes | Moderate | Unclear: only a web page by the author was found and I could not retrieve it. Treat as undocumented |
| VNG (Variable Number of Gradients) | [Chang, Cheung, Pan, SPIE 3650, 1999](https://doi.org/10.1117/12.342861) | US 6,421,084 (Compaq/HP), expired 2018-03-02 | Beaten by DLMMSE in Zhang-Wu's tables; prone to colour artefacts | 8 gradients over 5x5 per pixel, branchy | Poor (data-dependent branching) | Yes |
| AHD | [Hirakawa, Parks, IEEE TIP 14(3), 2005](https://doi.org/10.1109/TIP.2004.838691) | No Hirakawa/Parks patent found. Risk: US 8,340,407 B2 (Cisco), filed 2009-01-14, listed Active to 2031, claims choose between two interpolation arrays by a per-pixel homogeneity array | Kodak avg 39.36 dB, IMAX 32.72 dB (Li, Gunturk, Zhang survey). Below DLMMSE by 2.5 and 0.95 dB | Two full interpolations, CIELab conversion, homogeneity maps. Heavy, large memory | Medium: regular but heavy | Paper is public. Patent risk from US 8,340,407 needs a legal read |
| DLMMSE | [Zhang, Wu, IEEE TIP 14(12), 2005](https://doi.org/10.1109/TIP.2005.857260) | None found in this search (not exhaustive) | Kodak avg 41.89 dB, IMAX 33.67 dB (survey): top group on both sets | Non-iterative. Per pixel: 2 directional LMMSE estimates, Gaussian smoothing, fusion. Needs full-size H/V green planes | Good: separable filters and per-pixel arithmetic, no iteration | Yes |
| DCB | Jacek Gozdz | None found | Not benchmarked in any primary source found | Iterative refinement | Moderate | No known paper. Documented only in copyleft code, so unusable |
| AMaZE | Emil Martinec (forum post) | None found | Retains fine detail, slow (per RawTherapee manual) | Heavy | Moderate | No known paper. Unusable |
| RCD | Luis Sanz Rodriguez (forum posts) | None found | Close to PPG, better artefacts (per darktable manual) | Cheap | Good | No known paper. Unusable |

DCB, AMaZE and RCD: I found no paper for any of them. Their only documentation is forum posts, user manuals and the copyleft implementations. Under ADR 0005 they are unusable.

## Evidence and caveats

### Quality numbers

- Li, Gunturk and Zhang, ["Image Demosaicing: A Systematic Survey"](https://www4.comp.polyu.edu.hk/~cslzhang/paper/conf/demosaicing_survey.pdf), Tables 1 and 3. Kodak PhotoCD average PSNR: AP 40.92, AHD 39.36, DFPD 40.81, VCD 41.78, DLMMSE 41.89 dB. Cropped IMAX average: AHD 32.72, DFPD 33.37, VCD 33.48, DLMMSE 33.67 dB. I read these from a text extraction of the PDF, so check the "Avg" row against the original before quoting them elsewhere. The survey did not benchmark bilinear, MHC, PPG, VNG, DCB, AMaZE or RCD.
- Zhang and Wu (2005) report DLMMSE beating Hamilton-Adams and VNG (their ref [7], Chang et al.) by about 4 dB or more in the green channel on their image subset.
- Bilinear 28.80 dB and Malvar 30.07 dB come from an [arXiv preprint (2611.20854)](https://arxiv.org/abs/2611.20854), 80 images from four datasets. It is a recent preprint and I did not check its implementations. Treat the absolute numbers as indicative only.
- Getreuer's IPOL article shows one example where MHC (29.66 dB) beats Hamilton-Adams (29.17 dB) and one where it loses (31.15 vs 31.62 dB). MHC is a linear 5x5 method, derived as bilinear plus Laplacian cross-channel corrections, with gains rounded to dyadic rationals (1/2, 5/8, 3/4) so it runs in integer arithmetic with shifts.
- No single published table compares all of the listed methods on Kodak and McMaster. Building one is a follow-up (see below).

### Patents

- MHC: US 7,502,505 B2 lists Active with an adjusted expiry of 2027-01-25, about six weeks after this research. The IPOL article states its software "includes the implementations of algorithms potentially linkable to patents". Do not ship MHC before the expiry is confirmed. Continuation US 8,165,389 B2 covers adaptive interpolation with artefact reduction and is listed as lapsed for non-payment.
- Hamilton-Adams: US 5,629,734 (Kodak), filed 1995, listed Expired.
- VNG: US 6,421,084 listed Expired, 2018-03-02.
- AHD: I found no patent by Hirakawa or Parks. US 8,340,407 B2 (Cisco, from Pure Digital) has fees paid through year 12 and adjusted expiry 2031-10-28. Its independent claims generate two interpolation arrays, build a homogeneity array for each, and output the RGB from the array with higher homogeneity. That is the AHD selection step. The AHD paper (2003/2005) predates the 2009 filing, so the claims may be invalid over it, but that is a legal question. Avoid AHD unless counsel clears it.
- DLMMSE: a keyword search found no patent. An inventor-name search (Zhang, Wu) was not done. Read this as "none found", not "none exist".
- PPG, DCB, AMaZE, RCD: no patents found, but no primary sources exist either.

## Recommendation

- **Default: DLMMSE (Zhang-Wu 2005).** Best published quality of the usable set, a real paper, non-iterative, and its inner loops are separable filters and per-pixel arithmetic that vectorise well. Cost: two full-size directional green planes in memory. Acceptable for a correctness-first decoder. Before adopting it, do an inventor-name patent search (Zhang, Wu) and a search for any patent claiming directional LMMSE demosaicing.
- **Optional fast mode: MHC, enabled only after US 7,502,505 expires (2027-01-25 adjusted; verify).** Fixed integer 5x5 filters, no branches, best SIMD fit. Until then use Hamilton-Adams (expired patent, public text) as the fast mode.
- **Avoid:** AHD (Cisco patent risk and heavy), DCB, AMaZE, RCD (no paper, copyleft-only documentation), PPG (no retrievable primary source).

## Newly surfaced questions

- Build or find a single Kodak and McMaster benchmark for bilinear, HA, MHC, VNG, DLMMSE (a test-time harness, possibly using the copyleft reference tools only as oracles) so the default is chosen on measured numbers.
- Confirm the MHC patent expiry date and any related Microsoft patents with a proper patent search.
- Do an inventor-based patent search for DLMMSE (Zhang, Wu), and evaluate Menon et al. DDFAPD (a published, strong alternative not examined here).
- Border and CFA-phase handling for 5x5 or larger filters on Canon crops, including masked borders: how does the mosaic's active-area origin affect the Bayer phase?
