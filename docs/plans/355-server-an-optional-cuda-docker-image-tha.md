# 355: an optional -cuda server image that runs analysis on an NVIDIA GPU

## Goal

PR #210 added `Inference:Device` (Auto | Cpu | Gpu). Coral picks ONNX Runtime's CUDA provider when the loaded
package has it and its outputs match the CPU's (`ProviderCheck`), else the CPU. Coral ships only the CPU package
(`Microsoft.ML.OnnxRuntime` 1.32.0), so no GPU is ever used.

This task adds a second, optional server image, `ghcr.io/goats2k/coral:<version>-cuda` and `:latest-cuda`
(linux/amd64 only). It is the same server, built with ONNX Runtime's CUDA package and the CUDA and cuDNN libraries
that package loads. The normal image, the desktop app and every normal build stay as they are. With the -cuda image
and the default `Inference:Device` (Auto), analysis runs on the GPU when it passes the check.

Not in this task: removing Coral.Essentia.API (after this image ships), a GPU build for Windows desktop.

## What the CUDA package needs (measured)

`Microsoft.ML.OnnxRuntime.Gpu.Linux` 1.32.0 (NuGet, 246 MB) has only `runtimes/linux-x64/native`:

| File | Size | Links against (ELF NEEDED) |
|---|---|---|
| libonnxruntime.so | 38 MB | libc, libstdc++ only (loads without CUDA) |
| libonnxruntime_providers_cuda.so | 289 MB | libcudart.so.13, libcublas.so.13, libcublasLt.so.13, **libcurand.so.10**, libcuda.so.1 |
| libonnxruntime_providers_shared.so | 14 KB | libc, libstdc++ |
| libonnxruntime_providers_tensorrt.so | 1 MB | TensorRT (libnvinfer.so.10): not used, removed from the image |

- CUDA **13**. cuDNN 9 is opened at run time (dlopen), so it does not show in NEEDED but the CUDA provider needs it.
- curand is in NEEDED, so the provider does not load without it. PR #210's Windows list (cudart, cublas, cublasLt,
  cuDNN 9) left it out; on Linux it is required. cufft is not needed.
- libcuda.so.1 is the driver. The NVIDIA Container Toolkit mounts it from the host; the image does not ship it.
- The managed API (`Microsoft.ML.OnnxRuntime.Managed` 1.32.0) is the same for both packages, so no code changes.

The libraries come from NVIDIA's Ubuntu 24.04 apt repository (`cuda-keyring`), pinned to CUDA 13.0, the oldest 13.x,
so the smallest driver works:

| apt package | Installed size |
|---|---|
| cuda-cudart-13-0 (13.0.96) | 0.8 MB |
| libcublas-13-0 (13.1.1.3; cublas + cublasLt) | 583 MB |
| libcurand-13-0 (10.4.0.35) | 130 MB |
| libcudnn9-cuda-13 (9.29.0.40) | 842 MB |

So the -cuda image is about 1.8 GB larger than the normal one before compression (libraries plus the 290 MB CUDA
provider). The real compressed size comes from the CI build and goes in the PR.

Driver: CUDA 13.0 needs NVIDIA driver **580 or newer** on Linux. CUDA 13 supports Turing (RTX 20xx) and newer GPUs.

## What changes

### 1. One MSBuild property picks the package (`Directory.Build.props`, `src/lib/Coral.Inference`)

- `Directory.Build.props` gets `OnnxRuntimeVersion` = `1.32.0` (the one place the version is pinned) and
  `CoralOnnxRuntime` = `Cpu` by default.
- `Coral.Inference.csproj`:
  - `Cpu` (default): `Microsoft.ML.OnnxRuntime` `$(OnnxRuntimeVersion)`, as today. Normal builds are unchanged.
  - `Cuda`: `Microsoft.ML.OnnxRuntime.Gpu.Linux` `$(OnnxRuntimeVersion)`.
  - Any other value fails the build with a clear error.
  - `Cuda` with a `RuntimeIdentifier` that is set and is not `linux-x64` fails the build with a clear error. With no
    RID (`dotnet restore`, `dotnet build`, `dotnet test`) the build goes on: the package's linux-x64 natives load from
    `runtimes/linux-x64/native`.
- Build with `dotnet publish ... -p:CoralOnnxRuntime=Cuda`. MSBuild also reads it from an environment variable of
  the same name, which the Dockerfile uses (below).

### 2. Dockerfile: a `runtime-cuda` target

One Dockerfile, so both images share the web and .NET build stages.

- `backend-build` gets `ARG CoralOnnxRuntime=Cpu`. A Docker ARG is an environment variable in `RUN`, so restore,
  the tests and publish all build with the chosen package. Default: the normal image is built exactly as today.
- New stage `runtime-cuda` (before `runtime`, so `runtime` stays the default target):
  - `FROM ubuntu:noble`, the same runtime packages as `runtime`, plus NVIDIA's `cuda-keyring` and the four packages
    above (`--no-install-recommends`, apt lists removed).
  - `ENV NVIDIA_VISIBLE_DEVICES=all NVIDIA_DRIVER_CAPABILITIES=compute,utility` (what nvidia/cuda images set, so
    the toolkit gives the container the GPU).
  - Copies `/app/publish`, removes `libonnxruntime_providers_tensorrt.so`.
  - Build-time checks that need no GPU (the build fails if one fails):
    - `libonnxruntime_providers_cuda.so` is in `/app` (catches a build without `CoralOnnxRuntime=Cuda`).
    - `ldd` on it finds every library except `libcuda.so.1` (the driver).
    - `ldconfig -p` has `libcudnn.so.9`.
  - Same volumes, user layout, ports and entrypoint as `runtime`.
- Build it: `docker build --target runtime-cuda --build-arg CoralOnnxRuntime=Cuda -t coral:cuda .`

The rest of `runtime` is shared by copying its lines. Making a common base stage would change the normal image's
layers, so it is left out.

### 3. A test that needs no GPU (`tests/lib/Coral.Inference.Tests`)

- The test project passes the build's choice to the tests as `[AssemblyMetadata("CoralOnnxRuntime", ...)]`.
- New test `LoadedPackage_HasCudaProviderOnlyInTheCudaBuild`: `OrtEnv.Instance().GetAvailableProviders()` lists
  `CUDAExecutionProvider` when the build is `Cuda`, and does not when it is `Cpu`. The list is fixed when ONNX
  Runtime is compiled, so it works on a machine with no GPU or CUDA libraries. It runs in both builds, so the normal
  build also proves it still has the CPU package.
- The Dockerfile's `backend-build` runs all `tests/lib` tests with the chosen package, so in the -cuda build every
  inference test also runs on the CUDA package (it falls back to the CPU there: no GPU, no CUDA libraries).

### 4. CI (`.github/workflows/server-image.yml`; needs the user's approval)

- New job `build-cuda`, `ubuntu-24.04`, linux/amd64 only, next to `build` and `merge`:
  - `docker/build-push-action` with `target: runtime-cuda`, `build-args: CoralOnnxRuntime=Cuda` plus the commit args,
    the same OCI labels, cache scope `server-cuda`.
  - Tags: `:sha-<short>-cuda` on every push run. `:<version>-cuda` (from `VERSION`) and `:latest-cuda` only when the
    ref is `refs/heads/main`, as the merge job does for `:latest`, so unmerged code never becomes latest. A
    `workflow_dispatch` from another branch pushes only the sha tag. Single platform, so it pushes the tags directly
    (no digest merge).
  - Frees runner disk first (removes the preinstalled Android SDK, .NET and GHC folders) if the build runs out of
    space; the CUDA layers are large.
- New `pull_request` trigger on the same paths. On a pull request `build-cuda` builds only (push: false), so "the
  image builds in CI" is checked before merge. `build` and `merge` keep `if: github.event_name != 'pull_request'`,
  so the normal image's behaviour is unchanged.

### 5. docker-compose.yml

A commented second service, `coral-cuda`, with `image: ghcr.io/goats2k/coral:latest-cuda` and

```yaml
deploy:
  resources:
    reservations:
      devices:
        - driver: nvidia
          count: all
          capabilities: [gpu]
```

### 6. Docs (`README.md`, `docs/plans/inference-onnx-csharp.md`)

README, new section "Run with an NVIDIA GPU" under "Run with Docker":
- Needs Linux x64, an NVIDIA GPU (RTX 20xx or newer), driver 580 or newer and the NVIDIA Container Toolkit.
- The `docker run --gpus all ... ghcr.io/goats2k/coral:latest-cuda` command, and the compose example.
- `Inference:Device` Auto (the default) uses the GPU when it passes the check. The log says where analysis runs:
  "Analysis runs on the GPU with ONNX Runtime's CUDA provider." `Gpu` logs a warning when it falls back.

`inference-onnx-csharp.md`: step 3 (GPU backends) points to the -cuda image.

## How it is tested

In the box (no Docker, no GPU):
- `dotnet build` and `dotnet test tests/lib/Coral.Inference.Tests` with the default: unchanged, new test passes.
- The same with `-p:CoralOnnxRuntime=Cuda`: the new test passes, and every other inference test passes on the CUDA
  package (CPU fallback).
- `dotnet publish src/server/Coral.Api -r linux-x64 -p:CoralOnnxRuntime=Cuda`: the output has the CUDA provider.
- `dotnet publish` with `-r linux-arm64 -p:CoralOnnxRuntime=Cuda`: fails with the clear error.
- `dotnet restore` and `dotnet test` with `-p:CoralOnnxRuntime=Cuda` and no RID do not hit that error.
- The `ldd` check is tried in the box against the four apt packages unpacked by hand (`dpkg -x`).

In CI: the PR's `build-cuda` job builds the image (tests, build-time checks). The PR gives its size.

On saturn (RTX 3080), by the operator after the PR is up. The PR gives the exact commands, for example:

```bash
docker build --target runtime-cuda --build-arg CoralOnnxRuntime=Cuda -t coral:cuda .
docker run --rm --gpus all -p 5099:5000 -v /tmp/coral-cuda-config:/config -v /tmp/coral-cuda-data:/data \
  -v /path/to/music:/music:ro coral:cuda
# expect in the log: "Analysis runs on the GPU with ONNX Runtime's CUDA provider."
```

## Open questions

- saturn's driver: it must be 580 or newer for CUDA 13. If it is older, the check falls back to the CPU and says why.
- The image is about 1.8 GB larger. cuDNN is the biggest part (842 MB). Trimming cuDNN files the CUDA provider never
  opens could save space, but which ones are safe needs a GPU run. This plan ships all of cuDNN and leaves trimming
  to a later task.
- The normal image has no `:<version>` tag today. This task adds `:<version>-cuda` only, as asked.
- The CUDA build is slow (the full `tests/lib` run plus large layers). If the GitHub cache (10 GB per repo) fills up,
  the -cuda job uses `cache-to: mode=min`.
