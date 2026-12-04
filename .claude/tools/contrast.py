#!/usr/bin/env python3
"""Measure text contrast on rendered pixels (WCAG 2.x).

usage:
  contrast.py IMAGE x y w h [--large]     one region (screenshot pixels, not points)
  contrast.py IMAGE --boxes boxes.json    many: [{"name": "...", "box": [x, y, w, h], "large": false}, ...]

Each region should hug one run of text with some of its background. The pixels are split into
two clusters by luminance; the larger one is the background, the smaller one the text. The text
colour is taken near its extreme (anti-aliased edges would understate contrast), the background at
its median. Required: 4.5:1 for normal text, 3:1 for large text (>=24pt, or >=18.66pt bold).
Exit status 1 if any region fails.
"""
import json
import sys

import numpy as np
from PIL import Image


def lum(rgb):
    c = rgb / 255.0
    c = np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
    return c @ np.array([0.2126, 0.7152, 0.0722])


def measure(img, box):
    x, y, w, h = box
    px = np.asarray(img.crop((x, y, x + w, y + h)).convert("RGB"), dtype=float).reshape(-1, 3)
    L = lum(px)
    # Two-means on luminance.
    a, b = np.percentile(L, 5), np.percentile(L, 95)
    for _ in range(20):
        near_a = np.abs(L - a) <= np.abs(L - b)
        if near_a.all() or (~near_a).all():
            break
        a, b = L[near_a].mean(), L[~near_a].mean()
    bg_mask = near_a if near_a.sum() >= (~near_a).sum() else ~near_a
    if bg_mask.all():
        return None
    bg = np.median(L[bg_mask])
    text = L[~bg_mask]
    # The text pixel furthest from the background, ignoring the outermost 10% as noise.
    fg = np.percentile(text, 90) if text.mean() > bg else np.percentile(text, 10)
    hi, lo = max(fg, bg), min(fg, bg)
    return (hi + 0.05) / (lo + 0.05)


def main():
    args = sys.argv[1:]
    if not args:
        print(__doc__)
        return 2
    img = Image.open(args[0])
    if "--boxes" in args:
        regions = json.load(open(args[args.index("--boxes") + 1]))
    else:
        regions = [{"name": "region", "box": [int(v) for v in args[1:5]], "large": "--large" in args}]
    failed = False
    for r in regions:
        ratio = measure(img, r["box"])
        need = 3.0 if r.get("large") else 4.5
        if ratio is None:
            print(f"?    {r['name']}: one colour only, box misses the text")
            failed = True
            continue
        ok = ratio >= need
        failed |= not ok
        print(f"{'PASS' if ok else 'FAIL'} {r['name']}: {ratio:.2f}:1 (needs {need}:1)")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
