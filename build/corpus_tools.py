import hashlib
import json
import shutil
import subprocess
import urllib.request
import zipfile

EXIFTOOL_VERSION = "13.67"
EXIFTOOL_URL = f"https://sourceforge.net/projects/exiftool/files/exiftool-{EXIFTOOL_VERSION}_64.zip/download"
# From https://exiftool.org/checksums.txt, which lists only the current version.
EXIFTOOL_SHA256 = "659efe69bd57751854193c1a05d40f09489db82d9b8157ae95754a0c2ff0d182"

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
