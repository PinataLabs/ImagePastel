import array
import hashlib
import json
import shutil
import statistics
import subprocess
import sys
import urllib.request
import zipfile
from collections import namedtuple
from pathlib import Path

EXIFTOOL_VERSION = "13.67"
EXIFTOOL_URL = f"https://sourceforge.net/projects/exiftool/files/exiftool-{EXIFTOOL_VERSION}_64.zip/download"
# From https://exiftool.org/checksums.txt, which lists only the current version.
EXIFTOOL_SHA256 = "659efe69bd57751854193c1a05d40f09489db82d9b8157ae95754a0c2ff0d182"

LIBRAW_VERSION = "0.22.3"
LIBRAW_URL = f"https://www.libraw.org/data/LibRaw-{LIBRAW_VERSION}-Win64.zip"
# libraw.org publishes no checksum; this is the hash of the archive as first downloaded.
LIBRAW_SHA256 = "4e2213a0b10e32199a30b9114a61376cdb40f94df861262b4a6dca659701276b"

VOLATILE_EXIF_GROUPS = ("System", "ExifTool")


def sha256_of(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for block in iter(lambda: stream.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def download(url, destination, sha256, user_agent):
    destination.parent.mkdir(parents=True, exist_ok=True)
    temp = destination.with_suffix(destination.suffix + ".tmp")
    request = urllib.request.Request(url, headers={"User-Agent": user_agent})
    with urllib.request.urlopen(request) as response, open(temp, "wb") as stream:
        shutil.copyfileobj(response, stream)
    actual = sha256_of(temp)
    if actual != sha256:
        temp.unlink()
        raise SystemExit(f"{url} has sha256 {actual}, expected {sha256}")
    temp.replace(destination)


def run(command, **kwargs):
    return subprocess.run([str(part) for part in command], capture_output=True, check=True, **kwargs)


def ensure_exiftool(tools_dir, user_agent):
    tools_dir.mkdir(parents=True, exist_ok=True)

    exiftool_dir = tools_dir / f"exiftool-{EXIFTOOL_VERSION}"
    if not exiftool_dir.exists():
        archive = tools_dir / f"exiftool-{EXIFTOOL_VERSION}_64.zip"
        if not archive.exists() or sha256_of(archive) != EXIFTOOL_SHA256:
            download(EXIFTOOL_URL, archive, EXIFTOOL_SHA256, user_agent)
        with zipfile.ZipFile(archive) as zip_file:
            zip_file.extractall(exiftool_dir)
        inner = next(exiftool_dir.iterdir())
        # The "(-k)" build waits for a key press before it exits.
        shutil.copy(inner / "exiftool(-k).exe", inner / "exiftool.exe")

    exiftool = next(exiftool_dir.glob("*/exiftool.exe"))
    version = run([exiftool, "-ver"], text=True).stdout.strip()
    if version != EXIFTOOL_VERSION:
        raise SystemExit(f"exiftool reports {version}, expected {EXIFTOOL_VERSION}")
    return exiftool


def exif_record(exiftool, path, *options):
    output = run([exiftool, "-j", "-a", *options, path]).stdout.decode("utf-8")
    record = json.loads(output)[0]
    return {key: value for key, value in record.items()
            if key != "SourceFile" and not set(key.split(":")[:-1]) & set(VOLATILE_EXIF_GROUPS)}


def ensure_libraw(tools_dir, user_agent):
    """The folder of LibRaw's programs. The archive also holds its source, so only its bin/ folder is extracted."""
    tools_dir.mkdir(parents=True, exist_ok=True)

    libraw_dir = tools_dir / f"libraw-{LIBRAW_VERSION}"
    if not libraw_dir.exists():
        archive = tools_dir / f"LibRaw-{LIBRAW_VERSION}-Win64.zip"
        if not archive.exists() or sha256_of(archive) != LIBRAW_SHA256:
            download(LIBRAW_URL, archive, LIBRAW_SHA256, user_agent)
        with zipfile.ZipFile(archive) as zip_file:
            for member in zip_file.namelist():
                if "/bin/" in member and not member.endswith("/"):
                    target = libraw_dir / member.split("/bin/", 1)[1]
                    target.parent.mkdir(parents=True, exist_ok=True)
                    target.write_bytes(zip_file.read(member))
    return libraw_dir


RawMosaic = namedtuple("RawMosaic", "width height samples values")


def raw_mosaic(unprocessed_raw, path, work, image=0):
    """The mosaic of an image of the file, counted from 0, and what the tool printed."""
    copy = work / f"input{Path(path).suffix}"
    shutil.copy(path, copy)
    result = subprocess.run([str(unprocessed_raw), "-s", str(image), str(copy)], capture_output=True, text=True, cwd=work)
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

    pgm = work / (f"{copy.name}-{image}.pgm" if image else f"{copy.name}.pgm")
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


def mosaic_sha256(samples):
    """The hash of the samples as 16-bit little-endian values, row by row."""
    little = array.array("H", samples)
    if sys.byteorder == "big":
        little.byteswap()
    return hashlib.sha256(little.tobytes()).hexdigest()


def area_record(values):
    """The area of LibRaw's image in the whole sensor, from the values of raw_mosaic."""
    return {"left": values["left"], "top": values["top"], "width": values["activeWidth"], "height": values["activeHeight"]}


def auto_maximum_scale(dcraw_emu, path, work):
    """How much brighter LibRaw makes the file by lowering its maximum to the file's own highest sample.

    LibRaw does this by default when that sample is above adjust_maximum_thr (0.75) of the maximum
    (https://www.libraw.org/docs/API-datastruct.html). "-c 0" turns it off. Both runs are linear (-4), so
    the ratio is one constant, taken as the median over samples that are neither dark nor clipped.
    """
    copy = work / f"input{Path(path).suffix}"
    shutil.copy(path, copy)
    images = []
    for name, options in (("default.ppm", []), ("off.ppm", ["-c", "0"])):
        run([dcraw_emu, "-w", "-h", "-t", "0", "-4", *options, "-Z", work / name, copy], cwd=work)
        images.append(read_netpbm(work / name, b"P6", channels=3)[2])
        (work / name).unlink()
    copy.unlink()
    ratios = [a / b for a, b in zip(*images) if 4000 < a < 60000 and b > 0]
    return round(statistics.median(ratios), 4)
