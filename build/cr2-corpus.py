#!/usr/bin/env python3
"""Regenerates the expected values for the CR2 sample corpus from scratch.

Reads tests/Images/Input/Cr2/source.json, fetches the pinned reference tools and the fetched-tier samples
(each checked against its pinned SHA-256), runs the tools, and rewrites tests/Images/Input/Cr2/Expected/<id>.json.
Run it on Windows: the pinned LibRaw build is the vendor's Win64 zip. CI never runs it or the tools.

Only the tools' output is used. The LibRaw archive also holds its source, so only its bin/ folder is extracted.

    python build/cr2-corpus.py [--tools-dir DIR] [--only ID ...] [--check-header]

--check-header only compares each sample's header with source.json and prints the table; it needs no tools.
"""

import argparse
import array
import hashlib
import json
import os
import shutil
import statistics
import struct
import subprocess
import sys
import tempfile
import urllib.request
import zipfile
from collections import namedtuple
from pathlib import Path

LIBRAW_VERSION = "0.22.3"
LIBRAW_URL = f"https://www.libraw.org/data/LibRaw-{LIBRAW_VERSION}-Win64.zip"
# libraw.org publishes no checksum; this is the hash of the archive as first downloaded.
LIBRAW_SHA256 = "4e2213a0b10e32199a30b9114a61376cdb40f94df861262b4a6dca659701276b"

EXIFTOOL_VERSION = "13.67"
EXIFTOOL_URL = f"https://sourceforge.net/projects/exiftool/files/exiftool-{EXIFTOOL_VERSION}_64.zip/download"
# Published at https://exiftool.org/checksums.txt.
EXIFTOOL_SHA256 = "659efe69bd57751854193c1a05d40f09489db82d9b8157ae95754a0c2ff0d182"

ROOT = Path(__file__).resolve().parent.parent
CORPUS = ROOT / "tests" / "Images" / "Input" / "Cr2"
CACHE = ROOT / "tests" / "Images" / "External" / "Cr2" / ".cache"

VOLATILE_EXIF_GROUPS = ("System:", "ExifTool:")


def sha256_of(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for block in iter(lambda: stream.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def download(url, destination, sha256):
    destination.parent.mkdir(parents=True, exist_ok=True)
    temp = destination.with_suffix(destination.suffix + ".tmp")
    request = urllib.request.Request(url, headers={"User-Agent": "cr2-corpus-script"})
    with urllib.request.urlopen(request) as response, open(temp, "wb") as stream:
        shutil.copyfileobj(response, stream)
    actual = sha256_of(temp)
    if actual != sha256:
        temp.unlink()
        raise SystemExit(f"{url} has sha256 {actual}, expected {sha256}")
    temp.replace(destination)


def sample_path(sample):
    if sample["tier"] == "Committed":
        return CORPUS / sample["fileName"]
    return CACHE / cache_name(sample)


def cache_name(sample):
    """The path under CACHE, the same one the test project's TestDataDownloads.GetCachePath builds."""
    return f"{sample['sha256']}/{sample['fileName']}"


def ensure_sample(sample):
    path = sample_path(sample)
    if not path.exists():
        if sample["tier"] == "Committed":
            raise SystemExit(f"{path} is missing; run git lfs pull")
        print(f"fetching {sample['id']}")
        download(sample["url"], path, sample["sha256"])
    elif sha256_of(path) != sample["sha256"]:
        raise SystemExit(f"{path} does not match the sha256 in source.json")
    return path


def ensure_tools(tools_dir):
    tools_dir.mkdir(parents=True, exist_ok=True)

    libraw_dir = tools_dir / f"libraw-{LIBRAW_VERSION}"
    if not libraw_dir.exists():
        archive = tools_dir / f"LibRaw-{LIBRAW_VERSION}-Win64.zip"
        if not archive.exists() or sha256_of(archive) != LIBRAW_SHA256:
            download(LIBRAW_URL, archive, LIBRAW_SHA256)
        with zipfile.ZipFile(archive) as zip_file:
            for member in zip_file.namelist():
                if "/bin/" in member and not member.endswith("/"):
                    target = libraw_dir / member.split("/bin/", 1)[1]
                    target.parent.mkdir(parents=True, exist_ok=True)
                    target.write_bytes(zip_file.read(member))

    exiftool_dir = tools_dir / f"exiftool-{EXIFTOOL_VERSION}"
    if not exiftool_dir.exists():
        archive = tools_dir / f"exiftool-{EXIFTOOL_VERSION}_64.zip"
        if not archive.exists() or sha256_of(archive) != EXIFTOOL_SHA256:
            download(EXIFTOOL_URL, archive, EXIFTOOL_SHA256)
        with zipfile.ZipFile(archive) as zip_file:
            zip_file.extractall(exiftool_dir)
        inner = next(exiftool_dir.iterdir())
        # The "(-k)" build waits for a key press before it exits.
        shutil.copy(inner / "exiftool(-k).exe", inner / "exiftool.exe")

    exiftool = next(exiftool_dir.glob("*/exiftool.exe"))
    unprocessed_raw = libraw_dir / "unprocessed_raw.exe"
    version = subprocess.run([exiftool, "-ver"], capture_output=True, text=True, check=True).stdout.strip()
    if version != EXIFTOOL_VERSION:
        raise SystemExit(f"exiftool reports {version}, expected {EXIFTOOL_VERSION}")
    return exiftool, unprocessed_raw, libraw_dir / "dcraw_emu.exe"


def read_header(path):
    data = path.read_bytes()
    if data[:2] != b"II" or struct.unpack_from("<H", data, 2)[0] != 42 or data[8:10] != b"CR":
        raise SystemExit(f"{path} is not a CR2 file")

    def ifd(offset):
        count = struct.unpack_from("<H", data, offset)[0]
        entries = {}
        for index in range(count):
            tag, kind, n, value = struct.unpack_from("<HHII", data, offset + 2 + index * 12)
            width = {3: 2, 4: 4}.get(kind, 1)
            raw = data[offset + 2 + index * 12 + 8:][:4] if n * width <= 4 else data[value:value + n * width]
            if kind == 3:
                entries[tag] = list(struct.unpack_from(f"<{n}H", raw))
            elif kind == 4:
                entries[tag] = list(struct.unpack_from(f"<{n}I", raw))
        return entries, struct.unpack_from("<I", data, offset + 2 + count * 12)[0]

    # The raw IFD (IFD 3) is named in the CR2 header, and a Dual Pixel RAW file has a second one after it.
    offsets = [struct.unpack_from("<I", data, 12)[0]]
    offset = struct.unpack_from("<I", data, 4)[0]
    while offset:
        entries, following = ifd(offset)
        if offset not in offsets and 0x111 in entries:
            offsets.append(offset)
        offset = following
    lossless = []
    for offset in offsets:
        entries, _ = ifd(offset)
        start = entries[0x111][0]
        if data[start:start + 2] != bytes([0xFF, 0xD8]):
            continue
        position = start + 2
        while position < len(data):
            marker, length = struct.unpack_from(">HH", data, position)
            if marker == 0xFFC3:
                precision, lines, samples, count = struct.unpack_from(">BHHB", data, position + 4)
                components = []
                for index in range(count):
                    _, sampling, _ = struct.unpack_from(">BBB", data, position + 10 + index * 3)
                    components.append([sampling >> 4, sampling & 15])
                lossless.append({
                    "slices": entries.get(0xC640),
                    "precision": precision,
                    "lines": lines,
                    "samplesPerLine": samples,
                    "components": components,
                })
                break
            if marker == 0xFFDA:
                break
            position += 2 + length
    return lossless


def header_facts(path):
    images = read_header(path)
    if not images:
        raise SystemExit(f"{path} has no lossless JPEG image")
    raw = images[0]
    return {
        "slices": raw["slices"],
        "components": len(raw["components"]),
        "bits": raw["precision"],
        "sampling": raw["components"][0],
        "lines": raw["lines"],
        "samplesPerLine": raw["samplesPerLine"],
        "losslessImages": len(images),
    }


def run(command, **kwargs):
    return subprocess.run([str(part) for part in command], capture_output=True, check=True, **kwargs)


RawMosaic = namedtuple("RawMosaic", "width height samples values")


def raw_mosaic(unprocessed_raw, path, work):
    copy = work / "input.cr2"
    shutil.copy(path, copy)
    result = subprocess.run([str(unprocessed_raw), str(copy)], capture_output=True, text=True, cwd=work)
    output = result.stdout + result.stderr
    copy.unlink()

    values = {}
    for line in result.stdout.splitlines():
        if line.startswith("Image size:"):
            width, height = line.split(":")[1].strip().split("x")
            values["activeWidth"], values["activeHeight"] = int(width), int(height)
        elif line.startswith("Margins:"):
            top, left = (int(part.split("=")[1]) for part in line.split(":")[1].split(","))
            values["top"], values["left"] = top, left

    # The tool prints the area before it refuses an sRAW or mRAW file, so the area is known for those too.
    if "left" not in values or "activeWidth" not in values:
        raise SystemExit(f"{Path(unprocessed_raw).name} printed no image area for {path} (exit code {result.returncode}):\n{output.strip()}")

    pgm = work / "input.cr2.pgm"
    if not pgm.exists():
        return RawMosaic(None, None, None, values), output

    width, height, samples = read_netpbm(pgm, b"P5", channels=1)
    pgm.unlink()
    return RawMosaic(width, height, samples, values), output


def read_netpbm(path, expected_magic, channels):
    data = path.read_bytes()
    tokens, position = [], 0
    while len(tokens) < 4:
        while data[position:position + 1].isspace():
            position += 1
        end = position
        while not data[end:end + 1].isspace():
            end += 1
        tokens.append(data[position:end])
        position = end
    position += 1
    magic, width, height, maximum = tokens[0], int(tokens[1]), int(tokens[2]), int(tokens[3])
    if magic != expected_magic or maximum != 65535:
        raise SystemExit(f"unexpected header {tokens} in {path.name}")
    # PGM and PPM store 16-bit samples most significant byte first.
    samples = array.array("H")
    samples.frombytes(data[position:position + width * height * channels * 2])
    if sys.byteorder == "little":
        samples.byteswap()
    return width, height, samples


def auto_maximum_scale(dcraw_emu, path, work):
    """How much brighter LibRaw makes the file by lowering its maximum to the file's own highest sample.

    LibRaw does this by default when that sample is above adjust_maximum_thr (0.75) of the maximum
    (https://www.libraw.org/docs/API-datastruct.html). "-c 0" turns it off. Both runs are linear (-4), so
    the ratio is one constant, taken as the median over samples that are neither dark nor clipped.
    """
    copy = work / "input.cr2"
    shutil.copy(path, copy)
    images = []
    for name, options in (("default.ppm", []), ("off.ppm", ["-c", "0"])):
        run([dcraw_emu, "-w", "-h", "-t", "0", "-4", *options, "-Z", work / name, copy], cwd=work)
        images.append(read_netpbm(work / name, b"P6", channels=3)[2])
        (work / name).unlink()
    copy.unlink()
    ratios = [a / b for a, b in zip(*images) if 4000 < a < 60000 and b > 0]
    return round(statistics.median(ratios), 4)


def spot_positions(width, height, active):
    left, top, active_width, active_height = active
    candidates = [
        (0, 0), (width - 1, 0), (0, height - 1), (width - 1, height - 1),
        (left // 2, height // 2), (width // 2, top // 2),
        (left, top), (left + active_width - 1, top + active_height - 1),
        (left + active_width // 2, top + active_height // 2),
        (left + 1, top + 1),
    ]
    seen = []
    for x, y in candidates:
        if 0 <= x < width and 0 <= y < height and (x, y) not in seen:
            seen.append((x, y))
    return seen


def area_record(values):
    return {"left": values["left"], "top": values["top"], "width": values["activeWidth"], "height": values["activeHeight"]}


def mosaic_record(result):
    if result.samples is None:
        return None
    width, height, samples, values = result.width, result.height, result.samples, result.values
    little = array.array("H", samples)
    if sys.byteorder == "big":
        little.byteswap()
    active = [values["left"], values["top"], values["activeWidth"], values["activeHeight"]]
    return {
        "width": width,
        "height": height,
        "activeArea": area_record(values),
        "maximum": max(samples),
        "minimum": min(samples),
        "sha256": hashlib.sha256(little.tobytes()).hexdigest(),
        "spots": [
            {"x": x, "y": y, "value": samples[y * width + x]}
            for x, y in spot_positions(width, height, active)
        ],
    }


def exif_json(exiftool, path):
    output = run([exiftool, "-j", "-G1", "-a", path]).stdout.decode("utf-8")
    record = json.loads(output)[0]
    return {key: value for key, value in record.items()
            if key != "SourceFile" and not key.startswith(VOLATILE_EXIF_GROUPS)}


def preview_sha256(exiftool, path):
    data = run([exiftool, "-b", "-PreviewImage", path]).stdout
    return hashlib.sha256(data).hexdigest() if data else None


def build_expected(sample, path, tools, work):
    exiftool, unprocessed_raw, dcraw_emu = tools
    mosaic, tool_output = raw_mosaic(unprocessed_raw, path, work)
    record = mosaic_record(mosaic)
    expected = {
        "id": sample["id"],
        "tools": {"libraw": LIBRAW_VERSION, "exiftool": EXIFTOOL_VERSION},
        "mosaic": record,
        "mosaicSkippedReason": None if record else tool_output.strip().splitlines()[-1],
    }
    if not record:
        # A sample with a mosaic has this as mosaic.activeArea.
        expected["imageArea"] = area_record(mosaic.values)
    expected.update({
        "autoMaximumScale": auto_maximum_scale(dcraw_emu, path, work),
        "previewSha256": preview_sha256(exiftool, path),
        "exif": exif_json(exiftool, path),
    })
    return expected


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--tools-dir", type=Path,
                        default=Path(os.environ.get("CR2_TOOLS_DIR", Path(tempfile.gettempdir()) / "cr2-tools")))
    parser.add_argument("--only", nargs="*", default=[])
    parser.add_argument("--check-header", action="store_true")
    args = parser.parse_args()

    manifest = json.loads((CORPUS / "source.json").read_text(encoding="utf-8"))
    samples = [s for s in manifest["samples"] if not args.only or s["id"] in args.only]

    mismatches = 0
    for sample in samples:
        path = ensure_sample(sample)
        facts = header_facts(path)
        recorded = sample["header"]
        expected = {key: recorded.get(key) for key in facts if key in recorded}
        if expected and any(facts[key] != value for key, value in expected.items()):
            mismatches += 1
            print(f"HEADER MISMATCH {sample['id']}: file {facts}, source.json {recorded}")
        elif args.check_header:
            print(f"{sample['id']:28} slices={facts['slices']} components={facts['components']} bits={facts['bits']} "
                  f"sampling={facts['sampling']} {facts['samplesPerLine']}x{facts['lines']} images={facts['losslessImages']}")
    if mismatches:
        raise SystemExit(f"{mismatches} samples disagree with source.json")
    if args.check_header:
        return

    tools = ensure_tools(args.tools_dir)
    expected_dir = CORPUS / "Expected"
    expected_dir.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory() as work:
        for sample in samples:
            path = ensure_sample(sample)
            record = build_expected(sample, path, tools, Path(work))
            text = json.dumps(record, indent=2, ensure_ascii=False) + "\n"
            with open(expected_dir / f"{sample['id']}.json", "w", encoding="utf-8", newline="\n") as stream:
                stream.write(text)
            print(f"wrote {sample['id']}")


if __name__ == "__main__":
    main()
