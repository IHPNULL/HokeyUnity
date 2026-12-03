"""Colour-vision helpers for PUCKBOTS colour passes (same maths as TeamPalette.Vision in C#).

Machado, Oliveira and Fernandes 2009 simulation at severity 1.0 (applied in linear RGB),
CIELAB (D65) and CIEDE2000. Usable as a module or from the command line:

    python3 tools/cvd.py FF9F1C 4D94FF          # delta E2000 of two hexes per vision type
    python3 tools/cvd.py --sim in.png out_dir   # writes protan/deutan/tritan copies of a screenshot
"""
import math
import os
import sys

import numpy as np

M = {
    "protan": np.array([[0.152286, 1.052583, -0.204868], [0.114503, 0.786281, 0.099216], [-0.003882, -0.048116, 1.051998]]),
    "deutan": np.array([[0.367322, 0.860646, -0.227968], [0.280085, 0.672501, 0.047413], [-0.011820, 0.042940, 0.968881]]),
    "tritan": np.array([[1.255528, -0.076749, -0.178779], [-0.078411, 0.930809, 0.147602], [0.004733, 0.691367, 0.303900]]),
}
VISION = ["normal", "protan", "deutan", "tritan"]


def lin(c):
    c = np.asarray(c, dtype=float)
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def srgb(c):
    c = np.clip(np.asarray(c, dtype=float), 0, 1)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055)


def simulate(rgb, kind):
    """sRGB (0..1, shape (..., 3)) in, sRGB out."""
    if kind == "normal":
        return np.asarray(rgb, dtype=float)
    return srgb(lin(rgb) @ M[kind].T)


def hex2rgb(h):
    h = h.lstrip("#")
    return np.array([int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)])


def lab(rgb):
    r, g, b = lin(rgb)
    x = (0.4124564 * r + 0.3575761 * g + 0.1804375 * b) / 0.95047
    y = 0.2126729 * r + 0.7151522 * g + 0.0721750 * b
    z = (0.0193339 * r + 0.1191920 * g + 0.9503041 * b) / 1.08883
    f = lambda t: t ** (1 / 3) if t > 216 / 24389 else (24389 / 27 * t + 16) / 116
    fx, fy, fz = f(x), f(y), f(z)
    return 116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz)


def de2000(c1, c2):
    L1, a1, b1 = lab(c1)
    L2, a2, b2 = lab(c2)
    C1, C2 = math.hypot(a1, b1), math.hypot(a2, b2)
    Cb = (C1 + C2) / 2
    G = 0.5 * (1 - math.sqrt(Cb ** 7 / (Cb ** 7 + 25 ** 7)))
    a1p, a2p = (1 + G) * a1, (1 + G) * a2
    C1p, C2p = math.hypot(a1p, b1), math.hypot(a2p, b2)
    h1p = math.degrees(math.atan2(b1, a1p)) % 360
    h2p = math.degrees(math.atan2(b2, a2p)) % 360
    dLp, dCp = L2 - L1, C2p - C1p
    dh = h2p - h1p
    if C1p * C2p == 0:
        dh = 0
    elif dh > 180:
        dh -= 360
    elif dh < -180:
        dh += 360
    dHp = 2 * math.sqrt(C1p * C2p) * math.sin(math.radians(dh / 2))
    Lbp, Cbp = (L1 + L2) / 2, (C1p + C2p) / 2
    if C1p * C2p == 0:
        hbp = h1p + h2p
    elif abs(h1p - h2p) > 180:
        hbp = (h1p + h2p + 360) / 2 if h1p + h2p < 360 else (h1p + h2p - 360) / 2
    else:
        hbp = (h1p + h2p) / 2
    T = 1 - 0.17 * math.cos(math.radians(hbp - 30)) + 0.24 * math.cos(math.radians(2 * hbp)) \
        + 0.32 * math.cos(math.radians(3 * hbp + 6)) - 0.20 * math.cos(math.radians(4 * hbp - 63))
    dTh = 30 * math.exp(-((hbp - 275) / 25) ** 2)
    Rc = 2 * math.sqrt(Cbp ** 7 / (Cbp ** 7 + 25 ** 7))
    Sl = 1 + 0.015 * (Lbp - 50) ** 2 / math.sqrt(20 + (Lbp - 50) ** 2)
    Sc, Sh = 1 + 0.045 * Cbp, 1 + 0.015 * Cbp * T
    Rt = -math.sin(math.radians(2 * dTh)) * Rc
    return math.sqrt((dLp / Sl) ** 2 + (dCp / Sc) ** 2 + (dHp / Sh) ** 2 + Rt * (dCp / Sc) * (dHp / Sh))


def deltas(c1, c2):
    """CIEDE2000 between two sRGB colours under each vision type."""
    return {k: de2000(simulate(c1, k), simulate(c2, k)) for k in VISION}


def contrast(c1, c2):
    y = lambda c: float(np.dot(lin(c), [0.2126, 0.7152, 0.0722]))
    a, b = y(c1), y(c2)
    return (max(a, b) + 0.05) / (min(a, b) + 0.05)


def sim_image(src, out_dir):
    """Write <name>_protan/_deutan/_tritan.png next to each other in out_dir."""
    from PIL import Image
    img = np.asarray(Image.open(src).convert("RGB"), dtype=float) / 255
    base = os.path.splitext(os.path.basename(src))[0]
    paths = []
    for k in ("protan", "deutan", "tritan"):
        out = (simulate(img, k) * 255 + 0.5).astype(np.uint8)
        p = os.path.join(out_dir, f"{base}_{k}.png")
        Image.fromarray(out).save(p)
        paths.append(p)
    return paths


if __name__ == "__main__":
    if sys.argv[1] == "--sim":
        sim_image(sys.argv[2], sys.argv[3])
    else:
        a, b = hex2rgb(sys.argv[1]), hex2rgb(sys.argv[2])
        print(" ".join(f"{k}={v:.1f}" for k, v in deltas(a, b).items()))
