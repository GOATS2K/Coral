#!/usr/bin/env python3
"""Writes src/lib/Coral.Inference/GpuRuntime/gpu-runtime.json: the GPU files Coral downloads, pinned.

Usage: python3 -I src/tools/gpu-runtime/pin.py <cache dir> [--onnxruntime 1.32.0] [--cuda 13.0.2] [--cudnn 9.29.0]

For each platform (linux-x64, win-x64) it reads NVIDIA's redist manifests and nuget.org, downloads every archive into
<cache dir> (kept, so a second run is fast), checks NVIDIA's sha256, and lists the files Coral keeps from each archive
with their size and sha256. It also works out the order Coral loads the CUDA libraries in (each after the ones it
needs). Nothing from the archives runs: they are only read.
"""
import argparse
import base64
import hashlib
import io
import json
import os
import re
import struct
import sys
import tarfile
import urllib.request
import zipfile

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
OUT = os.path.join(REPO, "src", "lib", "Coral.Inference", "GpuRuntime", "gpu-runtime.json")
CUDA_REDIST = "https://developer.download.nvidia.com/compute/cuda/redist/"
CUDNN_REDIST = "https://developer.download.nvidia.com/compute/cudnn/redist/"
NUGET = "https://api.nuget.org/v3-flatcontainer/"
NVIDIA_SOURCE = "developer.download.nvidia.com"

# What the user sees before the download, per archive (docs/plans/358-…: Copy).
TEXT = {
    "onnxruntime-gpu": ("ONNX Runtime GPU", "Runs the analysis models on the GPU.", "Microsoft", "nuget.org"),
    "cudart": ("CUDA Runtime", "Lets programs use the GPU.", "NVIDIA", NVIDIA_SOURCE),
    "cublas": ("cuBLAS", "Does the maths for the models.", "NVIDIA", NVIDIA_SOURCE),
    "curand": ("cuRAND", "Makes random numbers for the models.", "NVIDIA", NVIDIA_SOURCE),
    "cudnn": ("cuDNN", "Runs the layers of the models.", "NVIDIA", NVIDIA_SOURCE),
}

# The files kept: by installed name (Linux: the library's SONAME; Windows: the DLL's name).
KEEP = {
    "linux-x64": {
        "onnxruntime-gpu": re.compile(r"^libonnxruntime(_providers_shared|_providers_cuda)?\.so$"),
        "cudart": re.compile(r"^libcudart\.so\.13$"),
        "cublas": re.compile(r"^libcublas(Lt)?\.so\.13$"),
        "curand": re.compile(r"^libcurand\.so\.10$"),
        "cudnn": re.compile(r"^libcudnn[a-z_]*\.so\.9$"),
    },
    "win-x64": {
        "onnxruntime-gpu": re.compile(r"^onnxruntime(_providers_shared|_providers_cuda)?\.dll$"),
        "cudart": re.compile(r"^cudart64_13\.dll$"),
        "cublas": re.compile(r"^cublas(Lt)?64_13\.dll$"),
        "curand": re.compile(r"^curand64_10\.dll$"),
        "cudnn": re.compile(r"^cudnn[a-z_]*64_9\.dll$"),
    },
}
NV_PLATFORM = {"linux-x64": "linux-x86_64", "win-x64": "windows-x86_64"}
ORT_PACKAGE = {"linux-x64": "microsoft.ml.onnxruntime.gpu.linux", "win-x64": "microsoft.ml.onnxruntime.gpu.windows"}
ORT_LIBRARY = {"linux-x64": "libonnxruntime.so", "win-x64": "onnxruntime.dll"}


def fetch_json(url):
    with urllib.request.urlopen(url) as r:
        return json.load(r)


def download(url, cache):
    path = os.path.join(cache, url.rsplit("/", 1)[1])
    if not os.path.exists(path):
        print(f"Downloading {url}", file=sys.stderr)
        tmp = path + ".part"
        with urllib.request.urlopen(url) as r, open(tmp, "wb") as f:
            while chunk := r.read(1 << 20):
                f.write(chunk)
        os.replace(tmp, path)
    return path


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while chunk := f.read(1 << 20):
            h.update(chunk)
    return h.hexdigest()


def sha512_base64(path):
    h = hashlib.sha512()
    with open(path, "rb") as f:
        while chunk := f.read(1 << 20):
            h.update(chunk)
    return base64.b64encode(h.digest()).decode()


def elf_info(data):
    """(SONAME, NEEDED list) of an ELF shared library."""
    if data[:4] != b"\x7fELF":
        return None, []
    shoff, = struct.unpack_from("<Q", data, 0x28)
    shentsize, shnum = struct.unpack_from("<HH", data, 0x3A)
    sections = [struct.unpack_from("<IIQQQQIIQQ", data, shoff + i * shentsize) for i in range(shnum)]
    dynamic = [s for s in sections if s[1] == 6]
    if not dynamic:
        return None, []
    dyn = dynamic[0]
    strtab = sections[dyn[6]]
    soname, needed = None, []
    for i in range(0, dyn[5], 16):
        tag, val = struct.unpack_from("<qQ", data, dyn[4] + i)
        if tag in (1, 14):
            start = strtab[4] + val
            name = data[start:data.index(b"\0", start)].decode()
            if tag == 1:
                needed.append(name)
            else:
                soname = name
    return soname, needed


def pe_imports(data):
    """The DLL names a PE file imports."""
    if data[:2] != b"MZ":
        return []
    pe, = struct.unpack_from("<I", data, 0x3C)
    nsections, = struct.unpack_from("<H", data, pe + 6)
    opt_size, = struct.unpack_from("<H", data, pe + 20)
    opt = pe + 24
    import_rva, = struct.unpack_from("<I", data, opt + 112 + 8)  # PE32+: data directory 1
    sections = []
    for i in range(nsections):
        off = opt + opt_size + i * 40
        vsize, va, rawsize, rawptr = struct.unpack_from("<IIII", data, off + 8)
        sections.append((va, max(vsize, rawsize), rawptr))

    def at(rva):
        for va, size, raw in sections:
            if va <= rva < va + size:
                return rva - va + raw
        raise ValueError(rva)

    names, pos = [], at(import_rva)
    while True:
        name_rva, = struct.unpack_from("<I", data, pos + 12)
        if name_rva == 0:
            break
        start = at(name_rva)
        names.append(data[start:data.index(b"\0", start)].decode())
        pos += 20
    return names


def members(path, fmt):
    """(archive path, kind, link target, bytes or None) for each entry; bytes only for regular files."""
    if fmt == "zip":
        with zipfile.ZipFile(path) as z:
            for info in z.infolist():
                if not info.is_dir():
                    yield info.filename, "file", None, lambda info=info, z=z: z.read(info)
    else:
        # A stream: each member is read before the next one (seeking back in xz means decompressing again).
        with tarfile.open(path, "r|xz") as t:
            for m in t:
                if m.isfile():
                    yield m.name, "file", None, lambda m=m, t=t: t.extractfile(m).read()
                elif m.issym():
                    yield m.name, "link", m.linkname, None


def kept_files(platform, name, path, fmt):
    keep = KEEP[platform][name]
    files, deps = [], {}
    for member, kind, _, read in members(path, fmt):
        base = member.rsplit("/", 1)[-1]
        if kind != "file":
            continue
        if platform == "linux-x64":
            if name == "onnxruntime-gpu":
                if not member.startswith("runtimes/linux-x64/native/") or not keep.match(base):
                    continue
                data = read()
                installed, needed = base, elf_info(data)[1]
            else:
                # lib/stubs holds link-time stubs with the same SONAME: never the real library.
                if ".so" not in base or "/lib/" not in "/" + member or "/stubs/" in member:
                    continue
                data = read()
                soname, needed = elf_info(data)
                if not soname or not keep.match(soname):
                    continue
                installed = soname
        else:
            if not keep.match(base.lower()) and not keep.match(base):
                continue
            if name == "onnxruntime-gpu" and not member.startswith("runtimes/win-x64/native/"):
                continue
            data = read()
            installed, needed = base, pe_imports(data)
        files.append({"path": member, "name": installed, "size": len(data),
                      "sha256": hashlib.sha256(data).hexdigest()})
        deps[installed] = needed
        print(f"  {installed} ({len(data):,} bytes)", file=sys.stderr)
    return files, deps


def load_order(deps, ort_names):
    """Every CUDA library, each after the kept libraries it needs. ONNX Runtime's own files are left out."""
    names = sorted(n for n in deps if n not in ort_names)
    lower = {n.lower(): n for n in names}
    order, seen = [], set()

    def visit(n):
        if n in seen:
            return
        seen.add(n)
        for d in deps[n]:
            target = lower.get(d.lower())
            if target:
                visit(target)
        order.append(n)

    for n in names:
        visit(n)
    return order


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("cache")
    ap.add_argument("--onnxruntime", default="1.32.0")
    ap.add_argument("--cuda", default="13.0.2")
    ap.add_argument("--cudnn", default="9.29.0")
    a = ap.parse_args()
    os.makedirs(a.cache, exist_ok=True)

    cuda = fetch_json(f"{CUDA_REDIST}redistrib_{a.cuda}.json")
    cudnn = fetch_json(f"{CUDNN_REDIST}redistrib_{a.cudnn}.json")
    out = {
        "onnxRuntime": a.onnxruntime,
        "cuda": a.cuda,
        "cudnn": a.cudnn,
        # cuDriverGetVersion of a driver that runs CUDA 13 (driver 580 or newer).
        "minDriverCudaVersion": 13000,
        "minDriver": "580",
        # Turing (RTX 20xx) or newer.
        "minComputeCapability": 75,
        "platforms": {},
    }
    for platform in ("linux-x64", "win-x64"):
        print(platform, file=sys.stderr)
        nv = NV_PLATFORM[platform]
        package = ORT_PACKAGE[platform]
        sources = [("onnxruntime-gpu",
                    f"{NUGET}{package}/{a.onnxruntime}/{package}.{a.onnxruntime}.nupkg", None, None)]
        for name, key in (("cudart", "cuda_cudart"), ("cublas", "libcublas"), ("curand", "libcurand")):
            entry = cuda[key][nv]
            sources.append((name, CUDA_REDIST + entry["relative_path"], int(entry["size"]), entry["sha256"]))
        entry = cudnn["cudnn"][nv]["cuda13"]
        sources.append(("cudnn", CUDNN_REDIST + entry["relative_path"], int(entry["size"]), entry["sha256"]))

        archives, deps = [], {}
        for name, url, size, sha in sources:
            path = download(url, a.cache)
            actual = sha256_file(path)
            if sha and actual != sha:
                sys.exit(f"{url}: sha256 {actual}, the manifest says {sha}")
            if size and os.path.getsize(path) != size:
                sys.exit(f"{url}: {os.path.getsize(path)} bytes, the manifest says {size}")
            fmt = "zip" if url.endswith((".zip", ".nupkg")) else "tar.xz"
            files, d = kept_files(platform, name, path, fmt)
            if not files:
                sys.exit(f"{url}: no files kept")
            deps.update(d)
            title, does, owner, source = TEXT[name]
            entry = {"name": name, "title": title, "does": does, "owner": owner, "source": source,
                     "url": url, "size": os.path.getsize(path), "sha256": actual, "format": fmt}
            if name == "onnxruntime-gpu":
                # nuget.org publishes SHA512 (base64) as the package hash: check_pins.py compares it without a download.
                entry["sha512"] = sha512_base64(path)
            entry["files"] = files
            archives.append(entry)

        ort_names = {f["name"] for f in archives[0]["files"]}
        known = {n.lower() for n in deps}
        system = re.compile(r"^(lib(c|m|dl|rt|pthread|stdc\+\+|gcc_s|z|cuda)\.so|ld-linux|api-ms-|kernel32|"
                            r"advapi32|user32|shell32|ole32|oleaut32|ws2_32|bcrypt|msvcp|vcruntime|vcomp|dbghelp|"
                            r"setupapi|nvcuda|dxgi|d3d12|shlwapi|version|crypt32|secur32|cfgmgr32|ntdll|psapi)",
                            re.I)
        for n, needed in deps.items():
            missing = [d for d in needed if d.lower() not in known and not system.match(d)]
            if missing:
                print(f"  note: {n} needs {missing}, not in the pinned files", file=sys.stderr)
        download_bytes = sum(x["size"] for x in archives)
        installed_bytes = sum(f["size"] for x in archives for f in x["files"])
        out["platforms"][platform] = {
            "downloadBytes": download_bytes,
            "installedBytes": installed_bytes,
            # The most disk a download uses at once: the files kept so far plus the archive being read.
            "spaceBytes": installed_bytes + max(x["size"] for x in archives),
            "onnxRuntimeLibrary": ORT_LIBRARY[platform],
            "load": load_order(deps, ort_names),
            "archives": archives,
        }

    with open(OUT, "w") as f:
        json.dump(out, f, indent=2)
        f.write("\n")
    print(f"Wrote {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
