#!/usr/bin/env python3
"""Fits the CR2 camera colour matrices from rawtoaces-data. See build/cr2-colour-matrices.md for the method.

    python build/cr2-colour-matrices.py            # fetch the pinned inputs, rewrite the generated files
    python build/cr2-colour-matrices.py --check    # fetch, refit, fail if the committed files differ

Standard library only. Run it by hand: CI never runs it.
"""

import argparse
import hashlib
import json
import math
import shutil
import sys
import urllib.request
from pathlib import Path

RAWTOACES_COMMIT = "e9b8503cf8a0641f40e5345d9757bde60c15f423"
RAWTOACES_URL = f"https://raw.githubusercontent.com/AcademySoftwareFoundation/rawtoaces-data/{RAWTOACES_COMMIT}/"
CIE_URL = "https://files.cie.co.at/Publications-datasets/"

# path or file name -> (url, SHA-256)
TRAINING = ("data/training/training_spectral.json", "1b63cc85f7cf521bf80450fc60172a424a551cc690fdb05313b2cfa7aaa66da1")
CIE_CMF = ("CIE_xyz_1931_2deg.csv", "fa663e3535a7e0763a745993a1f0a192eb0275ac46ad2d1befd7626841e713c1")
CIE_D65 = ("CIE_std_illum_D65.csv", "e76f210bffff3d552ef7113025da5f325d5dfec200dd4b878b1a2f3a507032cb")

# canonical model -> (rawtoaces-data file, SHA-256). The canonical name is the Exif Model without "Canon ".
CAMERAS = {
    "EOS 400D": ("Canon_Digital_Rebel_XTi_380_780_5.json", "ea37526e815170e836bc920f7967266cef384ef831dd11fc0c992aff59561783"),
    "EOS 5D": ("Canon_EOS_5D_380_780_5.json", "cbb73ad5103aeb9a5f182b56c14e665af3036de02ad8493207d94085bb067d1d"),
    "EOS 5D Mark II": ("Canon_EOS_5D_Mark_II_380_780_5.json", "3dd2394e07f00c3fff51de631394ff67b4b72463657f4383ac14855969b93c14"),
    "EOS 5D Mark III": ("Canon_EOS_5D_Mark_III_380_780_5.json", "d8f9db387399dd6611edf5d1660764cf7b78f402e0a9bb68eeea9cdc64628e88"),
    "EOS 5D Mark IV": ("Canon_EOS_5D_Mark_IV_380_780_5.json", "c3d5bc6a271fa2d0270386e27aa5dcf258c64223322a1730b03815497375be29"),
    "EOS 5DS": ("Canon_EOS_5DS_380_780_5.json", "f624c3a2b90d4986070939c9d2ee3ed4d61100e123724e3090a5024dee533091"),
    "EOS-1Ds Mark II": ("Canon_EOS-1Ds_Mark_II_380_780_5.json", "f2b356ba91c51bd570db478f4dfce8d4a951b3cb8ff0dc8a539ee75a17436e1f"),
    "EOS-1Ds Mark III": ("Canon_EOS-1Ds_Mark_III_380_780_5.json", "337420bff14a676aec6ffe7378e083fc22d1cf01237236cb3bd66ca7c8f2fe7a"),
    "EOS-1D X Mark II": ("Canon_EOS-1D_X_Mark_II_380_780_5.json", "719e12a54d7eb467351ea166401d9a76c2a4faa0c31ae08d53ab18648d61f0a2"),
    "EOS 600D": ("Canon_EOS_600D_380_780_5.json", "9a4700eb7228c7731bcb4e92a3dae75a510dbbf1308d7f6fcb8ec7199e3d1adc"),
    "EOS 100D": ("Canon_EOS_100D_380_780_5.json", "a6a160d617f531430df9ee0d18dc7c84613a953a89f94e90e4b32c665fe898b9"),
    "EOS 200D": ("Canon_EOS_200D_380_780_5.json", "f9aaa157bf8c1499990b0c56f4f78636da650b6f4ef3fbfc6fd2a02daf7bcebc"),
    "EOS M": ("Canon_EOS_M_380_780_5.json", "ceb7015727f88e13bcb486e688c1aefa5c7eae1e24fc0873c84d03f23a096686"),
    "PowerShot S90": ("Canon_PowerShot_S90_380_780_5.json", "30da0d87505d58f63df9f165fca4b4d76aefc9c77b3a07fc97a872a3d273c5fa"),
}

WAVELENGTHS = list(range(380, 781, 5))
WHITE_X, WHITE_Y = 0.3127, 0.3290  # the D65 white R1's developer maps a neutral to
WHITE = (WHITE_X / WHITE_Y, 1.0, (1 - WHITE_X - WHITE_Y) / WHITE_Y)

ROOT = Path(__file__).resolve().parent.parent
CACHE = ROOT / "tests" / "Images" / "External" / "Cr2" / ".cache" / "colour-matrices"
TABLE_PATH = ROOT / "src" / "ImagePastel" / "Formats" / "Cr2" / "Cr2ColorMatrixTable.Data.cs"
PATCHES_PATH = ROOT / "tests" / "Images" / "Input" / "Cr2" / "ColourMatrices" / "training-patches.json"
REPORT_PATH = ROOT / "tests" / "Images" / "Input" / "Cr2" / "ColourMatrices" / "fit-report.json"


def fetch(url, name, sha256):
    path = CACHE / name.replace("/", "__")
    if not path.exists():
        path.parent.mkdir(parents=True, exist_ok=True)
        request = urllib.request.Request(url, headers={"User-Agent": "cr2-colour-matrices-script"})
        with urllib.request.urlopen(request) as response, open(path.with_suffix(".tmp"), "wb") as stream:
            shutil.copyfileobj(response, stream)
        path.with_suffix(".tmp").replace(path)
    actual = hashlib.sha256(path.read_bytes()).hexdigest()
    if actual != sha256:
        path.unlink()
        sys.exit(f"{name}: SHA-256 {actual} does not match the pinned {sha256}")
    return path


def read_spectral(path, columns):
    """Reads a rawtoaces-data spectral file as {wavelength: [values]}, checking the columns."""
    document = json.loads(path.read_text(encoding="utf-8"))
    data = document["spectral_data"]
    if document["header"]["license"] != "Apache-2.0":
        sys.exit(f"{path.name}: licence is not Apache-2.0")
    if columns is not None and data["index"]["main"] != columns:
        sys.exit(f"{path.name}: unexpected columns")
    table = {int(k): v for k, v in data["data"]["main"].items()}
    for wavelength in WAVELENGTHS:
        if wavelength not in table:
            sys.exit(f"{path.name}: no {wavelength} nm")
    return table, document["header"]


def read_cie(path):
    table = {}
    for line in path.read_text(encoding="ascii").splitlines():
        parts = line.split(",")
        table[int(parts[0])] = [float(p) for p in parts[1:]]
    return table


def solve(matrix, vector):
    """Gaussian elimination with partial pivoting."""
    n = len(vector)
    a = [row[:] + [vector[i]] for i, row in enumerate(matrix)]
    for column in range(n):
        pivot = max(range(column, n), key=lambda r: abs(a[r][column]))
        a[column], a[pivot] = a[pivot], a[column]
        for row in range(column + 1, n):
            factor = a[row][column] / a[column][column]
            for k in range(column, n + 1):
                a[row][k] -= factor * a[column][k]
    x = [0.0] * n
    for row in range(n - 1, -1, -1):
        x[row] = (a[row][n] - sum(a[row][k] * x[k] for k in range(row + 1, n))) / a[row][row]
    return x


def xyz_to_lab(xyz):
    def f(t):
        return t ** (1 / 3) if t > 216 / 24389 else (24389 / 27 * t + 16) / 116

    fx, fy, fz = (f(xyz[i] / WHITE[i]) for i in range(3))
    return 116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz)


def delta_e_2000(lab1, lab2):
    """CIEDE2000, Sharma, Wu and Dalal (2005)."""
    l1, a1, b1 = lab1
    l2, a2, b2 = lab2
    c1, c2 = math.hypot(a1, b1), math.hypot(a2, b2)
    c_mean7 = ((c1 + c2) / 2) ** 7
    g = 0.5 * (1 - math.sqrt(c_mean7 / (c_mean7 + 25 ** 7)))
    a1p, a2p = (1 + g) * a1, (1 + g) * a2
    c1p, c2p = math.hypot(a1p, b1), math.hypot(a2p, b2)
    h1p = math.degrees(math.atan2(b1, a1p)) % 360 if (b1 or a1p) else 0.0
    h2p = math.degrees(math.atan2(b2, a2p)) % 360 if (b2 or a2p) else 0.0
    dl, dc = l2 - l1, c2p - c1p
    dh = 0.0
    if c1p * c2p != 0:
        dh = h2p - h1p
        dh -= 360 if dh > 180 else 0
        dh += 360 if dh < -180 else 0
    big_dh = 2 * math.sqrt(c1p * c2p) * math.sin(math.radians(dh / 2))
    lp, cp = (l1 + l2) / 2, (c1p + c2p) / 2
    hp = h1p + h2p
    if c1p * c2p != 0:
        if abs(h1p - h2p) <= 180:
            hp = (h1p + h2p) / 2
        else:
            hp = (h1p + h2p + 360) / 2 if h1p + h2p < 360 else (h1p + h2p - 360) / 2
    t = (1 - 0.17 * math.cos(math.radians(hp - 30)) + 0.24 * math.cos(math.radians(2 * hp))
         + 0.32 * math.cos(math.radians(3 * hp + 6)) - 0.20 * math.cos(math.radians(4 * hp - 63)))
    d_theta = 30 * math.exp(-(((hp - 275) / 25) ** 2))
    cp7 = cp ** 7
    rc = 2 * math.sqrt(cp7 / (cp7 + 25 ** 7))
    sl = 1 + 0.015 * (lp - 50) ** 2 / math.sqrt(20 + (lp - 50) ** 2)
    sc = 1 + 0.045 * cp
    sh = 1 + 0.015 * cp * t
    rt = -math.sin(math.radians(2 * d_theta)) * rc
    return math.sqrt((dl / sl) ** 2 + (dc / sc) ** 2 + (big_dh / sh) ** 2 + rt * (dc / sc) * (big_dh / sh))


def patch_xyz(cmf, d65, reflectances):
    """XYZ of every patch under D65. The perfect reflector has Y = 1, then X and Z are scaled so it lands on WHITE."""
    norm = sum(cmf[w][1] * d65[w][0] for w in WAVELENGTHS)
    white = [sum(cmf[w][i] * d65[w][0] for w in WAVELENGTHS) / norm for i in range(3)]
    gain = [WHITE[i] / white[i] for i in range(3)]
    patches = []
    for p in range(len(reflectances[WAVELENGTHS[0]])):
        patches.append([gain[i] * sum(cmf[w][i] * d65[w][0] * reflectances[w][p] for w in WAVELENGTHS) / norm for i in range(3)])
    return patches


def fit_camera(sensitivity, d65, reflectances, targets):
    """Fits white-balanced camera RGB to XYZ, then returns the matrix on camera RGB scaled so green is 1."""
    white = [sum(sensitivity[w][c] * d65[w][0] for w in WAVELENGTHS) for c in range(3)]
    rgb = [[sum(sensitivity[w][c] * d65[w][0] * reflectances[w][p] for w in WAVELENGTHS) / white[c] for c in range(3)]
           for p in range(len(targets))]

    # Row i of the balanced matrix minimises sum (m . c - t)^2 with m . (1,1,1) = WHITE[i]: the Lagrange system.
    a = [[sum(c[j] * c[k] for c in rgb) for k in range(3)] + [1.0] for j in range(3)] + [[1.0, 1.0, 1.0, 0.0]]
    balanced = []
    for i in range(3):
        b = [sum(t[i] * c[j] for c, t in zip(rgb, targets)) for j in range(3)] + [WHITE[i]]
        balanced.append(solve(a, b)[:3])

    response = [white[c] / white[1] for c in range(3)]
    matrix = [[balanced[i][c] / response[c] for c in range(3)] for i in range(3)]
    return matrix, response, balanced, [[rgb[p][c] * white[c] / white[1] for c in range(3)] for p in range(len(targets))]


def delta_e_stats(matrix, unbalanced_rgb, targets):
    errors = []
    for c, t in zip(unbalanced_rgb, targets):
        predicted = [sum(matrix[i][j] * c[j] for j in range(3)) for i in range(3)]
        errors.append(delta_e_2000(xyz_to_lab(t), xyz_to_lab(predicted)))
    ordered = sorted(errors)
    return {"mean": sum(errors) / len(errors), "p95": ordered[int(0.95 * (len(errors) - 1))], "max": ordered[-1]}


def run():
    train_table, _ = read_spectral(fetch(RAWTOACES_URL + TRAINING[0], TRAINING[0], TRAINING[1]), None)
    cmf = read_cie(fetch(CIE_URL + CIE_CMF[0], CIE_CMF[0], CIE_CMF[1]))
    d65 = read_cie(fetch(CIE_URL + CIE_D65[0], CIE_D65[0], CIE_D65[1]))
    targets = patch_xyz(cmf, d65, train_table)

    models = {}
    for model, (name, sha) in CAMERAS.items():
        table, header = read_spectral(fetch(RAWTOACES_URL + "data/camera/" + name, name, sha), ["R", "G", "B"])
        matrix, response, balanced, rgb = fit_camera(table, d65, train_table, targets)
        models[model] = {"file": name, "matrix": matrix, "response": response, "balanced": balanced, "rgb": rgb,
                         "creator": header.get("document_creator"), "delta_e": delta_e_stats(matrix, rgb, targets)}
    return targets, models


def f32(value):
    return f"{value:.9g}"


def write_table(models):
    lines = [
        "// Copyright (c) PinataLabs.",
        "// Licensed under the Apache License, Version 2.0.",
        "",
        "using PinataLabs.ImagePastel.Formats.Raw;",
        "",
        "namespace PinataLabs.ImagePastel.Formats.Cr2;",
        "",
        "internal static partial class Cr2ColorMatrixTable",
        "{",
        "    /// <summary>",
        "    /// The fitted matrices from camera RGB to XYZ under D65, with the response of a D65 neutral scaled to green = 1.",
        "    /// </summary>",
        "    /// <remarks>",
        "    /// Generated by build/cr2-colour-matrices.py from rawtoaces-data (Apache-2.0), commit " + RAWTOACES_COMMIT + ". Do not edit.",
        "    /// See build/cr2-colour-matrices.md.",
        "    /// </remarks>",
        "    private static readonly Entry[] Entries =",
        "    {",
    ]
    for model, m in models.items():
        values = ", ".join(f32(v) + "f" for row in m["matrix"] for v in row)
        lines.append(f'        new("{model}", new RawColorMatrix({values})),')
    lines += ["    };", "}", ""]
    return "\n".join(lines)


def write_patches(targets, models):
    document = {
        "comment": "Derived from rawtoaces-data (Apache-2.0) and the CIE 1931 2 degree observer and D65 (CC BY-SA 4.0); "
                   "see build/cr2-colour-matrices.md. xyz: XYZ of each training patch under D65, white = (0.3127, 0.3290) at Y = 1. "
                   "rgb: each camera's response to the patch, scaled so its D65 neutral has green = 1.",
        "rawtoacesCommit": RAWTOACES_COMMIT,
        "white": list(WHITE),
        "xyz": [[round(v, 7) for v in t] for t in targets],
        "cameras": {model: {"response": [round(v, 7) for v in m["response"]], "rgb": [[round(v, 7) for v in c] for c in m["rgb"]]}
                    for model, m in models.items()},
    }
    return json.dumps(document, separators=(",", ":")) + "\n"


def write_report(models):
    return json.dumps({model: {"file": m["file"], **{k: round(v, 4) for k, v in m["delta_e"].items()}} for model, m in models.items()}, indent=2) + "\n"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    targets, models = run()
    outputs = {TABLE_PATH: write_table(models), PATCHES_PATH: write_patches(targets, models), REPORT_PATH: write_report(models)}
    for model, m in models.items():
        d = m["delta_e"]
        print(f"{model:22} mean {d['mean']:.2f}  p95 {d['p95']:.2f}  max {d['max']:.2f}  response {[round(v, 4) for v in m['response']]}")
    failed = False
    for path, text in outputs.items():
        if args.check:
            if not path.exists() or path.read_text(encoding="utf-8") != text:
                print(f"differs: {path.relative_to(ROOT)}")
                failed = True
        else:
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(text, encoding="utf-8", newline="\n")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
