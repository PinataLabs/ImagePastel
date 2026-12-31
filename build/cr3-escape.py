#!/usr/bin/env python3
"""Counts the zeros and the value bits of the escape code in lossless CR3 files (docs/cr3/crx.md, entries 10 and 11).

The pixels are known from the reference mosaic, so the value S of each code is known before its bits are read. For
the first code of each plane, which needs no adaptive rule, the script counts the zeros and then tries every width
from 1 to 32 for the bits after the one. That count has one zero more, the flag that says that no run starts here
(entry 24). Then the script walks on through the plane, and compares the zeros of each code with S >> K. A plain code
has S >> K zeros, whatever that number is. An escape always has the same number, the one that the first code of its
plane has without the flag.

    python build/cr3-escape.py [--tools-dir DIR] [--rows N] ID ...

It reads the samples and runs LibRaw's program as build/cr3-corpus.py does. --rows N stops each plane after N rows.
"""

import argparse
import importlib.util
import json
import os
import struct
import tempfile
from collections import Counter
from multiprocessing import Pool
from pathlib import Path

spec = importlib.util.spec_from_file_location("cr3_corpus", Path(__file__).resolve().with_name("cr3-corpus.py"))
corpus = importlib.util.module_from_spec(spec)
spec.loader.exec_module(corpus)

# Entries 25 to 27.
J = (0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 9, 10, 11, 12, 13, 14, 15)


def coded_planes(data, track):
    """The bytes of each plane, from the chain of headers (entries 1 to 3), with the plane's corner in the mosaic."""
    position, tile, sizes = track["sampleOffset"], -1, []
    while True:
        marker, size, field = struct.unpack_from(">III", data, position)
        if marker >> 16 not in (0xFF01, 0xFF02, 0xFF03):
            break
        position += 12
        if marker >> 16 == 0xFF01:
            tile += 1
        elif marker >> 16 == 0xFF02:
            sizes.append((tile, field >> 28, size))
    position = track["sampleOffset"] + track["sampleLength"] - sum(size for _, _, size in sizes)
    for tile, plane, size in sizes:
        yield tile * track["cmp1"]["tileWidth"] + (plane & 1), plane >> 1, data[position:position + size]
        position += size


class Bits:
    def __init__(self, data):
        self.data, self.position = data + bytes(16), 0

    def peek(self, count):
        first = self.position >> 3
        window = int.from_bytes(self.data[first:first + 12], "big")
        return window >> (96 - (self.position & 7) - count) & ((1 << count) - 1)

    def read(self, count):
        value = self.peek(count)
        self.position += count
        return value

    def zeros(self):
        """Counts the zeros before the next one, and reads both."""
        count = 64 - self.peek(64).bit_length()
        self.position += count + 1
        return count

    def widths(self, value):
        return [n for n in range(1, 33) if self.peek(n) == value]


def symbol(difference):
    return 2 * difference if difference >= 0 else -2 * difference - 1


def first_code(coded, pixel):
    bits, value = Bits(coded), symbol(pixel - 8192)
    return pixel, value, bits.zeros(), bits.widths(value)


def walk(job):
    """The largest prefix of a plain code, and how often each pair of zeros and width stands for a larger S >> K."""
    coded, rows, escape = job
    bits, k, index = Bits(coded), 0, 0
    largest_plain, smallest_escaped, escapes = 0, None, Counter()
    above = [8192] * len(rows[0])
    for y, row in enumerate(rows):
        last, x = len(row) - 1, 0
        while x <= last:
            b = above[x]
            a, c = (row[x - 1], above[x - 1]) if x else (b, b)
            guess = min(a, b) if c >= max(a, b) else max(a, b) if c <= min(a, b) else a + b - c
            if x < last and a == b == above[x + 1]:
                if bits.read(1):
                    x += 1
                    while x <= last:
                        if not bits.read(1):
                            x += bits.read(J[index])
                            index = max(index - 1, 0)
                            break
                        x += 1 << J[index]
                        index = min(index + 1, 31) if x <= last + 1 else index
                    if x > last:
                        break
                guess = b = above[x]

            value = symbol(row[x] - guess)
            zeros = bits.zeros()
            if zeros == value >> k and zeros != escape and bits.peek(k) == value & ((1 << k) - 1):
                bits.position += k
                largest_plain = max(largest_plain, zeros)
            else:
                widths = bits.widths(value)
                if len(widths) != 1:
                    raise ValueError(f"row {y}, column {x}: {zeros} zeros for {value} >> {k}, and widths {widths}")
                bits.position += widths[0]
                escapes[zeros, widths[0]] += 1
                smallest_escaped = min(value >> k, smallest_escaped or value >> k)

            e = value if y == 0 or x == last else (value >> 1) + abs(above[x + 1] - b)
            k += -1 if e < 1 << k >> 1 else (0, 0, 0, 1, 1, 1, 2)[min(e >> k, 6)]
            x += 1
        above = row
    return largest_plain, smallest_escaped, escapes


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--tools-dir", type=Path, default=Path(os.environ.get("CR3_TOOLS_DIR") or Path(tempfile.gettempdir()) / "cr3-tools"))
    parser.add_argument("--rows", type=int)
    parser.add_argument("ids", nargs="+", metavar="ID")
    arguments = parser.parse_args()

    programs = corpus.ensure_libraw(arguments.tools_dir, corpus.USER_AGENT)
    samples = {s["id"]: s for s in json.loads((corpus.CORPUS / "source.json").read_text(encoding="utf-8"))["samples"]}
    for name in arguments.ids:
        path = corpus.ensure_sample(samples[name])
        data = path.read_bytes()
        track = corpus.raw_tracks(corpus.dump(data))[0]
        with tempfile.TemporaryDirectory() as work:
            mosaic, _ = corpus.raw_mosaic(programs / "unprocessed_raw.exe", path, Path(work))
        width = track["cmp1"]["tileWidth"]

        print(f"{name}: first code of each plane")
        jobs = []
        for left, top, coded in coded_planes(data, track):
            rows = [mosaic.samples[y * mosaic.width + left:y * mosaic.width + left // width * width + width:2].tolist()
                    for y in range(top, mosaic.height, 2)][:arguments.rows]
            pixel, value, zeros, widths = first_code(coded, rows[0][0])
            print(f"  column {left}, row {top}: pixel {pixel}, S {value}, {zeros} zeros with the flag and a one, then S in {widths} bits")
            jobs.append((coded, rows, zeros - 1))

        with Pool() as pool:
            results = pool.map(walk, jobs, chunksize=1)
        escapes = sum((r[2] for r in results), Counter())
        print(f"  all codes: plain codes have up to {max(r[0] for r in results)} zeros;"
              f" escapes stand for S >> K from {min(r[1] for r in results)} up")
        for (zeros, bits), count in sorted(escapes.items()):
            print(f"  {count} escapes of {zeros} zeros and a one, then S in {bits} bits")


if __name__ == "__main__":
    main()
