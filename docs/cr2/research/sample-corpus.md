# CR2 sample corpus: sources, licences, minimal set, LFS fit

Research for [#384](https://github.com/PinataLabs/ImagePastel/issues/384), part of the [CR2 wayfinder map #381](https://github.com/PinataLabs/ImagePastel/issues/381). Date of research: 2026-12-10.

No LibRaw, rawspeed, dcraw or SixLabors/ImageSharp source was read. Only catalogue metadata (licence, size, sha256, camera) and documentation were used. No sample was downloaded.

## Answer in brief

- **Use raw.pixls.us.** It is the only open, per-file-licensed CR2 corpus found. 142 Canon `.CR2` entries are listed. Most are CC0 (public domain). About 30 Canon rows are imports from rawsamples.ch under CC BY-NC-SA 4.0 and must not enter the repo or be fetched by CI.
- **Wikimedia Commons cannot help.** Its upload allow-list has no raw formats (see Sources).
- **Camera-review galleries** (Imaging Resource, DPReview and similar) state no open licence in anything checked. They are not licence-clean and are not proposed.
- **Minimal set:** 6 CC0 files, 53.2 MiB, committed under LFS (covers each generation from the 20D to DIGIC III, both slice-less and sliced layouts, 12 and 14 bit, mRAW and sRAW). 11 more CC0 files, 245.3 MiB, fetched by sha256 from raw.pixls.us into a gitignored cache (DIGIC 4 to 7, DPR, odd cases).
- **LFS fit:** the repo holds about 390 MiB of LFS today (3.8% of the 10 GiB free storage). Storage is no problem even if all 17 files were committed. Bandwidth is the limit: committing everything would make every cache-missed full pull about 690 MiB. The commit-small, fetch-large split keeps that near 445 MiB.

## 1. Sources and licences

| Source | Licence | Usable? | Notes |
|---|---|---|---|
| [raw.pixls.us](https://raw.pixls.us/) (rawspeed sample repository) | Per file. Uploaders must own the file and release it under CC0 | Yes, for the CC0 Canon CR2 entries | Catalogue JSON lists make, model, mode, licence, date, sha256 and size per file. The unmodified-from-card rule is in the site's upload terms. |
| raw.pixls.us rows imported from rawsamples.ch | CC BY-NC-SA 4.0 (about 30 Canon rows, 1D Mark II, 1Ds Mark II and III, 1D X, Rebel XS, G10, S90, SX1 IS) | No | NonCommercial and ShareAlike clash with a library that consumers ship commercially. The site has a filter (`?noncc0`) that lists them. |
| Wikimedia Commons | n/a | No | The allow-list of file extensions has no `cr2`, `dng` or other raw type. |
| Camera-review galleries (Imaging Resource, DPReview) | No open licence seen | No | Not proposed. The Clévy notes cite an Imaging Resource 5D Mark IV sample, but that is documentation, not a licence. |

CHDK-generated CR2 files exist on raw.pixls.us (PowerShot A480, SX150IS; CC0). They come from firmware-assisted dumps, not the camera's own pipeline. Treat them as an optional robustness case, not as conformance data.

## 2. Variants the corpus must cover

From Laurent Clévy's CR2 notes (primary public documentation; the sRAW section quotes a dcraw snippet, which was not used):

- **IFD 3 holds the lossless JPEG (SOF3).** The `0xC640` tag gives vertical slices: N-1, first width, last width. It is absent on the 20D and the 5D (one slice) and present from the 350D (several slices). Examples from the notes: 450D `[2,1440,1432]`, 40D `[1,1952,1972]`, 5D Mark IV and its DPR image `[1,3440,3440]`.
- **Bit depth:** 12-bit bodies (20D, 30D, 350D, 400D, 1D Mark II, 1000D, G9) and 14-bit bodies (40D, 450D, 50D, 5D Mark II and later).
- **sRAW and mRAW** use 3-component lossless JPEG at 15 bits. sRAW (sraw2) is 4:2:2 (h=2, v=1). mRAW (sraw1) is 4:2:0 (h=2, v=2) from the 50D and 5D Mark II on. The 1D Mark III, 1Ds Mark III and 40D have the quarter-size sRAW only.
- **Dual Pixel RAW** (5D Mark IV): an extra IFD 4 with the same structure as IFD 3 plus tag `0xC6DD`.
- **Not in CR2:** CRAW and the 1.6x-crop modes in the catalogue belong to CR3 bodies (EOS R series). They are out of scope.

## 3. Proposed minimal set

Sizes are the catalogue's sizes (shown as "MB"; they match the 1024-based directory index, so read as MiB). IDs are raw.pixls.us `getfile.php` ids. All are CC0.

### Tier 1: commit under LFS (53.2 MiB)

| File | Id | MiB | Covers |
|---|---|---|---|
| EOS 20D RAW | 1018 | 7.14 | DIGIC II, 12-bit, no `0xC640` (single slice) |
| EOS Digital Rebel XT (350D) RAW | 1230 | 7.11 | 12-bit, multi-slice |
| EOS 1000D RAW | 1616 | 10.48 | DIGIC III, 12-bit |
| EOS 40D RAW | 2101 | 10.43 | 14-bit, two slices |
| EOS 40D sRAW2 | 2102 | 5.54 | 4:2:2 sRAW, smallest YCbCr file |
| EOS 50D mRAW (sRAW1) | 1793 | 12.52 | 4:2:0 mRAW |

### Tier 2: fetch by sha256 (245.3 MiB, opt-in `CR2_CORPUS=1`, cached in CI)

| File | Id | MiB | Covers |
|---|---|---|---|
| EOS 450D RAW | 1353 | 16.77 | 14-bit, three slices |
| EOS 50D RAW | 1792 | 20.93 | DIGIC 4 RAW, pairs with the committed mRAW |
| EOS 50D sRAW2 | 1794 | 9.26 | 4:2:2 on a DIGIC 4 body |
| EOS-1D Mark III RAW | 2037 | 13.65 | Pro body, 1D layout |
| EOS 5D Mark III RAW | 771 | 24.76 | DIGIC 5, wider slices |
| EOS 5D Mark III sRAW | 773 | 11.77 | sRAW on DIGIC 5 |
| EOS 7D Mark II RAW | 1064 | 21.06 | DIGIC 6 (dual) |
| EOS 800D RAW | 1599 | 25.56 | DIGIC 7 |
| EOS 5D Mark IV RAW, no DPR | 983 | 32.33 | DIGIC 6+, 30 MP |
| EOS 5D Mark IV RAW with DPR | 980 | 59.07 | IFD 4 (second image) must be skipped or exposed |
| PowerShot G12 RAW | 1767 | 10.17 | Compact, 4:3, 12-bit |

Hashes, names and licences are in the catalogue at `https://raw.pixls.us/json/getrepository.php?set=all`. The harness should pin the sha256 for every row (the manifest, not this note, is the source of truth). Tier 2 download URL pattern: `https://raw.pixls.us/getfile.php/<id>/nice/<name>`.

Gaps, to be closed when a slice needs them: a 5D Mark III 3-slice sRAW check, the multiple-exposure 5D Mark IV file (id 986, 40.89 MiB), 6D Mark II mRAW (id 1624, 27.63 MiB), and an odd-ratio body. Per-model slice and black-level facts should be read off each file's headers when the harness is built, not assumed from this note.

## 4. Quota fit

Quota (GitHub docs, Git LFS billing): **10 GiB storage and 10 GiB bandwidth per month, for Free and for Free organizations**. Forks and Actions downloads count against the owner's bandwidth. PinataLabs is on the free plan. With the budget at $0, going over blocks LFS for the rest of the month; with no payment method, over-quota storage means pointer-only clones and no new pushes. This plan never relies on overage.

Current use (`git lfs ls-files -s` at `main`, 2025 files): about 409 MB decimal, which is about 390 MiB. Old objects that are no longer in HEAD still count toward storage, and that history was not measured here. The `Settings > Billing` page is the check.

| Plan | LFS in HEAD | Storage used | Full-pull bandwidth |
|---|---|---|---|
| Today | 390 MiB | 3.8% | 390 MiB |
| Commit Tier 1 only | 443 MiB | 4.3% | 443 MiB |
| Commit all 17 files | 689 MiB | 6.7% | 689 MiB |

Storage is not the constraint. Bandwidth is: at 689 MiB a cache-missed pull, a new contributor clone, or a fork sync, ten GiB lasts about 14 such pulls a month. The CI workflow already guards this with an LFS cache and a path-filtered `git lfs pull`; Tier 1 files must go through the same filter so the CR2 job pulls only `tests/Images/Input/Cr2/**`.

## 5. Commit-versus-fetch proposal

Follow the JXL precedent (`docs/jxl/spec.md`, "Test data": inputs under LFS, large references fetched by sha256 into a gitignored cache).

1. Add `*.cr2 filter=lfs diff=lfs merge=lfs -text` to `.gitattributes`.
2. Commit Tier 1 under `tests/Images/Input/Cr2/`, with a README that names each file, its raw.pixls.us id, licence (CC0) and sha256, plus a notices entry.
3. Keep Tier 2 as a manifest (id, name, sha256, MiB). A test fixture downloads missing files into a gitignored cache and verifies the sha256 before use. It skips when `CR2_CORPUS` is unset, as JXL's `JXL_CONFORMANCE` does.
4. In CI, run Tier 2 in one opt-in job with `actions/cache` keyed on the manifest hash. Cache restores do not use LFS bandwidth. They do use the shared 10 GB Actions cache quota (the repo already keeps NuGet and LFS caches there), so the Tier 2 cache (245 MiB) fits but should be saved from `main` only, as the existing workflow does.
5. Risk: raw.pixls.us is a volunteer host. The sha256 pins make a bad or changed file fail loudly. If the host disappears, Tier 2 tests skip and Tier 1 still runs. The site also publishes full mirrors over Git LFS and git-annex (named on its front page), which could seed a one-off copy.

## 6. Newly surfaced questions

- Should Tier 2 be mandatory on `main` CI (higher confidence) or only on a scheduled job (lower cache pressure)?
- Does the repo want a checked-in expected-output policy for developed images (reference PNGs from a reference tool, per file) and where do those live in LFS? Each reference PNG adds to Tier 1 weight.
- The file facts here (slice layouts of 7D Mark II, 800D, 5D Mark IV) come from the catalogue and general notes, not from header dumps. A header-dump pass would confirm slice and component values for every proposed file before the harness pins them.

## Sources

- raw.pixls.us front page, upload terms and licence filters: https://raw.pixls.us/
- raw.pixls.us catalogue JSON (licence, sha256, size per file): https://raw.pixls.us/json/getrepository.php?set=all
- raw.pixls.us directory index, with byte-rounded sizes: https://raw.pixls.us/data/Canon/
- GitHub Git LFS billing (10 GiB / 10 GiB, forks, Actions, $0 budget behaviour): https://docs.github.com/en/billing/concepts/product-billing/git-lfs
- Wikimedia Commons allowed file extensions (API): https://commons.wikimedia.org/w/api.php?action=query&meta=siteinfo&siprop=fileextensions&format=json
- Laurent Clévy, Canon CR2 file format notes (read through the Internet Archive copy of https://lclevy.free.fr/cr2/)
- Repo: `.gitattributes`, `.github/workflows/ci.yml` (LFS cache and path-filtered pull), `docs/jxl/spec.md` (test-data decision)
