"""Pins the JPEG 2000 conformance files (ITU-T T.803 | ISO/IEC 15444-4) that the tests download.

Usage: python -I pin.py [openjpeg-data commit]

Lists the files of uclouvain/openjpeg-data at the commit, downloads each one the tests or the fuzzing corpus
need, and writes source.json with the commit and each file's sha256. The files are not committed: their
COPYRIGHT allows use for conformance testing only. Without a commit argument, the one in source.json is
re-pinned.
"""

import hashlib
import json
import pathlib
import re
import sys
import urllib.request

HERE = pathlib.Path(__file__).resolve().parent
REPOSITORY = "uclouvain/openjpeg-data"
FILE_URL = "https://raw.githubusercontent.com/" + REPOSITORY + "/{commit}/{path}"

CONFORMANCE_FILES = re.compile(r"input/conformance/[^/]+")
REFERENCE_PGX = re.compile(r"baseline/conformance/c[01]p[01]_\w+\.pgx")
REFERENCE_TIF = re.compile(r"baseline/conformance/jp2_\d\.tif")
COPYRIGHT = re.compile(r"baseline/conformance/COPYRIGHT")
WANTED = (CONFORMANCE_FILES, REFERENCE_PGX, REFERENCE_TIF, COPYRIGHT)


def is_wanted(path):
    return any(pattern.fullmatch(path) for pattern in WANTED)


def fetch(url):
    request = urllib.request.Request(url, headers={"User-Agent": "pin.py"})
    with urllib.request.urlopen(request) as response:
        return response.read()


def main():
    source = HERE / "source.json"
    commit = sys.argv[1] if len(sys.argv) > 1 else json.loads(source.read_text())["commit"]
    tree = json.loads(fetch(f"https://api.github.com/repos/{REPOSITORY}/git/trees/{commit}?recursive=1"))
    if tree.get("truncated"):
        sys.exit("The tree listing is truncated.")

    files = {}
    for entry in tree["tree"]:
        path = entry["path"]
        if entry["type"] == "blob" and is_wanted(path):
            files[path] = hashlib.sha256(fetch(FILE_URL.format(commit=commit, path=path))).hexdigest()
            print(path, files[path])

    pinned = {"repository": "https://github.com/" + REPOSITORY, "commit": commit, "fileUrl": FILE_URL, "files": dict(sorted(files.items()))}
    source.write_text(json.dumps(pinned, indent=2) + "\n", newline="\n")


if __name__ == "__main__":
    main()
