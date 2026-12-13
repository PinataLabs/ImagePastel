#!/usr/bin/env python3
"""Regenerates the lossless JPEG test images in tests/Images/Input/Jpg/lossless.

Synthesises the source PGM/PPM files, encodes each case with libjpeg-turbo 3.x
`cjpeg`, and checks with `djpeg` from the same build that every file decodes
back to its source (after the point transform). Writes README.md with the
exact commands. Needs only the Python standard library.

cjpeg ignores -sample in lossless mode, so the subsampled files come from the
small encoder in this script, written from ITU T.81 Annex H. djpeg checks
those too.

    python build/lossless-jpeg-test-images.py [--cjpeg PATH] [--djpeg PATH]

The tests never run cjpeg or djpeg: they read the committed files.
"""

import argparse
import struct
import subprocess
import sys
from pathlib import Path
from typing import NamedTuple

OUT = Path(__file__).resolve().parent.parent / "tests" / "Images" / "Input" / "Jpg" / "lossless"


def lcg(seed):
    state = seed
    while True:
        state = (state * 6364136223846793005 + 1442695040888963407) & 0xFFFFFFFFFFFFFFFF
        yield state >> 33


def synthesise(width, height, channels, maxval, seed):
    """Gradient, noise and flat bands, so every difference category turns up."""
    noise = lcg(seed)
    samples = []
    for y in range(height):
        for x in range(width):
            for c in range(channels):
                band = (y * 4) // height
                if band == 0:
                    v = (x * (c + 1) * maxval) // (width * (c + 1) - 1)
                elif band == 1:
                    v = next(noise) % (maxval + 1)
                elif band == 2:
                    v = ((x + y + c) * maxval // (width + height)) ^ (next(noise) & 3)
                else:
                    v = (maxval + 1) // 2 if (x + c) % 3 == 0 else (0 if x % 2 else maxval)
                samples.append(min(v, maxval))
    return samples


def write_pnm(path, width, height, channels, maxval, samples):
    magic = b"P5" if channels == 1 else b"P6"
    if maxval > 255:
        body = struct.pack(f">{len(samples)}H", *samples)
    else:
        body = bytes(samples)
    path.write_bytes(magic + f"\n{width} {height}\n{maxval}\n".encode("ascii") + body)


def read_pnm(data):
    fields = []
    pos = 0
    while len(fields) < 4:
        while data[pos:pos + 1].isspace():
            pos += 1
        if data[pos:pos + 1] == b"#":
            pos = data.index(b"\n", pos)
            continue
        end = pos
        while not data[end:end + 1].isspace():
            end += 1
        fields.append(data[pos:end])
        pos = end
    pos += 1
    maxval = int(fields[3])
    body = data[pos:]
    if maxval > 255:
        return maxval, list(struct.unpack(f">{len(body) // 2}H", body))
    return maxval, list(body)


class Source(NamedTuple):
    name: str
    width: int
    height: int
    channels: int
    precision: int
    seed: int


SOURCES = [
    Source("gray2", width=37, height=29, channels=1, precision=2, seed=1),
    Source("gray8", width=37, height=29, channels=1, precision=8, seed=2),
    Source("gray12", width=37, height=29, channels=1, precision=12, seed=3),
    Source("gray16", width=37, height=29, channels=1, precision=16, seed=4),
    Source("rgb8", width=35, height=27, channels=3, precision=8, seed=5),
    Source("rgb16", width=35, height=27, channels=3, precision=16, seed=6),
]

SCANS = {
    # One scan per component, each with its own predictor.
    "noninterleaved": "0: 1 0 0 0;\n1: 4 0 0 0;\n2: 7 0 0 0;\n",
    # An interleaved scan of two components, then a single-component scan.
    "partial": "0 1: 5 0 0 0;\n2: 2 0 0 0;\n",
}


class Sampling(NamedTuple):
    h: int
    v: int


class Subsampled(NamedTuple):
    name: str
    predictor: int
    restart_rows: int  # restart interval in MCU rows, 0 for none
    factors: list  # one Sampling per component


SUBSAMPLED = [
    Subsampled("h2v1-psv4", predictor=4, restart_rows=0, factors=[Sampling(2, 1), Sampling(1, 1), Sampling(1, 1)]),
    Subsampled("h2v2-psv6-restart1", predictor=6, restart_rows=1, factors=[Sampling(2, 2), Sampling(1, 1), Sampling(1, 1)]),
    Subsampled("h1v2-h2v1-h1v1-psv7", predictor=7, restart_rows=0, factors=[Sampling(1, 2), Sampling(2, 1), Sampling(1, 1)]),
]
SUBSAMPLED_SIZE = (37, 29)

# Two tables of difference categories 0..16 (ITU T.81 Table H.2).
SUBSAMPLED_TABLES = [
    ([0, 0, 0, 0, 17] + [0] * 11, list(range(17))),
    ([0, 0, 0, 14, 0, 3] + [0] * 10, list(range(16, -1, -1))),
]


# libjpeg reads these component ids as RGB, so djpeg applies no colour transform.
COMPONENT_IDS = b"RGB"


class BitWriter:
    def __init__(self):
        self.out = bytearray()
        self.acc = 0
        self.count = 0

    def put(self, value, length):
        self.acc = (self.acc << length) | value
        self.count += length
        while self.count >= 8:
            self.count -= 8
            byte = (self.acc >> self.count) & 0xFF
            self.out.append(byte)
            if byte == 0xFF:
                self.out.append(0)
        self.acc &= (1 << self.count) - 1

    def flush(self):
        if self.count:
            self.put((1 << (8 - self.count)) - 1, 8 - self.count)


def huffman_codes(counts, symbols):
    codes = {}
    code = 0
    index = 0
    for length in range(1, 17):
        for _ in range(counts[length - 1]):
            codes[symbols[index]] = (code, length)
            code += 1
            index += 1
        code <<= 1
    return codes


def predict(psv, ra, rb, rc):
    """ITU T.81 Table H.1."""
    return [ra, rb, rc, ra + rb - rc, ra + ((rb - rc) >> 1), rb + ((ra - rc) >> 1), (ra + rb) >> 1][psv - 1]


def encode_subsampled(width, height, precision, psv, restart_rows, factors, planes):
    """A single interleaved scan (ITU T.81 A.2.3, H.1.2). planes[i] is (width, height, samples)."""
    hmax = max(f.h for f in factors)
    vmax = max(f.v for f in factors)
    mcus_per_line = -(-width // hmax)
    mcu_rows = -(-height // vmax)

    def segment(marker, payload):
        return bytes([0xFF, marker]) + struct.pack(">H", len(payload) + 2) + payload

    out = bytearray(b"\xff\xd8")
    sof = struct.pack(">BHHB", precision, height, width, len(factors))
    for i, f in enumerate(factors):
        sof += bytes([COMPONENT_IDS[i], (f.h << 4) | f.v, 0])
    out += segment(0xC3, sof)
    tables = []
    for i, (counts, symbols) in enumerate(SUBSAMPLED_TABLES):
        out += segment(0xC4, bytes([i]) + bytes(counts) + bytes(symbols))
        tables.append(huffman_codes(counts, symbols))
    if restart_rows:
        out += segment(0xDD, struct.pack(">H", restart_rows * mcus_per_line))
    sos = bytes([len(factors)])
    for i in range(len(factors)):
        sos += bytes([COMPONENT_IDS[i], min(i, 1) << 4])
    out += segment(0xDA, sos + bytes([psv, 0, 0]))

    def sample(i, x, y):
        # Samples past the component edge complete the MCU; replicate the edge (A.2.4).
        plane_width, plane_height, samples = planes[i]
        return samples[min(y, plane_height - 1) * plane_width + min(x, plane_width - 1)]

    bits = BitWriter()
    restarts = 0
    for mcu_y in range(mcu_rows):
        if restart_rows and mcu_y and mcu_y % restart_rows == 0:
            bits.flush()
            out += bits.out + bytes([0xFF, 0xD0 + restarts % 8])
            bits = BitWriter()
            restarts += 1
        first_mcu_row = mcu_y % restart_rows == 0 if restart_rows else mcu_y == 0
        for mcu_x in range(mcus_per_line):
            for i, f in enumerate(factors):
                for dy in range(f.v):
                    for dx in range(f.h):
                        x = mcu_x * f.h + dx
                        y = mcu_y * f.v + dy
                        if first_mcu_row and dy == 0:
                            prediction = sample(i, x - 1, y) if x else 1 << (precision - 1)
                        elif x == 0:
                            prediction = sample(i, x, y - 1)
                        else:
                            prediction = predict(psv, sample(i, x - 1, y), sample(i, x, y - 1), sample(i, x - 1, y - 1))
                        difference = (sample(i, x, y) - prediction) & 0xFFFF
                        if difference >= 0x8000:
                            difference -= 0x10000
                        if difference == -0x8000:
                            category, extra = 16, None
                        else:
                            category = abs(difference).bit_length()
                            extra = difference if difference >= 0 else difference + (1 << category) - 1
                        code, length = tables[min(i, 1)][category]
                        bits.put(code, length)
                        if category and extra is not None:
                            bits.put(extra, category)
    bits.flush()
    out += bits.out + b"\xff\xd9"
    return bytes(out)


def write_subsampled(djpeg):
    """Writes the subsampled files and their per-component sources. Returns README rows."""
    width, height = SUBSAMPLED_SIZE
    rows = []
    for case in SUBSAMPLED:
        name, psv, restart_rows, factors = case.name, case.predictor, case.restart_rows, case.factors
        hmax = max(f.h for f in factors)
        vmax = max(f.v for f in factors)
        planes = []
        for i, f in enumerate(factors):
            # Component dimensions: ITU T.81 A.1.1.
            plane_width = -(-width * f.h // hmax)
            plane_height = -(-height * f.v // vmax)
            samples = synthesise(plane_width, plane_height, 1, 255, 20 + i)
            write_pnm(OUT / f"{name}-c{i}.pgm", plane_width, plane_height, 1, 255, samples)
            planes.append((plane_width, plane_height, samples))
        (OUT / f"{name}.jpg").write_bytes(encode_subsampled(width, height, 8, psv, restart_rows, factors, planes))
        sampling = ", ".join(f"{f.h}x{f.v}" for f in factors)
        restart = f"{restart_rows} MCU row" if restart_rows else "none"
        rows.append(f"| `{name}.jpg` | {sampling} | {psv} | {restart} | `{name}-c<i>.pgm` |")
        check_subsampled(djpeg, name, factors, planes)
    return rows


def check_subsampled(djpeg, name, factors, planes):
    """djpeg upsamples a lossless component by repeating samples, so its output maps back to each plane."""
    width, height = SUBSAMPLED_SIZE
    hmax = max(f.h for f in factors)
    vmax = max(f.v for f in factors)
    decoded = subprocess.run([djpeg, "-pnm", f"{name}.jpg"], cwd=OUT, check=True, capture_output=True).stdout
    _, actual = read_pnm(decoded)
    for i, f in enumerate(factors):
        plane_width, _, samples = planes[i]
        for y in range(height):
            for x in range(width):
                expected = samples[(y * f.v // vmax) * plane_width + x * f.h // hmax]
                if actual[(y * width + x) * len(factors) + i] != expected:
                    sys.exit(f"{name}.jpg: djpeg output differs from component {i} at {x},{y}")


def cases():
    """Yields (jpg name, source name, point transform, cjpeg switches)."""
    for source in ("gray8", "gray16", "rgb8"):
        for psv in range(1, 8):
            yield f"{source}-psv{psv}", source, 0, ["-lossless", f"{psv}"]
    for source, psv in (("gray2", 1), ("gray2", 4), ("gray12", 2), ("gray12", 5), ("gray12", 7), ("rgb16", 4), ("rgb16", 6)):
        yield f"{source}-psv{psv}", source, 0, ["-lossless", f"{psv}"]
    for source, psv, pt in (("gray2", 7, 1), ("gray8", 1, 2), ("gray8", 4, 3), ("gray12", 6, 5), ("gray16", 5, 4), ("gray16", 7, 15), ("rgb8", 3, 1), ("rgb16", 2, 7)):
        yield f"{source}-psv{psv}-pt{pt}", source, pt, ["-lossless", f"{psv},{pt}"]
    # ITU T.81 B.2.1: more than eight intervals, so RSTn wraps from RST7 to RST0.
    yield "gray8-psv4-restart1", "gray8", 0, ["-lossless", "4", "-restart", "1"]
    yield "gray16-psv6-pt2-restart3", "gray16", 2, ["-lossless", "6,2", "-restart", "3"]
    yield "rgb8-psv5-restart2", "rgb8", 0, ["-lossless", "5", "-restart", "2"]
    yield "rgb8-psv7-restart70b", "rgb8", 0, ["-lossless", "7", "-restart", "70B"]
    for name in SCANS:
        yield f"rgb8-{name}", "rgb8", 0, ["-scans", f"{name}.scans"]
    yield "rgb8-noninterleaved-restart1", "rgb8", 0, ["-scans", "noninterleaved.scans", "-restart", "1"]


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--cjpeg", default="cjpeg")
    parser.add_argument("--djpeg", default="djpeg")
    args = parser.parse_args()

    version = subprocess.run([args.cjpeg, "-version"], capture_output=True, text=True).stderr.strip().splitlines()[0]
    OUT.mkdir(parents=True, exist_ok=True)

    sources = {}
    for source in SOURCES:
        maxval = (1 << source.precision) - 1
        samples = synthesise(source.width, source.height, source.channels, maxval, source.seed)
        extension = "pgm" if source.channels == 1 else "ppm"
        write_pnm(OUT / f"{source.name}.{extension}", source.width, source.height, source.channels, maxval, samples)
        sources[source.name] = (f"{source.name}.{extension}", source.precision, samples)

    for name, script in SCANS.items():
        (OUT / f"{name}.scans").write_text(script, encoding="ascii", newline="\n")

    commands = []
    for jpg, source, pt, switches in cases():
        source_file, precision, samples = sources[source]
        command = ["cjpeg", "-precision", str(precision), *switches, "-outfile", f"{jpg}.jpg", source_file]
        subprocess.run([args.cjpeg, *command[1:]], cwd=OUT, check=True)
        commands.append(" ".join(command))

        decoded = subprocess.run([args.djpeg, "-pnm", f"{jpg}.jpg"], cwd=OUT, check=True, capture_output=True).stdout
        maxval, actual = read_pnm(decoded)
        # ITU T.81 A.4: the encoder divides by 2^Pt and the decoder multiplies by 2^Pt.
        expected = [(v >> pt) << pt for v in samples]
        if maxval != (1 << precision) - 1 or actual != expected:
            sys.exit(f"{jpg}.jpg: djpeg output differs from (source >> {pt}) << {pt}")

    # The 16-bit sources must keep exercising difference category 16 (ITU T.81 Table H.2).
    jpg = (OUT / "gray16-psv1.jpg").read_bytes()
    dht = jpg.index(bytes([0xFF, 0xC4]))
    length = struct.unpack(">H", jpg[dht + 2:dht + 4])[0]
    if 16 not in jpg[dht + 21:dht + 2 + length]:
        sys.exit("gray16-psv1.jpg has no difference of category 16")

    write_readme(version, commands, write_subsampled(args.djpeg))
    print(f"{len(commands)} images written to {OUT} with {version}")


def write_readme(version, commands, subsampled):
    lines = [
        "# Lossless JPEG test images",
        "",
        "Lossless JPEG files (ITU T.81 process 14, SOF3) and the PGM/PPM sources they were encoded from.",
        "A decoder is correct when its output equals the source, sample for sample.",
        "For a file named `-pt<N>`, the expected sample is `(source >> N) << N`:",
        "the encoder divides by 2^Pt and the decoder multiplies by 2^Pt (ITU T.81 A.4 and H.2.2).",
        "",
        "Do not edit these files by hand. Regenerate them with:",
        "",
        "```",
        "python build/lossless-jpeg-test-images.py",
        "```",
        "",
        "The script synthesises the sources, runs the commands below, and checks each JPEG against its source with `djpeg`.",
        "Tests read the committed files. No test runs `cjpeg` or `djpeg`.",
        "",
        "## Generator",
        "",
        f"`cjpeg` from {version}.",
        "libjpeg-turbo is covered by the IJG licence and the Modified (3-clause) BSD licence.",
        "Only its output is stored here. None of its code is in this repository.",
        "",
        "## Sources",
        "",
        "| File | Size | Components | Precision |",
        "|---|---|---|---|",
    ]
    for source in SOURCES:
        extension = "pgm" if source.channels == 1 else "ppm"
        lines.append(f"| `{source.name}.{extension}` | {source.width}×{source.height} | {source.channels} | {source.precision} |")
    lines += [
        "",
        "Each source has four bands: a gradient, noise, a noisy diagonal gradient, and full-range jumps.",
        "At 16 bits the jumps produce the difference 32768, which is difference category 16 (ITU T.81 Table H.2).",
        "",
        "## Scan scripts",
        "",
        "`noninterleaved.scans` puts each component in its own scan, with predictors 1, 4 and 7.",
        "`partial.scans` interleaves components 0 and 1 (predictor 5), then codes component 2 alone (predictor 2).",
        "",
        "## Commands",
        "",
        "Run in this directory. The file name gives the source, the predictor (`psv`), the point transform (`pt`)",
        "and the restart interval in rows (`restart<N>`) or in MCUs (`restart<N>b`).",
        "",
        "```",
        *commands,
        "```",
        "",
        "## Subsampled files",
        "",
        "`cjpeg` ignores `-sample` in lossless mode, so it cannot write a subsampled lossless JPEG.",
        "The script encodes these files itself, from ITU T.81 Annex H: one interleaved scan, 8-bit precision,",
        f"a {SUBSAMPLED_SIZE[0]}×{SUBSAMPLED_SIZE[1]} frame, and two Huffman tables.",
        "Each component has its own source PGM, at the component's size (ITU T.81 A.1.1).",
        "The script also decodes each file with `djpeg`, which repeats samples to upsample, and checks every component against its source.",
        "",
        "| File | Sampling (HxV per component) | Predictor | Restart interval | Sources |",
        "|---|---|---|---|---|",
        *subsampled,
        "",
    ]
    (OUT / "README.md").write_text("\n".join(lines), encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
