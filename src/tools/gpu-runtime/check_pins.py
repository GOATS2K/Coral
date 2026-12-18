#!/usr/bin/env python3
"""Checks gpu-runtime.json against what nuget.org and NVIDIA publish, with no archive download.

Usage: python3 -I src/tools/gpu-runtime/check_pins.py src/lib/Coral.Inference/GpuRuntime/gpu-runtime.json

- NVIDIA: the redist manifests (redistrib_<cuda>.json, redistrib_<cudnn>.json) give size and sha256 per relative_path.
- nuget.org: the registration leaf leads to the catalog entry (packageHash, SHA512 base64, and packageSize), and a HEAD
  on the flat-container URL gives the size it serves.

Prints one line per archive, and one line per mismatch. Exits 1 when anything differs or can't be read.
"""
import json
import sys
import urllib.request

CUDA_REDIST = "https://developer.download.nvidia.com/compute/cuda/redist/"
CUDNN_REDIST = "https://developer.download.nvidia.com/compute/cudnn/redist/"
NUGET_FLAT = "https://api.nuget.org/v3-flatcontainer/"
NUGET_REGISTRATION = "https://api.nuget.org/v3/registration5-semver1/"


def request(url, method="GET"):
    return urllib.request.urlopen(urllib.request.Request(url, method=method, headers={"User-Agent": "Coral"}), timeout=60)


def fetch_json(url):
    with request(url) as r:
        return json.load(r)


def manifest_entries(node, found):
    """Every {relative_path, size, sha256} in a redist manifest, by relative_path."""
    if isinstance(node, dict):
        if "relative_path" in node:
            found[node["relative_path"]] = node
        for value in node.values():
            manifest_entries(value, found)
    return found


def check_nvidia(archive, manifests):
    for base, entries in manifests:
        if archive["url"].startswith(base):
            entry = entries.get(archive["url"][len(base):])
            if entry is None:
                return [f"not in NVIDIA's manifest ({archive['url'][len(base):]})"]
            errors = []
            if int(entry["size"]) != archive["size"]:
                errors.append(f"size: NVIDIA says {entry['size']}, pinned {archive['size']}")
            if entry["sha256"] != archive["sha256"]:
                errors.append(f"sha256: NVIDIA says {entry['sha256']}, pinned {archive['sha256']}")
            return errors
    return [f"no NVIDIA manifest for {archive['url']}"]


def check_nuget(archive):
    package, version = archive["url"][len(NUGET_FLAT):].split("/")[:2]
    leaf = fetch_json(f"{NUGET_REGISTRATION}{package}/{version}.json")
    if leaf.get("packageContent") != archive["url"]:
        return [f"nuget.org serves {leaf.get('packageContent')}, pinned {archive['url']}"]
    catalog = fetch_json(leaf["catalogEntry"])
    errors = []
    if catalog.get("packageHashAlgorithm") != "SHA512":
        errors.append(f"nuget.org's hash is {catalog.get('packageHashAlgorithm')}, the check expects SHA512")
    elif catalog["packageHash"] != archive.get("sha512"):
        errors.append(f"sha512: nuget.org says {catalog['packageHash']}, pinned {archive.get('sha512')}")
    if catalog["packageSize"] != archive["size"]:
        errors.append(f"size: nuget.org's catalog says {catalog['packageSize']}, pinned {archive['size']}")
    with request(archive["url"], method="HEAD") as r:
        served = int(r.headers.get("Content-Length", "-1"))
    if served != archive["size"]:
        errors.append(f"size: the download URL serves {served} bytes, pinned {archive['size']}")
    return errors


def main():
    with open(sys.argv[1]) as f:
        pins = json.load(f)
    manifests = [
        (CUDA_REDIST, manifest_entries(fetch_json(f"{CUDA_REDIST}redistrib_{pins['cuda']}.json"), {})),
        (CUDNN_REDIST, manifest_entries(fetch_json(f"{CUDNN_REDIST}redistrib_{pins['cudnn']}.json"), {})),
    ]
    failed = 0
    for platform, p in pins["platforms"].items():
        for archive in p["archives"]:
            name = f"{platform} {archive['name']}"
            try:
                errors = check_nuget(archive) if archive["url"].startswith(NUGET_FLAT) else check_nvidia(archive, manifests)
            except Exception as e:  # noqa: BLE001 - every failure is a line in the report
                errors = [f"couldn't read the metadata: {e}"]
            print(f"{name}: {'OK' if not errors else 'MISMATCH'}", flush=True)
            for error in errors:
                print(f"  {name}: {error}", flush=True)
            failed += bool(errors)
    if failed:
        print(f"{failed} archive(s) differ from the pinned file. Run src/tools/gpu-runtime/pin.py to pin them again.")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
