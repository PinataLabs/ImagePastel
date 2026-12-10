#### JPEG 2000 conformance files

`Jpeg2000ConformanceTests` decodes the JPEG 2000 conformance set of ITU-T T.803 | ISO/IEC 15444-4, as [uclouvain/openjpeg-data](https://github.com/uclouvain/openjpeg-data) ships it under `input/conformance` and `baseline/conformance`.

The files are **not committed**. Their `COPYRIGHT` notice grants use only for products that claim conformance to JPEG 2000, or that test conformance to it. It also requires the notice to travel with every copy. The tests download each file from the commit that `source.json` pins, check it against its sha256, and cache it in the gitignored `tests/Images/External/Jpeg2000/.cache/<sha256>/`. The `COPYRIGHT` file is cached with the files.

The tests skip when a file is not in the cache. Set `JPEG2000_CONFORMANCE=1` to download missing files and to fail instead of skipping. The `jpeg2000-conformance` CI job does this.

#### Pinning

`pin.py` writes `source.json`. It lists the openjpeg-data tree at a commit, downloads each file that the tests or the fuzzing corpus use, and records its sha256:

```sh
python -I pin.py <openjpeg-data commit>
```

Without an argument, it pins the files again at the commit in `source.json`.

#### What the tests compare

- **Class 1** (T.803 Tables C.6 and C.7): every component that has a reference, at full resolution, except `p0_08` at one discarded level.
- **Class 0** (Tables C.1 and C.4): the first codestream component at the resolution the table names. T.803 B.2.3 converts the decoder's output first. A forward RCT or ICT undoes the inverse one, the samples are clipped, shifted to the reference's bit depth, and cropped to its size.
- **JP2** (Table G.1): `file1.jp2` to `file9.jp2` through `Image.Load`, converted to sRGB, against the TIFF references.

The peak and MSE limits are from OpenJPEG's `tests/conformance/CMakeLists.txt`, checked against T.803 (02/2024). The test file's comment names the one place where they differ.
