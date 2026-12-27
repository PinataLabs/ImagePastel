#!/usr/bin/env python3
"""Refits how a Canon sRAW or mRAW file stores its colours, from the sample files alone.

For each sRAW and mRAW sample of tests/Images/Input/Cr2/source.json the script reads the stored luma and
colour differences with its own lossless JPEG reader (ITU T.81, plus the Canon deviations the samples
show), runs the pinned LibRaw dcraw_emu as a black box, and fits LibRaw's unconverted and converted output
against the stored samples. It then checks the result against the raw file of the same scene, which LibRaw's
sRAW handling plays no part in. See build/cr2-sraw.md for what each number settles.

    python -I build/cr2-sraw.py [--tools-dir DIR]            # refit, rewrite the report
    python -I build/cr2-sraw.py [--tools-dir DIR] --check    # refit, exit 1 if the committed report differs

It needs Python 3 on Windows (the pinned LibRaw build is the vendor's Win64 zip) and nothing else. Only the
tools' output is used. build/cr2-corpus.py fetches the tools and the samples, each checked against its
pinned SHA-256. Run it by hand. CI never runs it.
"""

import argparse
import array
import importlib.util
import json
import os
import shutil
import struct
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
REPORT_PATH = ROOT / "tests" / "Images" / "Input" / "Cr2" / "SRaw" / "fit-report.json"

# The sRAW or mRAW sample and the raw sample of the same scene and exposure.
PAIRS = {
    "eos-40d-sraw2": "eos-40d",
    "eos-50d-sraw2": "eos-50d",
    "eos-50d-mraw": "eos-50d",
    "eos-5d-mark-iii-sraw2": "eos-5d-mark-iii",
    "eos-7d-sraw2": "eos-7d",
    "eos-60d-sraw2": "eos-60d",
    "eos-7d-mark-ii-mraw": "eos-7d-mark-ii",
    "eos-5ds-sraw2": "eos-5ds",
    "eos-5d-mark-iv-mraw": "eos-5d-mark-iv",
    "eos-6d-mark-ii-sraw2": "eos-6d-mark-ii",
}

# Raw files that only this script uses, so they are not samples of the corpus. All are CC0 1.0 files of
# raw.pixls.us, from the same contributor as the sRAW sample.
RAW_ONLY_HERE = [
    {"id": "eos-7d", "url": "https://raw.pixls.us/getfile.php/131/nice/Canon%20-%20EOS%207D%20-%20RAW%20%283%3A2%29.CR2",
     "sha256": "b5e47c5fcf7332ac03e0134926f17a338a42e68c1fd7f83e16f45f4b767544e8"},
    {"id": "eos-60d", "url": "https://raw.pixls.us/getfile.php/993/nice/Canon%20-%20EOS%2060D%20-%20RAW%20%283%3A2%29.CR2",
     "sha256": "865236ece3bf1f2f19a15001a8f0f99badf71e34b9eed1fead04d15daf87a154"},
    {"id": "eos-5ds", "url": "https://raw.pixls.us/getfile.php/2083/nice/Canon%20-%20EOS%205DS%20-%20RAW%20%283%3A2%29.CR2",
     "sha256": "3fdb8b7ada3b4a69ed5756fa814bee9bd51c1c22b40e70252a46890e2855df07"},
    {"id": "eos-6d-mark-ii", "url": "https://raw.pixls.us/getfile.php/1625/nice/Canon%20-%20EOS%206D%20Mark%20II%20-%20RAW%20%283%3A2%29.CR2",
     "sha256": "712815b910fa473f7aaeb97c0804292d996b16dd6b974a3ab9a7195a2e41d90c"},
]

CHROMA_MIDPOINT = 16384
LEVEL_UNIT = 1024

# What ships in src/ImagePastel/Formats/Cr2: Cr2SRawLayout and Cr2SRawConverter. The script
# reports how far each fit lies from these, and uses them for the check against the raw file.
# ColorData version: (index of the levels, luma of black, drop of the chroma zero per luma row, matrix, white of a
# file that shows no clip).
SHIPPED_LAYOUTS = {
    3: (0x4E, 512, 0, "FullDifference", 512 + 14348),
    6: (0x4E, 0, 2, "QuarterDifference", 12930),
    7: (0x4E, 0, 1, "QuarterDifference", 14348),
    9: (0x4E, 0, 1, "QuarterDifference", 14348),
    10: (0x7B, 0, 0, "FullDifference", 13354),
    11: (0x7B, 0, 0, "FullDifference", 14348),
    12: (0x80, 0, 0, "FullDifference", 13408),
    13: (0x80, 0, 0, "FullDifference", 13920),
    15: (0x80, 0, 0, "FullDifference", 14348),
}
SHIPPED_MATRICES = {
    "FullDifference": [[0.0, 1.0], [-0.18992, -0.49994], [1.0, 0.0]],
    "QuarterDifference": [[0.01283, 5.59836], [-1.37654, -2.86862], [7.09112, -0.02427]],
}

CHANNELS = ("red", "green", "blue")


def load_corpus_script():
    spec = importlib.util.spec_from_file_location("cr2_corpus", ROOT / "build" / "cr2-corpus.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


# --- The file ---------------------------------------------------------------------------------------------

def read_ifd(data, offset):
    count = struct.unpack_from("<H", data, offset)[0]
    entries = {}
    for index in range(count):
        position = offset + 2 + index * 12
        tag, kind, n, value = struct.unpack_from("<HHII", data, position)
        entries[tag] = (kind, n, value, position + 8)
    return entries


def read_shorts(data, entry):
    kind, n, value, inline = entry
    return list(struct.unpack_from(f"<{n}H", data, inline if n * 2 <= 4 else value))


def read_longs(data, entry):
    kind, n, value, inline = entry
    if kind == 3:
        return read_shorts(data, entry)
    return list(struct.unpack_from(f"<{n}I", data, inline if n * 4 <= 4 else value))


def maker_note_shorts(data, tag):
    """The 16-bit values of a tag of Canon's MakerNote."""
    ifd0 = read_ifd(data, struct.unpack_from("<I", data, 4)[0])
    exif = read_ifd(data, ifd0[0x8769][2])
    maker_note = read_ifd(data, exif[0x927C][2])
    return read_shorts(data, maker_note[tag])


def parse_lossless_jpeg(data, start, end):
    position = start + 2
    tables = {}
    frame = None
    while True:
        marker, length = struct.unpack_from(">HH", data, position)
        body = data[position + 4:position + 2 + length]
        if marker == 0xFFC4:
            p = 0
            while p < len(body):
                counts = body[p + 1:p + 17]
                total = sum(counts)
                tables[body[p] & 15] = (counts, body[p + 17:p + 17 + total])
                p += 17 + total
        elif marker == 0xFFC3:
            precision, lines, samples, count = struct.unpack_from(">BHHB", body, 0)
            frame = (precision, lines, samples, [(body[7 + i * 3] >> 4, body[7 + i * 3] & 15) for i in range(count)])
        elif marker == 0xFFDA:
            count = body[0]
            selectors = [body[2 + i * 2] >> 4 for i in range(count)]
            if body[1 + count * 2] != 1 or body[3 + count * 2] & 15:
                raise SystemExit("the script reads predictor 1 without a point transform only")
            scan = position + 2 + length
            break
        position += 2 + length
    entropy = data[scan:data.rfind(b"\xff\xd9", scan, end)].replace(b"\xff\x00", b"\xff") + bytes(16)
    return frame, tables, selectors, entropy


def huffman_lookup(counts, values):
    """For each 16-bit prefix, (code length << 5) | category."""
    lookup = [0] * 65536
    code = k = 0
    for length in range(1, 17):
        for _ in range(counts[length - 1]):
            first = code << (16 - length)
            entry = (length << 5) | values[k]
            for i in range(first, first + (1 << (16 - length))):
                lookup[i] = entry
            code += 1
            k += 1
        code <<= 1
    return lookup


def decode_differences(entropy, lookups, mcus):
    """lookups holds one table per sample of an MCU, in coded order."""
    out = array.array("i", bytes(4 * mcus * len(lookups)))
    acc = bits = position = i = 0
    for _ in range(mcus):
        for lookup in lookups:
            if bits < 32:
                acc = ((acc & ((1 << bits) - 1)) << 32) | int.from_bytes(entropy[position:position + 4], "big")
                position += 4
                bits += 32
            entry = lookup[(acc >> (bits - 16)) & 0xFFFF]
            category = entry & 31
            bits -= entry >> 5
            if category == 16:
                out[i] = 32768
            elif category:
                bits -= category
                value = (acc >> bits) & ((1 << category) - 1)
                if value < (1 << (category - 1)):
                    value -= (1 << category) - 1
                out[i] = value
            i += 1
    return out


class Stored:
    """The stored image: rows of luma, and rows of each colour difference, in image order."""

    def __init__(self, path, coded_order=True):
        data = Path(path).read_bytes()
        raw = read_ifd(data, struct.unpack_from("<I", data, 12)[0])
        start, length = read_longs(data, raw[0x111])[0], read_longs(data, raw[0x117])[0]
        self.slices = read_shorts(data, raw[0xC640])
        frame, tables, selectors, entropy = parse_lossless_jpeg(data, start, start + length)
        precision, lines, samples, sampling = frame
        if len(sampling) != 3 or sampling[1:] != [(1, 1), (1, 1)]:
            raise SystemExit(f"{path} is not an sRAW or mRAW file")
        self.h, self.v = sampling[0]
        # ExifTool's names of the MakerNote tags: 0x00E0 is SensorInfo, with the width and height at 1 and 2,
        # and 0x4001 is ColorData.
        sensor_width, sensor_height = maker_note_shorts(data, 0xE0)[1:3]
        self.color_data = maker_note_shorts(data, 0x4001)
        self.frame = [samples, lines]
        self.scan_mcus_per_line, self.scan_mcu_rows = samples // self.h, lines // self.v
        self.mcus_per_line, self.mcu_rows = sensor_width // self.h, sensor_height // self.v
        if self.scan_mcus_per_line * self.scan_mcu_rows != self.mcus_per_line * self.mcu_rows:
            raise SystemExit(f"{path}: a frame of {samples}x{lines} does not hold the {sensor_width}x{sensor_height} image")
        lookups = {slot: huffman_lookup(*table) for slot, table in tables.items()}
        per_mcu = [lookups[selectors[0]]] * (self.h * self.v) + [lookups[selectors[1]], lookups[selectors[2]]]
        differences = decode_differences(entropy, per_mcu, self.mcus_per_line * self.mcu_rows)
        scan = self.predict(differences, 1 << (precision - 1), coded_order)
        self.luma, self.cb, self.cr = self.unslice(*scan)
        self.width, self.height = self.mcus_per_line * self.h, self.mcu_rows * self.v

    def crop(self, area):
        """Keeps the image area, which LibRaw's output covers. The 50D mRAW sample stores 72 more columns."""
        if area["left"] or area["top"] or area["width"] > self.width or area["height"] != self.height:
            raise SystemExit(f"the script reads an image area at the top left of the stored image only, not {area}")
        self.width = area["width"]

    def predict(self, differences, initial, coded_order):
        """Undoes predictor 1 (the sample to the left; at the start of a line, the sample above).

        ITU T.81 H.1.1 predicts each component along its own lines. With coded_order the lines of an MCU
        count as one line of luma, so a luma sample predicts from the luma sample coded before it, and the
        first of an MCU row from the first of the MCU row above. The two orders are the same for 2x1.
        """
        h, v, per_line, rows = self.h, self.v, self.scan_mcus_per_line, self.scan_mcu_rows
        luma = [array.array("H", bytes(2 * per_line * h)) for _ in range(rows * v)]
        cb = [array.array("H", bytes(2 * per_line)) for _ in range(rows)]
        cr = [array.array("H", bytes(2 * per_line)) for _ in range(rows)]
        k = 0
        for r in range(rows):
            for m in range(per_line):
                for dy in range(v):
                    y = r * v + dy
                    row = luma[y]
                    for dx in range(h):
                        x = m * h + dx
                        if coded_order:
                            if dx:
                                predicted = row[x - 1]
                            elif dy:
                                predicted = luma[y - 1][x + h - 1]
                            elif m:
                                predicted = luma[y + v - 1][x - 1]
                            else:
                                predicted = luma[(r - 1) * v][0] if r else initial
                        elif x:
                            predicted = row[x - 1]
                        else:
                            predicted = luma[y - 1][0] if y else initial
                        row[x] = (predicted + differences[k]) & 0xFFFF
                        k += 1
                for plane in (cb, cr):
                    if m:
                        predicted = plane[r][m - 1]
                    else:
                        predicted = plane[r - 1][0] if r else initial
                    plane[r][m] = (predicted + differences[k]) & 0xFFFF
                    k += 1
        return luma, cb, cr

    def unslice(self, luma, cb, cr):
        """Moves each MCU to its place. The scan is one run of MCUs, whatever the shape of its frame: the
        first slice of the image top to bottom, then the slice to its right. The slice widths of tag 0xC640
        count samples, so an MCU of n samples takes n of them."""
        h, v, per_line, rows = self.h, self.v, self.mcus_per_line, self.mcu_rows
        per_mcu = h * v + 2
        count, width, last = self.slices
        if width % per_mcu or last % per_mcu or (count * width + last) // per_mcu != per_line:
            raise SystemExit(f"slices {self.slices} do not tile {per_line} MCUs of {per_mcu} samples")
        widths = [width // per_mcu] * count + [last // per_mcu]
        out_luma = [array.array("H", bytes(2 * per_line * h)) for _ in range(rows * v)]
        out_cb = [array.array("H", bytes(2 * per_line)) for _ in range(rows)]
        out_cr = [array.array("H", bytes(2 * per_line)) for _ in range(rows)]
        k = left = 0
        for slice_width in widths:
            for r in range(rows):
                done = 0
                while done < slice_width:
                    scan_row, scan_mcu = divmod(k, self.scan_mcus_per_line)
                    n = min(slice_width - done, self.scan_mcus_per_line - scan_mcu)
                    at = left + done
                    out_cb[r][at:at + n] = cb[scan_row][scan_mcu:scan_mcu + n]
                    out_cr[r][at:at + n] = cr[scan_row][scan_mcu:scan_mcu + n]
                    for dy in range(v):
                        out_luma[r * v + dy][at * h:(at + n) * h] = luma[scan_row * v + dy][scan_mcu * h:(scan_mcu + n) * h]
                    done += n
                    k += n
            left += slice_width
        return out_luma, out_cb, out_cr


# --- Least squares ----------------------------------------------------------------------------------------

def solve(matrix, vector):
    n = len(vector)
    m = [row[:] + [vector[i]] for i, row in enumerate(matrix)]
    for i in range(n):
        pivot = max(range(i, n), key=lambda r: abs(m[r][i]))
        m[i], m[pivot] = m[pivot], m[i]
        for r in range(n):
            if r != i:
                factor = m[r][i] / m[i][i]
                for c in range(i, n + 1):
                    m[r][c] -= factor * m[i][c]
    return [m[i][n] / m[i][i] for i in range(n)]


def least_squares(rows, targets):
    """Returns the coefficients, the rms residual and the largest residual."""
    k = len(rows[0])
    normal = [[0.0] * k for _ in range(k)]
    right = [0.0] * k
    for row, target in zip(rows, targets):
        for i in range(k):
            right[i] += row[i] * target
            for j in range(k):
                normal[i][j] += row[i] * row[j]
    coefficients = solve(normal, right)
    residuals = [t - sum(c * v for c, v in zip(coefficients, row)) for row, t in zip(rows, targets)]
    return coefficients, (sum(r * r for r in residuals) / len(residuals)) ** 0.5, max(abs(r) for r in residuals)


def statistics_of(values):
    mean = sum(values) / len(values)
    return mean, (sum((v - mean) ** 2 for v in values) / len(values)) ** 0.5


def correlation(a, b):
    (mean_a, sd_a), (mean_b, sd_b) = statistics_of(a), statistics_of(b)
    return sum((x - mean_a) * (y - mean_b) for x, y in zip(a, b)) / (len(a) * sd_a * sd_b)


# --- LibRaw as a black box --------------------------------------------------------------------------------

# Linear 16-bit output with nothing applied: no colour conversion (-o 0), unit multipliers (-r), clipped
# highlights (-H 1), no automatic maximum (-c 0), no rotation (-t 0), no stretch (-j).
PLAIN = ["-4", "-o", "0", "-r", "1", "1", "1", "1", "-H", "1", "-c", "0", "-t", "0", "-j"]


def libraw_image(corpus, dcraw_emu, path, work, options):
    copy = work / "input.cr2"
    shutil.copy(path, copy)
    corpus.run([dcraw_emu, *options, *PLAIN, "-Z", work / "out.ppm", copy], cwd=work)
    image = corpus.read_netpbm(work / "out.ppm", b"P6", channels=3)
    (work / "out.ppm").unlink()
    copy.unlink()
    return image


def compare_planes(stored, image):
    """LibRaw with -dsrawrgb2 writes the stored samples: no conversion to RGB, colour differences repeated."""
    width, height, samples = image
    if (width, height) != (stored.width, stored.height):
        raise SystemExit(f"LibRaw's image is {width}x{height}, the stored one {stored.width}x{stored.height}")
    record = {}
    planes = (("luma", stored.luma, 1, 1), ("cb", stored.cb, stored.h, stored.v), ("cr", stored.cr, stored.h, stored.v))
    for channel, (name, plane, step_x, step_y) in enumerate(planes):
        rows, targets = [], []
        for y in range(0, height - 1, 2 * 5):
            for x in range(0, width - 1, 2 * 3):
                rows.append([1.0, plane[y // step_y][x // step_x]])
                targets.append(samples[(y * width + x) * 3 + channel])
        (offset, gain), rms, largest = least_squares(rows, targets)
        record[name] = {"gain": round(gain, 5), "offset": round(offset, 2), "rms": round(rms, 3), "max": round(largest, 2), "samples": len(rows)}
    return record


def count_luma_mismatches(stored, image, gain):
    width, height, samples = image
    return sum(1 for y in range(height) for x, value in enumerate(stored.luma[y][:width]) if abs(samples[(y * width + x) * 3] - gain * value) > 2 * gain)


def compare_interpolation(image, plain, v):
    """LibRaw with -dsrawrgb1 interpolates the colour differences. Returns the largest distance of an
    interpolated sample from the mean of the two stored samples beside it (odd columns), or above and
    below it (odd rows of mRAW)."""
    width, height, samples = image
    largest_h = largest_v = 0.0
    for y in range(0, height - 2, 2 * 7):
        base = y * width
        for x in range(1, width - 2, 2 * 5):
            for channel in (1, 2):
                mean = (plain[2][(base + x - 1) * 3 + channel] + plain[2][(base + x + 1) * 3 + channel]) / 2
                largest_h = max(largest_h, abs(samples[(base + x) * 3 + channel] - mean))
    if v == 2:
        for y in range(1, height - 2, 2 * 7):
            for x in range(0, width - 2, 2 * 5):
                for channel in (1, 2):
                    mean = (plain[2][((y - 1) * width + x) * 3 + channel] + plain[2][((y + 1) * width + x) * 3 + channel]) / 2
                    largest_v = max(largest_v, abs(samples[(y * width + x) * 3 + channel] - mean))
    return {"oddColumnsMax": largest_h, "oddRowsMax": largest_v if v == 2 else None}


def fit_conversion(stored, image):
    """Fits LibRaw's converted output, per channel, as a + g (Y + p Cb + q Cr), at pixels that hold a stored
    colour difference and are neither dark nor clipped. Cb and Cr are less the midpoint 16384."""
    width, height, samples = image
    rows, targets = [], ([], [], [])
    for y in range(0, height - 1, 2 * 7):
        for x in range(0, width - 1, 2 * 5):
            pixel = samples[(y * width + x) * 3:(y * width + x) * 3 + 3]
            if max(pixel) > 60000 or min(pixel) < 50:
                continue
            rows.append([1.0, stored.luma[y][x],
                         stored.cb[y // stored.v][x // stored.h] - CHROMA_MIDPOINT,
                         stored.cr[y // stored.v][x // stored.h] - CHROMA_MIDPOINT])
            for channel in range(3):
                targets[channel].append(pixel[channel])
    return [least_squares(rows, targets[channel]) for channel in range(3)], len(rows)


def highest_luma(stored):
    """The luma value that most pixels share among the highest 64 values, how many pixels hold it, and the
    colour differences there. Where the camera clipped a highlight, many pixels hold one value."""
    counts = {}
    for row in stored.luma:
        for value in row[:stored.width]:
            counts[value] = counts.get(value, 0) + 1
    top = max(counts)
    value, count = max(((v, c) for v, c in counts.items() if v >= top - 64), key=lambda item: item[1])
    cb, cr = [], []
    for y in range(stored.height):
        row = stored.luma[y]
        for x in range(0, stored.width, stored.h):
            if row[x] == value:
                cb.append(stored.cb[y // stored.v][x // stored.h] - CHROMA_MIDPOINT)
                cr.append(stored.cr[y // stored.v][x // stored.h] - CHROMA_MIDPOINT)
    cb.sort()
    cr.sort()
    middle = len(cb) // 2
    return {"luma": value, "pixels": count, "highest": top, "cbMedian": cb[middle] if cb else None, "crMedian": cr[middle] if cr else None}


def darkest_groups(stored):
    """The mean colour differences of the darkest groups of pixels, at least 200 and one in 2000. Where the scene is
    black, they show the zero of the colour differences, without LibRaw."""
    groups = []
    for y, (cb, cr) in enumerate(zip(stored.cb, stored.cr)):
        lines = stored.luma[y * stored.v:(y + 1) * stored.v]
        for x in range(stored.width // stored.h):
            groups.append((sum(sum(line[x * stored.h:(x + 1) * stored.h]) for line in lines), cb[x], cr[x]))
    groups.sort()
    # Every group as dark as the last one counts, so the order of the ties does not matter.
    limit = groups[max(200, len(groups) // 2000) - 1][0]
    darkest = [group for group in groups if group[0] <= limit]
    n = len(darkest)
    return {"groups": n, "lumaMean": round(sum(g[0] for g in darkest) / n / (stored.h * stored.v), 1),
            "cbMean": round(sum(g[1] for g in darkest) / n - CHROMA_MIDPOINT, 2),
            "crMean": round(sum(g[2] for g in darkest) / n - CHROMA_MIDPOINT, 2)}


def blown_pixels(stored, layout, highest):
    """How much colour the pixels at the clip have. Cr2SRawConverter makes such a pixel white when a stored
    colour difference that it takes its colour from is colourless: the two beside an odd column, and in mRAW
    the two around an odd row. The share is the largest distance of a channel from luma over the range from
    black to white, at the least coloured of them. None when no highlight is clipped."""
    if highest["luma"] < 0.75 * CHROMA_MIDPOINT:
        return None
    _, luma_black, zero_drop, matrix_name, _ = layout
    counts = {}
    for row in stored.luma:
        for value in row[:stored.width]:
            if value > highest["luma"] - 8:
                counts[value] = counts.get(value, 0) + 1
    white = highest["luma"]
    while counts.get(white - 1, 0) * 4 >= highest["pixels"]:
        white -= 1
    zero = CHROMA_MIDPOINT - zero_drop * stored.v

    def share(y, x):
        cb, cr = stored.cb[y][x] - zero, stored.cr[y][x] - zero
        return max(abs(p * cb + q * cr) for p, q in SHIPPED_MATRICES[matrix_name]) / (white - luma_black)

    shares = []
    for y in range(stored.height):
        for x in range(stored.width):
            if stored.luma[y][x] >= white:
                rows = range(y // stored.v, min((y + stored.v - 1) // stored.v, len(stored.cb) - 1) + 1)
                columns = range(x // stored.h, min((x + stored.h - 1) // stored.h, stored.mcus_per_line - 1) + 1)
                shares.append(min(share(cy, cx) for cy in rows for cx in columns))
    shares.sort()
    return {"white": white, "pixels": len(shares), "colourShareMedian": round(shares[len(shares) // 2], 4),
            "colourShare95": round(shares[len(shares) * 95 // 100], 4), "colourShareMax": round(shares[-1], 4)}


def siting(stored):
    """Which luma pixel the detail of a colour difference follows. For each position the detail of the
    colour difference (the sample less the mean of its two neighbours) is fitted against the same detail of
    luma taken at the left pixel of the pair, at the right pixel, and at their mean. The number is the share
    of the detail that the fit leaves unexplained: the lowest names the site."""
    record = {}
    luma = stored.luma
    sites = {
        "left": lambda y, x: luma[y][x],
        "right": lambda y, x: luma[y][x + 1],
        "centre": lambda y, x: (luma[y][x] + luma[y][x + 1]) / 2,
    }
    for name, plane in (("cb", stored.cb), ("cr", stored.cr)):
        record[name] = {}
        for site_name, site in sites.items():
            rows, targets = [], []
            for cy in range(2, len(plane) - 2, 3):
                y = cy * stored.v
                for cx in range(2, stored.width // stored.h - 2, 3):
                    x = cx * stored.h
                    detail = site(y, x) - (site(y, x - stored.h) + site(y, x + stored.h)) / 2
                    if abs(detail) > 40:
                        rows.append([detail])
                        targets.append(plane[cy][cx] - (plane[cy][cx - 1] + plane[cy][cx + 1]) / 2)
            _, rms, _ = least_squares(rows, targets)
            record[name][site_name] = round(rms / (sum(t * t for t in targets) / len(targets)) ** 0.5, 4)
    return record


# --- The raw file of the same scene -----------------------------------------------------------------------

GRID = (24, 16)


# CR2CFAPattern (tag 0xC5E0 of the raw IFD, named by ExifTool) to the colour of each photosite of a 2x2 cell.
CFA = {1: (0, 1, 1, 2), 2: (2, 1, 1, 0), 3: (1, 2, 0, 1), 4: (1, 0, 2, 1)}


def raw_cells(corpus, unprocessed_raw, path, work):
    """Mean of each colour of the mosaic in each cell of a grid over the active area, less black."""
    data = Path(path).read_bytes()
    raw_ifd = read_ifd(data, struct.unpack_from("<I", data, 12)[0])
    pattern = CFA[read_shorts(data, raw_ifd[0xC5E0])[0] if 0xC5E0 in raw_ifd else 1]
    mosaic, _ = corpus.raw_mosaic(unprocessed_raw, path, work)
    width, samples, values = mosaic.width, mosaic.samples, mosaic.values
    left, top, active_width, active_height = values["left"], values["top"], values["activeWidth"], values["activeHeight"]
    # Black is the mean of the masked columns left of the active area.
    masked = [samples[y * width + x] for y in range(top, top + active_height, 7) for x in range(4, max(left - 4, 5))]
    black = sum(masked) / len(masked)
    highest = max(samples)
    cells = []
    for j in range(GRID[1]):
        for i in range(GRID[0]):
            x0, x1 = left + active_width * i // GRID[0], left + active_width * (i + 1) // GRID[0]
            y0, y1 = top + active_height * j // GRID[1], top + active_height * (j + 1) // GRID[1]
            total, count, largest = [0.0, 0.0, 0.0], [0, 0, 0], 0
            for y in range(y0, y1, 3):
                base = y * width
                for x in range(x0, x1):
                    value = samples[base + x]
                    colour = pattern[(y & 1) * 2 + (x & 1)]
                    total[colour] += value
                    count[colour] += 1
                    largest = max(largest, value)
            cells.append(None if largest > 0.8 * highest else [total[c] / count[c] - black for c in range(3)])
    return cells, black, highest


def stored_cells(stored, layout, scale):
    """The same cells of the stored image, converted as Cr2SRawConverter does."""
    _, luma_black, zero_drop, matrix_name, _ = layout
    matrix = SHIPPED_MATRICES[matrix_name]
    zero = CHROMA_MIDPOINT - zero_drop * stored.v
    cells = []
    for j in range(GRID[1]):
        for i in range(GRID[0]):
            x0, x1 = stored.width * i // GRID[0], stored.width * (i + 1) // GRID[0]
            y0, y1 = stored.height * j // GRID[1], stored.height * (j + 1) // GRID[1]
            luma = cb = cr = 0.0
            pixels = pairs = 0
            for y in range(y0, y1, 2):
                luma += sum(stored.luma[y][x0:x1])
                pixels += x1 - x0
                cb += sum(stored.cb[y // stored.v][x0 // stored.h:x1 // stored.h])
                cr += sum(stored.cr[y // stored.v][x0 // stored.h:x1 // stored.h])
                pairs += x1 // stored.h - x0 // stored.h
            luma, cb, cr = luma / pixels - luma_black, cb / pairs - zero, cr / pairs - zero
            cells.append([scale[c] * (luma + matrix[c][0] * cb + matrix[c][1] * cr) for c in range(3)])
    return cells


def compare_with_raw(raw, converted):
    kept = [(r, s) for r, s in zip(raw, converted) if r is not None]
    record = {"cells": len(kept)}
    for c, name in enumerate(CHANNELS):
        (raw_mean, raw_sd), (mean, sd) = statistics_of([r[c] for r, _ in kept]), statistics_of([s[c] for _, s in kept])
        record[name] = {"meanRatio": round(mean / raw_mean, 4), "sdRatio": round(sd / raw_sd, 4),
                        "correlation": round(correlation([r[c] for r, _ in kept], [s[c] for _, s in kept]), 4)}
    for a, b in ((0, 1), (1, 2), (0, 2)):
        key = CHANNELS[a] + "To" + CHANNELS[b].capitalize()
        record[key] = {"raw": round(correlation([r[a] for r, _ in kept], [r[b] for r, _ in kept]), 4),
                       "stored": round(correlation([s[a] for _, s in kept], [s[b] for _, s in kept]), 4)}
    return record


# --- The report -------------------------------------------------------------------------------------------

def analyse(corpus, tools, sample_id, paths, work):
    _, unprocessed_raw, dcraw_emu = tools
    path = paths[sample_id]
    area = json.loads((corpus.CORPUS / "Expected" / f"{sample_id}.json").read_text(encoding="utf-8"))["imageArea"]
    stored = Stored(path)
    stored.crop(area)
    version = struct.unpack("<h", struct.pack("<H", stored.color_data[0]))[0]
    layout = SHIPPED_LAYOUTS[version]
    levels = stored.color_data[layout[0]:layout[0] + 4]
    record = {"sampling": f"{stored.h}x{stored.v}", "stored": [stored.mcus_per_line * stored.h, stored.height],
              "frame": stored.frame, "imageArea": [stored.width, stored.height], "slices": stored.slices,
              "colorDataVersion": version, "levelsIndex": layout[0], "levels": levels}

    plain = libraw_image(corpus, dcraw_emu, path, work, ["-dsrawrgb2"])
    record["storedSamples"] = compare_planes(stored, plain)
    gain = record["storedSamples"]["luma"]["gain"]
    record["storedSamples"]["lumaFurtherThan2"] = count_luma_mismatches(stored, plain, gain)
    if stored.v == 2:
        by_lines = Stored(path, coded_order=False)
        by_lines.crop(area)
        record["storedSamples"]["lumaFurtherThan2PredictedByComponentLines"] = count_luma_mismatches(by_lines, plain, gain)

    record["libRawInterpolation"] = compare_interpolation(libraw_image(corpus, dcraw_emu, path, work, ["-dsrawrgb1"]), plain, stored.v)
    record["siting"] = siting(stored)

    fits, count = fit_conversion(stored, libraw_image(corpus, dcraw_emu, path, work, []))
    conversion = {"samples": count}
    shipped = SHIPPED_MATRICES[layout[3]]
    for c, name in enumerate(CHANNELS):
        (offset, luma, cb, cr), rms, largest = fits[c]
        conversion[name] = {"offset": round(offset, 2), "gain": round(luma, 5), "cb": round(cb / luma, 5), "cr": round(cr / luma, 5),
                            "rms": round(rms, 2), "max": round(largest, 1),
                            "gainOverLevel": round(luma / levels[(0, 1, 3)[c]] * LEVEL_UNIT, 4),
                            "shippedCb": shipped[c][0], "shippedCr": shipped[c][1]}
    # The three offsets are one black level of luma and one zero of each colour difference:
    # offset = -(gain * black + cb * zeroCb + cr * zeroCr), with cb and cr not divided by the gain.
    black, zero_cb, zero_cr = solve([[fit[0][1], fit[0][2], fit[0][3]] for fit in fits], [-fit[0][0] for fit in fits])
    conversion["lumaBlack"] = round(black, 2)
    conversion["cbZero"] = round(CHROMA_MIDPOINT + zero_cb, 2)
    conversion["crZero"] = round(CHROMA_MIDPOINT + zero_cr, 2)
    conversion["shippedMatrix"] = layout[3]
    conversion["shippedLumaBlack"] = layout[1]
    conversion["shippedChromaZero"] = CHROMA_MIDPOINT - layout[2] * stored.v
    # LibRaw's gain is level / 1024 times 65535 / white: the white that LibRaw's output is scaled to.
    conversion["libRawWhite"] = round(65535 / conversion["green"]["gainOverLevel"], 1)
    record["libRawConversion"] = conversion

    record["highestLuma"] = highest_luma(stored)
    record["blownPixels"] = blown_pixels(stored, layout, record["highestLuma"])
    record["shippedUnclippedWhite"] = layout[4]
    record["darkestGroups"] = darkest_groups(stored)

    scale = [levels[0] / LEVEL_UNIT, (levels[1] + levels[2]) / 2 / LEVEL_UNIT, levels[3] / LEVEL_UNIT]
    raw, black, highest = raw_cells(corpus, unprocessed_raw, paths[PAIRS[sample_id]], work)
    record["rawFileOfTheSameScene"] = {"id": PAIRS[sample_id], "black": round(black, 1), "highestSample": highest,
                                       **compare_with_raw(raw, stored_cells(stored, layout, scale))}
    return record


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--tools-dir", type=Path,
                        default=Path(os.environ.get("CR2_TOOLS_DIR", Path(tempfile.gettempdir()) / "cr2-tools")))
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()

    corpus = load_corpus_script()
    manifest = json.loads((corpus.CORPUS / "source.json").read_text(encoding="utf-8"))
    wanted = set(PAIRS) | set(PAIRS.values())
    only_here = [{**s, "fileName": f"{s['id']}.cr2", "tier": "Fetched"} for s in RAW_ONLY_HERE]
    paths = {s["id"]: corpus.ensure_sample(s) for s in manifest["samples"] + only_here if s["id"] in wanted}
    tools = corpus.ensure_tools(args.tools_dir)

    report = {"tools": {"libraw": corpus.LIBRAW_VERSION}, "samples": {}}
    with tempfile.TemporaryDirectory() as work:
        for sample_id in PAIRS:
            record = analyse(corpus, tools, sample_id, paths, Path(work))
            report["samples"][sample_id] = record
            conversion = record["libRawConversion"]
            print(f"{sample_id}: {record['sampling']}, ColorData {record['colorDataVersion']}, levels {record['levels']}")
            for name in CHANNELS:
                c = conversion[name]
                print(f"  {name:5} = {c['gain']:.5f} (Y {c['cb']:+.5f} Cb {c['cr']:+.5f} Cr) {c['offset']:+.2f}   rms {c['rms']} max {c['max']}")
            print(f"  luma black {conversion['lumaBlack']}, zero of Cb {conversion['cbZero']}, of Cr {conversion['crZero']}, LibRaw's white {conversion['libRawWhite']}")
            print(f"  highest luma {record['highestLuma']}, siting {record['siting']}")
            print(f"  blown pixels {record['blownPixels']}, white without a clip {record['shippedUnclippedWhite']}")
            print(f"  darkest groups {record['darkestGroups']}")
            print(f"  raw file {record['rawFileOfTheSameScene']}")

    text = json.dumps(report, indent=2) + "\n"
    if args.check:
        if not REPORT_PATH.exists() or REPORT_PATH.read_text(encoding="utf-8") != text:
            print(f"differs: {REPORT_PATH.relative_to(ROOT)}")
            sys.exit(1)
    else:
        REPORT_PATH.parent.mkdir(parents=True, exist_ok=True)
        REPORT_PATH.write_text(text, encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
