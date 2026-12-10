"""Regenerates the JPEG 2000 fixtures in this folder with the OpenJPEG command-line tools.

Usage: python -I generate.py <folder with opj_compress and opj_decompress>

Each case encodes a synthetic source with opj_compress, then decodes it with opj_decompress to one PGX
file per component under reference/. The PGX files hold the raw components: after the inverse wavelet and
component transforms, before any colour conversion. That is what Jpeg2000RawDecoder returns, so the tests
compare against them directly. manifest.json lists every case with its source, options and tolerance.
"""

import json
import os
import pathlib
import shutil
import subprocess
import sys

import numpy as np

HERE = pathlib.Path(__file__).resolve().parent
WIDTH, HEIGHT = 61, 47


def source_planes(components, bit_depth, signed, seed):
    rng = np.random.default_rng(seed)
    y, x = np.mgrid[0:HEIGHT, 0:WIDTH].astype(np.float64)
    top = (1 << bit_depth) - 1
    planes = []
    for c in range(components):
        v = (x / WIDTH * 0.6 + y / HEIGHT * 0.3) + 0.15 * np.sin((x + 3 * c) / 3.0) * np.cos(y / 5.0)
        v[(x // 8 + y // 8) % 2 == 0] += 0.1 * (c + 1)
        v = np.clip(v, 0, 1) * top + rng.normal(0, top * 0.02, v.shape)
        v[10:20, 30 + c:45] = top if c % 2 == 0 else 0
        v = np.clip(np.rint(v), 0, top).astype(np.int64)
        if signed:
            v -= 1 << (bit_depth - 1)
        planes.append(v)
    return planes


def write_raw(path, planes, bit_depth, signed, subsampling):
    dtype = (np.int8 if signed else np.uint8) if bit_depth <= 8 else (">i2" if signed else ">u2")
    with open(path, "wb") as f:
        for plane, (dx, dy) in zip(planes, subsampling):
            f.write(plane[::dy, ::dx].astype(dtype).tobytes())


def write_pnm(path, planes, bit_depth):
    data = np.stack(planes, axis=-1).astype(np.uint8 if bit_depth <= 8 else ">u2")
    magic = b"P5" if len(planes) == 1 else b"P6"
    with open(path, "wb") as f:
        f.write(magic + b"\n%d %d\n%d\n" % (WIDTH, HEIGHT, (1 << bit_depth) - 1))
        f.write(data.tobytes())


# name: (source, opj_compress options, tolerance against the reference, reductions to reference)
# A source is (components, bit depth, signed, subsampling or None). Signed, subsampled and 4- or 5-component
# sources, and depths other than 8 and 16, go through -F raw input; the rest through PGM/PPM. opj_decompress
# treats three components subsampled 4:2:0 or 4:2:2 as sYCC and converts them, so the subsampled cases avoid
# those layouts.
RGB8 = (3, 8, False, None)
GRAY8 = (1, 8, False, None)
CASES = {
    "rgb_default": (RGB8, [], 0, [1, 2]),
    "gray_default": (GRAY8, [], 0, [1]),
    "rgb_n1": (RGB8, ["-n", "1"], 0, []),
    "rgb_n2": (RGB8, ["-n", "2"], 0, [1]),
    "rgb_tiles": (RGB8, ["-t", "16,16", "-n", "3"], 0, [1]),
    "rgb_tiles_offset": (RGB8, ["-t", "20,24", "-T", "3,5", "-d", "7,9", "-n", "4"], 0, [1]),
    "rgb_image_offset": (RGB8, ["-d", "5,3"], 0, [1]),
    "rgb_cblk_16x8": (RGB8, ["-b", "16,8"], 0, []),
    "rgb_cblk_4x4": (RGB8, ["-b", "4,4"], 0, []),
    "rgb_layers": (RGB8, ["-r", "40,20,10,1"], 0, []),
    "rgb_lrcp_prec": (RGB8, ["-p", "LRCP", "-c", "[16,16],[8,8]", "-n", "4", "-r", "20,5,1"], 0, [1]),
    "rgb_rlcp_prec": (RGB8, ["-p", "RLCP", "-c", "[16,16],[8,8]", "-n", "4", "-r", "20,5,1"], 0, [1]),
    "rgb_rpcl_prec": (RGB8, ["-p", "RPCL", "-c", "[16,16],[8,8]", "-n", "4", "-r", "20,5,1"], 0, [1]),
    "rgb_pcrl_prec": (RGB8, ["-p", "PCRL", "-c", "[16,16],[8,8]", "-n", "4", "-r", "20,5,1"], 0, [1]),
    "rgb_cprl_prec": (RGB8, ["-p", "CPRL", "-c", "[16,16],[8,8]", "-n", "4", "-r", "20,5,1"], 0, [1]),
    "rgb_pcrl_tiles_prec": (RGB8, ["-p", "PCRL", "-t", "32,24", "-T", "2,1", "-d", "3,4", "-c", "[8,8]", "-n", "3"], 0, [1]),
    "rgb_poc": (RGB8, ["-n", "4", "-r", "20,1", "-POC", "T1=0,0,1,4,3,CPRL/T1=1,0,2,4,3,LRCP"], 0, []),
    "rgb_tileparts_r": (RGB8, ["-t", "32,32", "-tp", "R"], 0, []),
    "rgb_tileparts_c": (RGB8, ["-t", "32,32", "-tp", "C"], 0, []),
    "rgb_sop_eph": (RGB8, ["-SOP", "-EPH", "-r", "20,1"], 0, []),
    "rgb_plt_tlm": (RGB8, ["-PLT", "-TLM", "-t", "32,32"], 0, []),
    "rgb_mode_bypass": (RGB8, ["-M", "1", "-r", "30,8,1"], 0, []),
    "rgb_mode_reset": (RGB8, ["-M", "2"], 0, []),
    "rgb_mode_termall": (RGB8, ["-M", "4", "-r", "30,8,1"], 0, []),
    "rgb_mode_vsc": (RGB8, ["-M", "8"], 0, []),
    "rgb_mode_pterm": (RGB8, ["-M", "16", "-r", "30,8,1"], 0, []),
    "rgb_mode_segsym": (RGB8, ["-M", "32"], 0, []),
    "rgb_mode_all": (RGB8, ["-M", "63", "-r", "30,8,1"], 0, []),
    "rgb_bypass_termall_layers": (RGB8, ["-M", "5", "-r", "50,20,8,3,1"], 0, []),
    "rgb_no_mct": (RGB8, ["-mct", "0"], 0, []),
    "rgb_roi": (RGB8, ["-ROI", "c=0,U=4"], 0, []),
    "rgb_roi_lossy": (RGB8, ["-ROI", "c=1,U=3", "-r", "15"], 0, []),
    "rgb_guard_bits": (RGB8, ["-GuardBits", "1"], 0, []),
    "rgb_comment": (RGB8, ["-C", "fixture"], 0, []),
    "rgb_97": (RGB8, ["-I"], 1, [1, 2]),
    "rgb_97_lossy": (RGB8, ["-I", "-r", "20"], 1, [1]),
    "rgb_97_layers": (RGB8, ["-I", "-r", "60,20,5"], 1, []),
    "rgb_97_tiles_prec": (RGB8, ["-I", "-n", "4", "-t", "24,24", "-c", "[16,16],[8,8]", "-p", "RPCL", "-r", "10"], 1, [1]),
    "gray_97": (GRAY8, ["-I", "-r", "8"], 1, []),
    "gray12": ((1, 12, False, None), [], 0, [1]),
    "gray12_97": ((1, 12, False, None), ["-I", "-r", "6"], 1, []),
    "gray16": ((1, 16, False, None), [], 0, []),
    "gray4": ((1, 4, False, None), ["-n", "3"], 0, []),
    "signed8": ((1, 8, True, None), [], 0, []),
    "signed12_97": ((1, 12, True, None), ["-I", "-r", "5"], 1, []),
    "rgb_subsampled": ((3, 8, False, [(1, 1), (2, 2), (1, 2)]), ["-mct", "0"], 0, [1]),
    "rgb_subsampled_odd": ((3, 8, False, [(1, 1), (2, 1), (3, 2)]), ["-mct", "0", "-d", "1,2"], 0, []),
    "rgba_four_components": ((4, 8, False, None), [], 0, []),
    "five_components": ((5, 8, False, None), ["-mct", "0"], 0, []),
    "rgb_jp2": (RGB8, ["-n", "3"], 0, []),
    "gray_jp2": (GRAY8, [], 0, []),
    # Tiles one sample wide or high, at odd coordinates. opj_compress is not lossless for the one that is one
    # sample wide (its last column decodes to other values than the source), so the reversible
    # case pins how a lone high-pass sample with an odd value is halved. opj_decompress fails on the irreversible
    # case at a reduction.
    "rgb_one_sample_tiles": (RGB8, ["-d", "1,1", "-t", "61,47", "-n", "3"], 0, [1]),
    "rgb_97_one_sample_tiles": (RGB8, ["-I", "-d", "1,1", "-t", "61,47", "-n", "3"], 1, []),
    # OpenJPEG's 9/7 synthesis scales high-pass samples by 13318/8192 where T.800 has 2/K. The decoder matches
    # OpenJPEG exactly with that constant. With the standard's, the gap grows with the depth: 2 at 16 bits.
    "gray16_97": ((1, 16, False, None), ["-I"], 2, []),
    "signed16": ((1, 16, True, None), [], 0, []),
    "rgb_97_mode_all": (RGB8, ["-I", "-M", "63", "-r", "30,8,1"], 1, []),
    "rgb_subsampled_rpcl_prec": ((3, 8, False, [(1, 1), (2, 1), (3, 2)]), ["-mct", "0", "-d", "1,2", "-p", "RPCL", "-c", "[16,16],[8,8]", "-n", "3", "-t", "32,24"], 0, [1]),
    "rgb_subsampled_pcrl_prec": ((3, 8, False, [(1, 1), (2, 1), (3, 2)]), ["-mct", "0", "-d", "1,2", "-p", "PCRL", "-c", "[16,16],[8,8]", "-n", "3", "-t", "32,24"], 0, [1]),
    "rgb_subsampled_cprl_prec": ((3, 8, False, [(1, 1), (2, 1), (3, 2)]), ["-mct", "0", "-d", "1,2", "-p", "CPRL", "-c", "[16,16],[8,8]", "-n", "3", "-t", "32,24"], 0, [1]),
}
JP2_CASES = {"rgb_jp2", "gray_jp2"}


def run(*args):
    result = subprocess.run(args, capture_output=True, text=True)
    if result.returncode != 0:
        sys.exit(f"{' '.join(map(str, args))}\n{result.stdout}\n{result.stderr}")


def main():
    tools = pathlib.Path(sys.argv[1])
    compress, decompress = tools / "opj_compress", tools / "opj_decompress"
    work = HERE / ".work"
    shutil.rmtree(work, ignore_errors=True)
    work.mkdir()
    reference = HERE / "reference"
    shutil.rmtree(reference, ignore_errors=True)
    reference.mkdir()
    manifest = []
    for seed, (name, (source, options, tolerance, reductions)) in enumerate(CASES.items()):
        components, bit_depth, signed, subsampling = source
        planes = source_planes(components, bit_depth, signed, seed)
        if bit_depth in (8, 16) and not signed and subsampling is None and components in (1, 3):
            src = work / (name + (".pgm" if components == 1 else ".ppm"))
            write_pnm(src, planes, bit_depth)
            raw_options = []
        else:
            subsampling = subsampling or [(1, 1)] * components
            src = work / (name + ".raw")
            write_raw(src, planes, bit_depth, signed, subsampling)
            layout = ":".join(f"{dx}x{dy}" for dx, dy in subsampling)
            raw_options = ["-F", f"{WIDTH},{HEIGHT},{components},{bit_depth},{'s' if signed else 'u'}@{layout}"]
        out = HERE / (name + (".jp2" if name in JP2_CASES else ".j2k"))
        run(compress, "-i", src, "-o", out, *raw_options, *options)
        refs = {}
        for reduce in [0, *reductions]:
            stem = name if reduce == 0 else f"{name}.r{reduce}"
            run(decompress, "-i", out, "-o", work / (stem + ".pgx"), "-r", str(reduce))
            files = sorted(work.glob(stem + "_*.pgx"), key=lambda p: int(p.stem.rsplit("_", 1)[1]))
            for f in files:
                shutil.move(f, reference / f.name)
            refs[str(reduce)] = [f.name for f in files]
        manifest.append({
            "name": out.name,
            "options": options,
            "components": components,
            "bitDepth": bit_depth,
            "signed": signed,
            "tolerance": tolerance,
            "references": refs,
        })
    shutil.rmtree(work)
    (HERE / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", newline="\n")


if __name__ == "__main__":
    main()
