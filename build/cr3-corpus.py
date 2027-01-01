#!/usr/bin/env python3
"""Regenerates the expected values for the CR3 sample corpus from scratch.

Reads tests/Images/Input/Cr3/source.json, fetches the pinned ExifTool and LibRaw and the fetched-tier samples
(each checked against its pinned SHA-256), and rewrites tests/Images/Input/Cr3/Expected/<id>.json from the
output of both tools and this script's own dump of the file's boxes. Run it on Windows: the pinned LibRaw build
is the vendor's Win64 zip. CI never runs it or the tools. Of LibRaw, only the output of its programs is used.

    python build/cr3-corpus.py [--tools-dir DIR] [--only ID ...] [--check-boxes]

--check-boxes only compares each sample's boxes with source.json and prints the table; it needs no tool.
CR3_CORPUS_DIR, if set, is the folder for the fetched samples instead of the test cache.

Box layout: ISO/IEC 14496-12 for the generic boxes; the prose of
https://github.com/lclevy/canon_cr3/blob/master/readme.md and https://exiftool.org/TagNames/Canon.html for
Canon's own. No decoder source was read (docs/adr/0008-cr3-from-public-docs-preview-first.md).
"""

import argparse
import hashlib
import json
import os
import re
import struct
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from corpus_tools import (  # noqa: E402
    EXIFTOOL_VERSION, LIBRAW_VERSION, area_record, auto_maximum_scale, download, ensure_exiftool, ensure_libraw,
    exif_record, mosaic_sha256, raw_mosaic, run, sha256_of)

ROOT = Path(__file__).resolve().parent.parent
CORPUS = ROOT / "tests" / "Images" / "Input" / "Cr3"
CACHE = Path(os.environ.get("CR3_CORPUS_DIR") or ROOT / "tests" / "Images" / "External" / "Cr3" / ".cache")
USER_AGENT = "cr3-corpus-script"

CANON_UUID = bytes.fromhex("85c0b687820f11e08111f4ce462b6a48")
XMP_UUID = bytes.fromhex("be7acfcb97a942e89c71999491e3afac")
PREVIEW_UUID = bytes.fromhex("eaf42b5e1c984b88b9fbb7dc406e4d16")

CFA_LAYOUTS = ("RGGB", "GRBG", "GBRG", "BGGR")


def ensure_sample(sample):
    if sample["tier"] == "Committed":
        path = CORPUS / sample["fileName"]
    else:
        # The path the test project's TestDataDownloads.GetCachePath builds.
        path = CACHE / sample["sha256"] / sample["fileName"]
    if not path.exists():
        if sample["tier"] == "Committed":
            raise SystemExit(f"{path} is missing; run git lfs pull")
        print(f"fetching {sample['id']}")
        download(sample["url"], path, sample["sha256"], USER_AGENT)
    elif sha256_of(path) != sample["sha256"]:
        raise SystemExit(f"{path} does not match the sha256 in source.json")
    return path


def boxes(data, start, end):
    while start + 8 <= end:
        size, kind = struct.unpack_from(">I4s", data, start)
        header = 8
        if size == 1:
            size, header = struct.unpack_from(">Q", data, start + 8)[0], 16
        elif size == 0:
            size = end - start
        if size < header or start + size > end:
            raise SystemExit(f"box {kind!r} at {start} has size {size}")
        yield kind.decode("latin-1"), start + header, start + size
        start += size


def children(data, start, end):
    return {kind: (first, last) for kind, first, last in boxes(data, start, end)}


def descend(data, span, *path):
    for kind in path:
        span = children(data, *span)[kind]
    return span


def record_of(data):
    return {"length": len(data), "sha256": hashlib.sha256(data).hexdigest()}


def jpeg_size(data):
    position = 2
    while position + 4 <= len(data):
        marker, length = struct.unpack_from(">HH", data, position)
        if 0xFFC0 <= marker <= 0xFFC3:
            height, width = struct.unpack_from(">HH", data, position + 5)
            return width, height
        position += 2 + length
    raise SystemExit("a JPEG preview has no frame header")


def image_record(codec, data, width, height):
    if codec == "jpeg":
        if data[:2] != b"\xff\xd8":
            raise SystemExit("a preview that should be JPEG does not start with SOI")
        frame = jpeg_size(data)
        if frame != (width, height):
            raise SystemExit(f"JPEG frame {frame} differs from its box, {width}x{height}")
    return {"codec": codec, "width": width, "height": height, **record_of(data)}


def small_preview(data, start, is_thumbnail):
    """A THMB or PRVW payload. A version 1 box holds HEVC and, for THMB, the layout of PRVW."""
    version = data[start]
    if is_thumbnail and version == 0:
        width, height, length = struct.unpack_from(">HHI", data, start + 4)
    else:
        width, height, length = struct.unpack_from(">HH2xI", data, start + 6)
    first = start + 16
    return image_record("hevc" if version else "jpeg", data[first:first + length], width, height)


def rect(values):
    left, top, right, bottom = values
    return {"left": left, "top": top, "right": right, "bottom": bottom}


def cmp1_record(data, start):
    # The offsets of ExifTool's CMP1 table, counted from the payload.
    version, width, height, tile_width, tile_height, bits, planes_cfa, encoding_levels = struct.unpack_from(
        ">H2xIIIIBBB", data, start + 4)
    return {
        "version": version,
        "width": width,
        "height": height,
        "tileWidth": tile_width,
        "tileHeight": tile_height,
        "tileColumns": -(-width // tile_width),
        "tileRows": -(-height // tile_height),
        "bitsPerSample": bits,
        "planes": planes_cfa >> 4,
        "cfaLayout": CFA_LAYOUTS[planes_cfa & 15],
        "encodingType": encoding_levels >> 4,
        "waveletLevels": encoding_levels & 15,
    }


def iad1_record(data, start, end):
    values = struct.unpack_from(f">{(end - start) // 2}H", data, start)
    record = {"width": values[2], "height": values[3]}
    # Only the full-size form, flag 2, names the sensor's areas.
    if values[5] == 2:
        record.update({
            "crop": rect(values[8:12]),
            "leftOpticalBlack": rect(values[12:16]),
            "topOpticalBlack": rect(values[16:20]),
            "activeArea": rect(values[20:24]),
        })
    return record


def track_record(data, span):
    media = descend(data, span, "mdia")
    handler_start = descend(data, media, "hdlr")[0]
    table = descend(data, media, "minf", "stbl")
    tables = children(data, *table)

    sizes = tables["stsz"][0]
    uniform, count = struct.unpack_from(">II", data, sizes + 4)
    if count != 1:
        raise SystemExit(f"a track has {count} samples")
    length = uniform or struct.unpack_from(">I", data, sizes + 12)[0]
    offset = struct.unpack_from(">Q", data, tables["co64"][0] + 8)[0]

    # A sample description box holds a version, flags and a count before its entries.
    descriptions = tables["stsd"]
    (kind, start, end), = boxes(data, descriptions[0] + 8, descriptions[1])
    record = {
        "handler": data[handler_start + 8:handler_start + 12].decode("latin-1"),
        "entry": kind,
        "codec": "ctmd",
        "sampleOffset": offset,
        "sampleLength": length,
    }
    if kind != "CRAW":
        return record

    record["width"], record["height"] = struct.unpack_from(">HH", data, start + 24)
    # A CRAW sample entry has 82 bytes of fields before its child boxes.
    entry = children(data, start + 82, end)
    if "CMP1" in entry:
        record["codec"] = "crx"
        record["cmp1"] = cmp1_record(data, entry["CMP1"][0])
        cdi1 = entry["CDI1"]
        record["iad1"] = iad1_record(data, *descend(data, (cdi1[0] + 4, cdi1[1]), "IAD1"))
    elif "JPEG" in entry:
        record["codec"] = "jpeg"
    elif "HEVC" in entry:
        record["codec"] = "hevc"
    else:
        raise SystemExit(f"a CRAW entry has the unknown children {sorted(entry)}")
    return record


def ctmd_records(data, offset, length):
    records, position = [], offset
    while position < offset + length:
        size, kind = struct.unpack_from("<IH", data, position)
        if size < 12 or position + size > offset + length:
            raise SystemExit(f"a CTMD record at {position} has size {size}")
        record = {"type": kind, "length": size}
        if kind in (7, 8, 9):
            tags, inner = [], position + 12
            while inner + 8 <= position + size:
                inner_size, tag = struct.unpack_from("<II", data, inner)
                if inner_size < 8:
                    raise SystemExit(f"a CTMD block at {inner} has size {inner_size}")
                tags.append(f"0x{tag:04x}")
                inner += inner_size
            record["tags"] = tags
        records.append(record)
        position += size
    return records


def dump(data):
    top = list(boxes(data, 0, len(data)))
    kind, start, _ = top[0]
    if kind != "ftyp":
        raise SystemExit("the file does not start with ftyp")
    brand = data[start:start + 4].decode("latin-1")

    moov = next((first, last) for kind, first, last in top if kind == "moov")
    tracks, canon, xmp, preview = [], None, None, None
    for kind, first, last in boxes(data, *moov):
        if kind == "uuid" and data[first:first + 16] == CANON_UUID:
            canon = children(data, first + 16, last)
        elif kind == "trak":
            tracks.append(track_record(data, (first, last)))
    for kind, first, last in top:
        if kind == "uuid" and data[first:first + 16] == XMP_UUID:
            xmp = record_of(data[first + 16:last])
        elif kind == "uuid" and data[first:first + 16] == PREVIEW_UUID:
            # 8 bytes separate the uuid from the PRVW box.
            preview = descend(data, (first + 24, last), "PRVW")

    ctmd = next(t for t in tracks if t["codec"] == "ctmd")
    full = tracks[0]
    if full["codec"] not in ("jpeg", "hevc"):
        raise SystemExit("the first track is not the full-size picture")
    picture = data[full["sampleOffset"]:full["sampleOffset"] + full["sampleLength"]]
    return {
        "boxes": {
            "majorBrand": brand,
            "compressorVersion": data[slice(*canon["CNCV"])].rstrip(b"\0").decode("ascii"),
            "tracks": tracks,
            "xmp": xmp,
            "cmtLengths": {name: canon[name][1] - canon[name][0] for name in ("CMT1", "CMT2", "CMT3", "CMT4")},
            "ctmd": ctmd_records(data, ctmd["sampleOffset"], ctmd["sampleLength"]),
        },
        "previews": {
            "fullSize": image_record(full["codec"], picture, full["width"], full["height"]),
            "preview": small_preview(data, preview[0], is_thumbnail=False),
            "thumbnail": small_preview(data, canon["THMB"][0], is_thumbnail=True),
        },
    }


def raw_tracks(dumped):
    """The full-size raw images: one, or two for a Dual Pixel RAW file."""
    raws = [t for t in dumped["boxes"]["tracks"] if t["codec"] == "crx"]
    largest = max(t["cmp1"]["width"] * t["cmp1"]["height"] for t in raws)
    return [t for t in raws if t["cmp1"]["width"] * t["cmp1"]["height"] == largest]


def variant_of(dumped):
    raws = raw_tracks(dumped)
    return {
        "kind": "CRaw" if raws[0]["cmp1"]["waveletLevels"] else "Raw",
        "dpr": len(raws) == 2,
        "hdrPq": dumped["previews"]["fullSize"]["codec"] == "hevc",
    }


def one_value(record, name):
    found = [value for key, value in record.items() if key.split(":")[-1] == name]
    if not found or any(value != found[0] for value in found):
        raise SystemExit(f"expected one value of {name}, got {found}")
    return found[0]


def numbers(value):
    return [int(part) for part in str(value).split()]


def numeric_exif_values(exiftool, path):
    record = exif_record(exiftool, path, "-n", "-ee", "-G3:1")
    borders = {side: record[f"Canon:Sensor{side}Border"] for side in ("Left", "Top", "Right", "Bottom")}
    return {
        "make": record["IFD0:Make"],
        "model": record["IFD0:Model"],
        "orientation": record["IFD0:Orientation"],
        "dateTimeOriginal": record["ExifIFD:DateTimeOriginal"],
        "exposureTime": record["ExifIFD:ExposureTime"],
        "fNumber": record["ExifIFD:FNumber"],
        "iso": record["ExifIFD:ISO"],
        "focalLength": record["ExifIFD:FocalLength"],
        "sensorInfo": {
            "width": record["Canon:SensorWidth"],
            "height": record["Canon:SensorHeight"],
            **{key.lower(): value for key, value in borders.items()},
        },
        "colorDataVersion": one_value(record, "ColorDataVersion"),
        "asShotRggb": numbers(one_value(record, "WB_RGGBLevelsAsShot")),
        "blackLevels": numbers(one_value(record, "PerChannelBlackLevel")),
        "normalWhiteLevel": one_value(record, "NormalWhiteLevel"),
        "specularWhiteLevel": one_value(record, "SpecularWhiteLevel"),
    }


def printed_exif(exiftool, path):
    record = exif_record(exiftool, path, "-ee", "-G3:1")
    # ExifTool shifts the QuickTime dates into the time zone of the machine that runs it.
    return {key: value for key, value in record.items()
            if not (re.match(r"(QuickTime|Track\d+):", key) and key.endswith("Date"))}


def add_exiftool_extractions(exiftool, path, previews):
    data = path.read_bytes()
    for name, tag in (("fullSize", "JpgFromRaw"), ("preview", "PreviewImage"), ("thumbnail", "ThumbnailImage")):
        record = previews[name]
        if record["codec"] != "jpeg":
            record["exiftool"] = None
            continue
        extracted = run([exiftool, "-b", "-ee", f"-{tag}", path]).stdout
        # ExifTool returns the rest of a PRVW or THMB box, a few bytes past the length the box names.
        own = extracted[:record["length"]]
        if extracted not in data or hashlib.sha256(own).hexdigest() != record["sha256"]:
            raise SystemExit(f"{path}: ExifTool's {tag} differs from the {name} box")
        if name == "fullSize" and len(extracted) != record["length"]:
            raise SystemExit(f"{path}: ExifTool's {tag} is not the whole first sample")
        record["exiftool"] = {"tag": tag, **record_of(extracted)}


def mosaic_record(libraw_dir, path, cmp1, image=0):
    """The mosaic of an image of the file, with no black level subtracted and no crop, and the area of the image."""
    with tempfile.TemporaryDirectory() as work:
        mosaic, output = raw_mosaic(libraw_dir / "unprocessed_raw.exe", path, Path(work), image)
    if (mosaic.width, mosaic.height) != (cmp1["width"], cmp1["height"]):
        raise SystemExit(f"{path}: LibRaw's mosaic is {mosaic.width}x{mosaic.height}\n{output}")
    return {
        "width": mosaic.width,
        "height": mosaic.height,
        "minimum": min(mosaic.samples),
        "maximum": max(mosaic.samples),
        "sha256": mosaic_sha256(mosaic.samples),
    }, area_record(mosaic.values)


def replace_once(data, old, new):
    if data.count(old) != 1:
        raise SystemExit(f"{old.hex()} occurs {data.count(old)} times in the movie box")
    return data.replace(old, new)


def small_mosaic_record(libraw_dir, path, dumped):
    """The mosaic of the small raw image. LibRaw decodes the largest image only, so this gives the program a copy of
    the file in which the track of the large image names the small one."""
    small, large = (t for t in dumped["boxes"]["tracks"] if t["codec"] == "crx")
    data = path.read_bytes()
    start, end = next((first, last) for kind, first, last in boxes(data, 0, len(data)) if kind == "moov")
    movie = data[start:end]

    def header(track):
        cmp1 = track["cmp1"]
        at = movie.index(struct.pack(">IIII", *(cmp1[key] for key in ("width", "height", "tileWidth", "tileHeight"))))
        return movie[at - 8:at + 44]

    changed = replace_once(movie, header(large), header(small))
    changed = replace_once(changed, struct.pack(">Q", large["sampleOffset"]), struct.pack(">Q", small["sampleOffset"]))
    changed = replace_once(changed, struct.pack(">I", large["sampleLength"]), struct.pack(">I", small["sampleLength"]))
    with tempfile.TemporaryDirectory() as work:
        copy = Path(work) / "small.cr3"
        copy.write_bytes(data[:start] + changed + data[end:])
        return mosaic_record(libraw_dir, copy, small["cmp1"])[0]


def libraw_records(libraw_dir, path, dumped):
    """The mosaics, and what the comparison with LibRaw's developed image needs. The library develops lossless files
    only. The first image of a Dual Pixel file is the normal picture."""
    raws = raw_tracks(dumped)
    mosaic, area = mosaic_record(libraw_dir, path, raws[0]["cmp1"])
    if not raws[0]["cmp1"]["waveletLevels"]:
        with tempfile.TemporaryDirectory() as work:
            scale = auto_maximum_scale(libraw_dir / "dcraw_emu.exe", path, Path(work))
        return {"mosaic": mosaic, "libRawDevelopment": {"area": area, "autoMaximumScale": scale}}
    if len(raws) == 2:
        other = {"secondMosaic": mosaic_record(libraw_dir, path, raws[1]["cmp1"], 1)[0]}
    else:
        other = {"smallMosaic": small_mosaic_record(libraw_dir, path, dumped)}
    return {"mosaic": mosaic, **other, "libRawDevelopment": None}


def build_expected(sample, path, exiftool, libraw_dir):
    dumped = dump(path.read_bytes())
    add_exiftool_extractions(exiftool, path, dumped["previews"])
    values = numeric_exif_values(exiftool, path)
    sensor = values["sensorInfo"]
    return {
        "id": sample["id"],
        "tools": {"exiftool": EXIFTOOL_VERSION, "libraw": LIBRAW_VERSION},
        "activeArea": {
            "left": sensor["left"],
            "top": sensor["top"],
            "width": sensor["right"] - sensor["left"] + 1,
            "height": sensor["bottom"] - sensor["top"] + 1,
        },
        "values": values,
        "boxes": dumped["boxes"],
        **libraw_records(libraw_dir, path, dumped),
        "previews": dumped["previews"],
        "exif": printed_exif(exiftool, path),
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--tools-dir", type=Path,
                        default=Path(os.environ.get("CR3_TOOLS_DIR", Path(tempfile.gettempdir()) / "cr3-tools")))
    parser.add_argument("--only", nargs="*", default=[])
    parser.add_argument("--check-boxes", action="store_true")
    args = parser.parse_args()

    manifest = json.loads((CORPUS / "source.json").read_text(encoding="utf-8"))
    samples = [s for s in manifest["samples"] if not args.only or s["id"] in args.only]

    mismatches = 0
    for sample in samples:
        dumped = dump(ensure_sample(sample).read_bytes())
        variant = variant_of(dumped)
        if variant != sample["variant"]:
            mismatches += 1
            print(f"VARIANT MISMATCH {sample['id']}: file {variant}, source.json {sample['variant']}")
        elif args.check_boxes:
            cmp1 = raw_tracks(dumped)[0]["cmp1"]
            print(f"{sample['id']:28} {variant['kind']:4} version=0x{cmp1['version']:03x} "
                  f"levels={cmp1['waveletLevels']} bits={cmp1['bitsPerSample']} {cmp1['width']}x{cmp1['height']} "
                  f"tiles={cmp1['tileColumns']}x{cmp1['tileRows']} dpr={variant['dpr']} hdrPq={variant['hdrPq']} "
                  f"{dumped['boxes']['compressorVersion']}")
    if mismatches:
        raise SystemExit(f"{mismatches} samples disagree with source.json")
    if args.check_boxes:
        return

    exiftool = ensure_exiftool(args.tools_dir, USER_AGENT)
    libraw_dir = ensure_libraw(args.tools_dir, USER_AGENT)
    expected_dir = CORPUS / "Expected"
    expected_dir.mkdir(exist_ok=True)
    for sample in samples:
        record = build_expected(sample, ensure_sample(sample), exiftool, libraw_dir)
        text = json.dumps(record, indent=2, ensure_ascii=False) + "\n"
        with open(expected_dir / f"{sample['id']}.json", "w", encoding="utf-8", newline="\n") as stream:
            stream.write(text)
        print(f"wrote {sample['id']}")


if __name__ == "__main__":
    main()
