#!/usr/bin/env python3
"""Checks that every archive in gpu-runtime.json still answers with its pinned size and sha256.

Usage: python3 -I src/tools/gpu-runtime/check_urls.py src/lib/Coral.Inference/GpuRuntime/gpu-runtime.json

Each archive is streamed and hashed, never stored. Exits 1 when any differs, with one line per archive.
"""
import hashlib
import json
import sys
import urllib.request


def check(archive):
    request = urllib.request.Request(archive["url"], headers={"User-Agent": "Coral"})
    h, size = hashlib.sha256(), 0
    with urllib.request.urlopen(request, timeout=120) as r:
        while chunk := r.read(1 << 20):
            h.update(chunk)
            size += len(chunk)
    sha = h.hexdigest()
    if size != archive["size"] or sha != archive["sha256"]:
        return f"{archive['url']}: {size} bytes, sha256 {sha}. Pinned: {archive['size']} bytes, sha256 {archive['sha256']}."
    return None


def main():
    with open(sys.argv[1]) as f:
        pins = json.load(f)
    failed = 0
    for platform, p in pins["platforms"].items():
        for archive in p["archives"]:
            try:
                error = check(archive)
            except Exception as e:  # noqa: BLE001 - every failure is a line in the report
                error = f"{archive['url']}: {e}"
            print(f"{platform} {archive['name']}: {'OK' if not error else error}", flush=True)
            failed += bool(error)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
