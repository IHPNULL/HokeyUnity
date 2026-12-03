"""Sprint 6 colour review: CVD copies, contact sheets and rendered delta E numbers.

Input: the frames TeamColoursTest.Sprint6ReviewShots writes to S6_SHOT_DIR (C_*.png and
C_<std|cb>_samples.json). Output (in out_dir):
  - every frame as JPEG (the protan/deutan/tritan copies too with --all);
  - sheet_robots_<std|cb>.jpg: each robot (rows) in normal/protan/deutan/tritan (columns),
    simulated with tools/cvd.py (Machado 2009, severity 1.0);
  - sheet_stands_<std|cb>.jpg: each arena with the crowd, same columns;
  - numbers.md: CIEDE2000 between the median rendered colours of red and blue fans and ice lines.

    python3 tools/cvd_review.py <shot_dir> <out_dir> [--all]
"""
import glob
import json
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from cvd import VISION, de2000, simulate  # noqa: E402

VIEWS = ["normal", "protan", "deutan", "tritan"]


def load(p):
    return np.asarray(Image.open(p).convert("RGB"), dtype=float) / 255


def median_colour(img, pts, r=2):
    """Median colour of small patches around screen points (pixels, y down)."""
    h, w, _ = img.shape
    px = []
    for x, y in pts:
        x, y = int(x), int(y)
        if r <= x < w - r and r <= y < h - r:
            px.append(img[y - r:y + r + 1, x - r:x + r + 1].reshape(-1, 3))
    if not px:
        return None, 0
    return np.median(np.concatenate(px), axis=0), len(px)


def sheet(rows, out, cell_w=560):
    """rows: list of (label, image path). Columns: normal + three simulations."""
    cell_h = int(cell_w * 9 / 16)
    pad, head = 8, 28
    W = pad + len(VIEWS) * (cell_w + pad) + 170
    H = head + len(rows) * (cell_h + pad) + pad
    canvas = Image.new("RGB", (W, H), (243, 239, 230))   # Papel
    d = ImageDraw.Draw(canvas)
    for j, v in enumerate(VIEWS):
        d.text((170 + pad + j * (cell_w + pad), 8), v, fill=(10, 18, 33))
    for i, (label, path) in enumerate(rows):
        y = head + i * (cell_h + pad)
        d.text((8, y + cell_h // 2), label, fill=(10, 18, 33))
        img = load(path)
        for j, v in enumerate(VIEWS):
            sim = (simulate(img, v) * 255 + 0.5).astype(np.uint8)
            tile = Image.fromarray(sim).resize((cell_w, cell_h), Image.LANCZOS)
            canvas.paste(tile, (170 + pad + j * (cell_w + pad), y))
    canvas.save(out, quality=88)


def main(src, out, all_sims=False):
    os.makedirs(out, exist_ok=True)
    lines = ["| Frame | Pair | n red / n blue | normal | protan | deutan | tritan | min |", "|---|---|---|---|---|---|---|---|"]
    for tag in ("std", "cb"):
        frames = sorted(glob.glob(os.path.join(src, f"C_{tag}_*.png")))
        for f in frames:
            img = load(f)
            base = os.path.splitext(os.path.basename(f))[0]
            Image.fromarray((img * 255 + 0.5).astype(np.uint8)).save(os.path.join(out, base + ".jpg"), quality=90)
            for v in ("protan", "deutan", "tritan") if all_sims else ():
                Image.fromarray((simulate(img, v) * 255 + 0.5).astype(np.uint8)).save(os.path.join(out, f"{base}_{v}.jpg"), quality=90)
        robots = [f for f in frames if "_robot_" in f]
        stands = [f for f in frames if "_stands" in f]
        if robots:
            sheet([(os.path.basename(f)[len(f"C_{tag}_robot_"):-4], f) for f in robots], os.path.join(out, f"sheet_robots_{tag}.jpg"))
        if stands:
            sheet([(os.path.basename(f)[len(f"C_{tag}_"):-4], f) for f in stands], os.path.join(out, f"sheet_stands_{tag}.jpg"))
        sp = os.path.join(src, f"C_{tag}_samples.json")
        if not os.path.exists(sp):
            continue
        for frame, s in json.load(open(sp)).items():
            img = load(os.path.join(src, frame))
            for pair, a, b in (("fans", "red_fans", "blue_fans"), ("ice lines", "red_line", "blue_line")):
                ca, na = median_colour(img, s.get(a, []))
                cb, nb = median_colour(img, s.get(b, []))
                if ca is None or cb is None:
                    continue
                d = {v: de2000(simulate(ca, v), simulate(cb, v)) for v in VISION}
                hx = lambda c: "#" + "".join(f"{int(round(x * 255)):02X}" for x in c)
                lines.append(f"| {frame} | {pair} {hx(ca)} vs {hx(cb)} | {na} / {nb} | " + " | ".join(f"{d[v]:.1f}" for v in VISION) + f" | **{min(d.values()):.1f}** |")
    open(os.path.join(out, "numbers.md"), "w").write("\n".join(lines) + "\n")
    print("\n".join(lines))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2], "--all" in sys.argv[3:])
