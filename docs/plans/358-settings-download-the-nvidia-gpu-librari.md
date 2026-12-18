# 358: download the NVIDIA GPU libraries so analysis runs on the graphics card

## Goal

Coral ships only the CPU build of ONNX Runtime (`Microsoft.ML.OnnxRuntime` 1.32.0). PR #210 already picks CUDA when the
loaded ONNX Runtime has it and its outputs match the CPU's (ProviderCheck). This task lets an admin download the GPU
build of ONNX Runtime plus the CUDA and cuDNN files it loads, straight from nuget.org and NVIDIA, into Coral's data
folder. At start Coral loads that build when it is there and matches the pinned versions. One mechanism serves the
Docker server and a server run on Windows or Linux. Coral.Desktop has no embedded server yet (SingleInstance.cs: "later");
when it gets one, it calls the same loader. Its Settings UI is a later task.

Coral offers it at the moment it matters: when a music folder with more than 1,000 tracks is added and a usable NVIDIA
card is found, a dialog asks before the scan starts. Settings › Sound analysis keeps the option for later.

On saturn's RTX 3080 CUDA took 127 ms per track against 318 ms on the CPU (PR #210).

## What was measured for this plan

- `Microsoft.ML.OnnxRuntime.Gpu.Linux` 1.32.0 (nupkg 246 MB, sha256 `3d01949b…`): `libonnxruntime.so` (38 MB, RUNPATH
  `$ORIGIN`), `libonnxruntime_providers_shared.so`, `libonnxruntime_providers_cuda.so` (289 MB). The CUDA provider's
  NEEDED: `libcublasLt.so.13`, `libcublas.so.13`, `libcurand.so.10`, `libcudart.so.13`, `libcuda.so.1` (the driver).
  It has **no RUNPATH**, so Coral must load the CUDA files itself before ONNX Runtime opens the provider (see Loading).
  `libonnxruntime_providers_tensorrt.so` is not taken.
- `Microsoft.ML.OnnxRuntime.Gpu.Windows` 1.32.0: nupkg 155 MB (onnxruntime.dll, onnxruntime_providers_shared.dll,
  onnxruntime_providers_cuda.dll).
- NVIDIA redist (CUDA 13.0.2 manifest): cudart 13.0.96 (1.5 MB Linux / 2.9 MB Windows), cublas 13.1.0.3 (839 MB tar.xz
  / 404 MB zip), curand 10.4.0.35 (86 MB / 55 MB). cuDNN 9.29.0.40 `cuda13` variant: 842 MB tar.xz / 1,300 MB zip.
  Each manifest entry has `relative_path`, `size` and `sha256`.
- Download total: about 2.0 GB on Linux, 1.9 GB on Windows. The installed size (only the libraries taken) is measured
  by `pin.py` and written into the pinned file.
- The pinned file holds three totals per platform: `downloadBytes` (sum of the archives), `installedBytes` (sum of the
  files kept) and `spaceBytes` = `installedBytes` + the largest archive (the most disk the download uses at once: one
  archive is on disk next to the files already kept). The free-space check uses `spaceBytes`. The offer dialog's
  "This needs X of space" shows `spaceBytes`. Settings' "Download X of files" shows `downloadBytes`. The screenshots
  use 3.2 GB (fake) and 2.0 GB (the sum of the measured Linux archives).
- Each archive in the pinned file also has what the user sees before the download: `title` ("cuBLAS"), `does` (one
  short sentence), `owner` ("NVIDIA" or "Microsoft") and `source` (the host it comes from). The server sends this list
  to the client; the files dialog shows it as it is.
- Facts from task 355 kept: CUDA 13, driver 580 or newer, Turing (compute capability 7.5) or newer, cuDNN 9 loaded with
  dlopen, cufft not needed, TensorRT not used.

## What changes

### 1. The pinned file: `src/lib/Coral.Inference/GpuRuntime/gpu-runtime.json`

One file, embedded as a resource, per platform (`linux-x64`, `win-x64`):

```json
{
  "onnxRuntime": "1.32.0",
  "minDriver": "580",
  "minComputeCapability": "7.5",
  "platforms": {
    "linux-x64": {
      "archives": [
        { "name": "onnxruntime-gpu", "title": "ONNX Runtime GPU", "does": "Runs the analysis models on the graphics card.",
          "owner": "Microsoft", "source": "nuget.org", "url": "https://api.nuget.org/v3-flatcontainer/microsoft.ml.onnxruntime.gpu.linux/1.32.0/microsoft.ml.onnxruntime.gpu.linux.1.32.0.nupkg",
          "size": 245984223, "sha256": "3d01949bc846d41961b37988d1e63d782a6effcb93b650a6e0577fef982d38b5", "format": "zip",
          "files": ["runtimes/linux-x64/native/libonnxruntime.so", "…providers_shared.so", "…providers_cuda.so"] },
        { "name": "cudart", "url": "https://developer.download.nvidia.com/compute/cuda/redist/cuda_cudart/linux-x86_64/cuda_cudart-linux-x86_64-13.0.96-archive.tar.xz",
          "size": 1487960, "sha256": "…", "format": "tar.xz", "files": ["*/lib/libcudart.so.13*"] }
        // cublas (libcublas.so.13*, libcublasLt.so.13*), curand (libcurand.so.10*), cudnn (libcudnn*.so.9*)
      ],
      "load": ["libcudart.so.13", "libcublasLt.so.13", "libcublas.so.13", "libcurand.so.10", "libcudnn.so.9", "…cudnn sub-libraries"]
    },
    "win-x64": { … the same with .zip archives and *64_13.dll / cudnn*64_9.dll … }
  }
}
```

- Every URL, size and sha256 is copied from the nuget.org flat container and NVIDIA's `redistrib_*.json`; nothing is
  re-hosted.
- `files` are the only entries taken from each archive. The archive's other files (headers, static libraries, the
  TensorRT provider) are skipped while reading the stream.
- Each extracted file's size and sha256 are also pinned (`installed` list), so a start-up check can tell a complete
  install from a damaged one without hashing 2 GB: the start check compares sizes and a small `installed.json` stamp; a
  full hash runs only after a download.
- A small script, `src/tools/gpu-runtime/pin.py`, writes the file from the version numbers (reads the manifests and the
  nupkg, extracts once, hashes). It is how the file is updated when ONNX Runtime moves.

### 2. Detection (`Coral.Inference/GpuRuntime/NvidiaGpu.cs`)

- Only on linux-x64 and win-x64 (`RuntimeInformation`). Elsewhere: `state: none` and the option is hidden.
- Loads the driver library with `NativeLibrary.TryLoad`: `libcuda.so.1` on Linux, `nvcuda.dll` on Windows. No extra
  tools. Calls `cuInit`, `cuDriverGetVersion` (≥ 13000 means the driver runs CUDA 13, i.e. 580 or newer),
  `cuDeviceGetCount`, `cuDeviceGetName` and `cuDeviceGetAttribute` (compute capability ≥ 7.5).
- Results: no library or no device → `none`. A device older than Turing → `none`. Driver too old → `driverTooOld` with
  the minimum. Else the card's name. Behind an `INvidiaDriver` interface so tests use fakes.
- In Docker the driver library only exists with `--gpus all` (the NVIDIA container toolkit mounts it). The image sets
  `NVIDIA_DRIVER_CAPABILITIES=compute,utility` so `docker run --gpus all` gives CUDA access with no extra flags.

### 3. Download (`Coral.Services/GpuRuntimeService.cs`, a hosted worker)

- One owner: a `BackgroundService` reading a `Channel<GpuCommand>` (Start, Cancel, Remove). Its state is an immutable
  `GpuRuntimeState` record swapped in one step; the API reads it. No locks.
- Downloads each archive with `HttpClient` into `<data>/gpu-runtime/.staging-<random>/`, hashing while it streams
  (`IncrementalHash`). Progress = bytes received over the pinned total, updated in the state every 250 ms.
- After an archive's sha256 matches, it extracts only the pinned files (zip: `System.IO.Compression`; tar.xz: see open
  question 1), checks each file's size and sha256, and deletes the archive at once to keep disk use low.
- When all are done: writes `installed.json` (the pinned file's version and the file list), then renames the staging
  folder to `<data>/gpu-runtime/<onnxruntime version>/` in one step. Any failure or Cancel deletes the staging folder:
  nothing is half installed. A staging folder left by a crash is deleted at start.
- Before starting it checks free space (pinned download size + installed size); not enough → `failed: space`.
- Failure reasons sent to clients: `download` (network, HTTP error, cancelled by the server stopping), `checksum`,
  `space`. The full error goes to the log.
- `Paths.Data` is under `/data` in Docker and Coral's app data folder on the desktop, so updates keep the files.
- Remove: deletes the folder. On Windows a loaded DLL can't be deleted, so when the GPU build is loaded Remove writes a
  `remove` marker and the folder is deleted at the next start, before anything loads (state `removeRestart`).

### 4. Loading (`Coral.Inference/GpuRuntime/OnnxRuntimeLoader.cs`)

- At start, before any ONNX Runtime call, `Program.cs` calls `OnnxRuntimeLoader.Install()`. It sets `NativeLibrary.SetDllImportResolver` on the
  `Microsoft.ML.OnnxRuntime` assembly for the name `onnxruntime`.
- The resolver decides when ONNX Runtime is first used, not at start. If `installed.json` matches the pinned file and the
  sizes match, it first loads the CUDA and cuDNN libraries in the pinned `load` order with `NativeLibrary.Load` (so the
  CUDA provider's NEEDED names are already in the process), then returns the GPU `libonnxruntime.so` /
  `onnxruntime.dll` from that folder. ONNX Runtime finds `providers_cuda` next to itself. Else it returns 0 and .NET
  loads the bundled CPU build.
- Because the choice is made at first use, **no restart is needed when ONNX Runtime has not loaded yet** in this process.
  That is the case on first run: the dialog holds the scan, so nothing has been analysed. The resolver records which
  build it loaded (`LoadedBuild: Cpu | Gpu | NotLoaded`). Status says `restartNeeded` only when the CPU build is
  already loaded.
- PR #210's check still decides. The loader logs one line of its own before it (all new, — → after):
  - — → "The GPU files are not installed. Analysis runs on the CPU."
  - — → "The GPU files are for ONNX Runtime 1.31.0. This Coral uses 1.32.0. Analysis runs on the CPU."
  - — → "The GPU files are damaged. Analysis runs on the CPU."
  - — → "Loaded the GPU build of ONNX Runtime 1.32.0."
  - PR #210's own lines stay as they are (out of scope here).
- A GPU build loaded but the check fell back → state `notUsed` (the reason is in the log).

### 5. Restart

- `POST /api/gpu/restart` calls `IHostApplicationLifetime.StopApplication()`. Today that only brings Coral back in
  Docker with a restart policy of `unless-stopped` or `always` (the README's compose file gets one if it lacks it). A
  server run by hand or as a service without restart stays stopped, and the dialog says "Start Coral again to finish."
  after 60 s. Nothing in Coral.Desktop changes. See open question 2.

### 6. Holding the scan for the question

- `POST /api/music-folders` (and onboarding's add) counts the folder's audio files first (the indexer's extensions,
  stops counting at 1,001). The offer applies when: count > 1,000, detection says usable, the files are not installed,
  and the admin has not said No before (`Inference:GpuOffer = Declined`, saved in the config file).
- When it applies, the folder is added but **its scan is not queued**. The response gets `gpuOffer: { spaceBytes, restart }`.
  The server also keeps a "held" flag for the folder, so a scheduled scan or a restart does not start it early.
- Answers:
  - `POST /api/gpu/offer/decline`: saves Declined and queues the held scans now (CPU).
  - `POST /api/gpu/download` with `{ scanAfter: true }`: starts the download. Held scans stay held. When it ends:
    - installed and ONNX Runtime not loaded yet → the held scans are queued; analysis uses the GPU.
    - installed and the CPU build already loaded → state `restartNeeded`; scans stay held until the restart (the client
      shows Restart). After the restart, held scans are queued at start.
    - failed or cancelled → the held scans are queued at once on the CPU and the dialog says so.
- If the admin closes the browser mid-download, the server still finishes the steps above.

### 7. API (`GpuController`, `api/gpu`, admin only, `ApiError` for errors)

- `GET /api/gpu` → `GpuStatusDto { state, gpu, minDriver, downloadBytes, files, download, reason, heldScans }`.
  `files`: the pinned list for this platform (`title, does, owner, source, bytes`). `download` while downloading:
  `{ item, index, count, doneBytes, totalBytes }` for the current file.
  `state`: `none | driverTooOld | available | downloading | restartNeeded | inUse | notUsed | failed | removeRestart`.
- `POST /api/gpu/download` (body `{ scanAfter }`) → 202; 409 if already downloading or installed; 400 when not usable.
- `POST /api/gpu/cancel` → 204. `DELETE /api/gpu` (remove) → 204 or 202 when it needs a restart.
- `POST /api/gpu/offer/decline` → 204. `POST /api/gpu/restart` → 202.
- `AddMusicFolder` response (`MusicFolderDto`) gains nullable `gpuOffer { spaceBytes, restart }`. `restart` is true
  when ONNX Runtime is already loaded in this process, so the GPU build needs a restart. This is an addition: minor bump in `VERSION`.
- Regenerate `openapi.json` (build), `schema.d.ts` (`bun generate-client`) and `Models.g.cs` (`generate-models.py`).
- Progress: the client polls `GET /api/gpu` every second while downloading (as Sound analysis polls today). No hub.

### 8. Coral.Web (designed on this branch; see Designs)

- `src/ui/GpuOffer.tsx`: the dialog, shown after Add in first-run setup (`Auth.tsx` AddMusic) and Settings › Music
  folders, when the add response has `gpuOffer`. Steps: offer → files (Yes) → downloading (Download) → (restart) →
  closes; or failed. Settings' Download opens the same files step.
- The files step lists each archive: its title and size, what it does, and "owner · source". The downloading step
  shows "Downloading: <title>", that file's bar, "41% · 352 MB of 839 MB" and "File 3 of 5". So the status carries the
  current file (`item`, `index`, `count`, `doneBytes`, `totalBytes`), not only a total.
- Settings › Sound analysis: a "Graphics card" group under Tracks at once, only when `state` is not `none`.
- `src/lib/gpu.ts`: the status query, byte format, actions.
- `Dialog` gains `single` (one button) and `cancelLabel` ("No").
- The `?gpu=` / `?gpuOffer=` design switches are removed when the API is wired.
- `docs/design/web/README.md`: the dialog and the group are written into the Settings section after approval.

### 9. Upkeep

- **CI (no GPU)**, a test in `Coral.Inference.Tests`: the pinned `onnxRuntime` equals the `Microsoft.ML.OnnxRuntime`
  version in `Coral.Inference.csproj` (read from the assembly's `AssemblyInformationalVersion` or the csproj), and
  each nuget.org URL contains that version. The NVIDIA URLs carry their own versions and are checked by the scheduled
  job only. Runs in the existing `dotnet.yml`.
- **Scheduled check**, `.github/workflows/gpu-runtime-urls.yml` (weekly + manual): for each pinned archive, a HEAD
  for size and a full GET piped to `sha256sum` (about 4 GB per run, so weekly). Fails the run when any differs.

### 10. Licences (for the PR text)

- ONNX Runtime GPU packages: MIT (the nupkg's LICENSE), with ThirdPartyNotices.
- CUDA runtime, cuBLAS, cuRAND: NVIDIA CUDA Toolkit EULA (manifest `license: "CUDA Toolkit"`); these are in its
  Attachment A redistributable list. The user's own Coral downloads them from NVIDIA to their machine; Coral does not
  redistribute them.
- cuDNN: the NVIDIA cuDNN Software License Agreement (Supplement to the NVIDIA SLA); download for use on the user's
  machine.
- The PR quotes the exact sections and links them.

## Files

- New: `src/lib/Coral.Inference/GpuRuntime/{gpu-runtime.json, GpuRuntimePins.cs, NvidiaGpu.cs, OnnxRuntimeLoader.cs, ArchiveExtractor.cs}`
- New: `src/lib/Coral.Services/GpuRuntimeService.cs`, `src/server/Coral.Api/Controllers/GpuController.cs`
- Changed: `src/server/Coral.Api/Program.cs` (loader, worker), `MusicFoldersController.cs`, `OnboardingController.cs`,
  `LibraryService.cs` (held scans), `InferenceService.cs` (log reason), `Coral.Configuration` (`Inference:GpuOffer`),
  `Dockerfile` (NVIDIA env), `VERSION`, `openapi.json`, `schema.d.ts`, `Models.g.cs`
- New: `src/tools/gpu-runtime/pin.py`, `.github/workflows/gpu-runtime-urls.yml`
- Desktop: none in this task.
- Web: `src/ui/GpuOffer.tsx`, `src/lib/gpu.ts`, `src/ui/Dialog.tsx`, `src/pages/Settings.tsx`, `src/pages/Auth.tsx`,
  `src/index.css`, `e2e/gpu.spec.ts`, `e2e/mock-api.ts`
- Docs: `docs/design/web/README.md`

## Tests

- Unit (`tests/lib/Coral.Inference.Tests`, `Coral.Services.Tests`), all with fakes:
  - Detection: fake `INvidiaDriver` → none / old card / driver too old / usable; non-x64 → none.
  - Pins: the file parses; one entry per platform; version matches the csproj (the CI check).
  - Download: a fake `HttpMessageHandler` serving small zip and tar.xz archives with pinned hashes → installed; wrong
    hash → `failed: checksum` and no folder; cancel mid-stream → no folder; a crash-left staging folder is cleaned.
  - Resolver choice: install stamp matches → GPU path; other version, missing file, wrong size, remove marker → CPU.
  - Offer: count > 1,000 + usable + not declined → held and offered; each other case → scanned at once; decline,
    download success (loaded / not loaded), failure → the held scans run.
- Web e2e (`e2e/gpu.spec.ts`, mocked): the offer after Add, Yes → progress → closes; No; failure; Settings states.
- Real GPU (operator, written in the PR): saturn (Windows, RTX 3080, driver 621) with Coral.Api run by
  `dotnet run --project src/server/Coral.Api` and a scratch data folder (restart = stop and run again), and Docker `docker run --gpus all` on a Linux NVIDIA host: add a folder with > 1,000 tracks, Yes, watch the
  progress, check the log line "Analysis runs on the GPU with ONNX Runtime's CUDA provider.", time per track, Remove,
  restart, check it is back on the CPU. Then pull the network mid-download and check nothing is left in
  `<data>/gpu-runtime`.

## Copy (every line new: — → after)

Dialog after adding a folder:
- — → "Use the graphics card?" (title)
- — → "Coral can scan your library faster with your graphics card. This needs 3.2 GB of space." (X = the pinned
  `spaceBytes`)
- — → "Coral must restart once." added as a third sentence only when `gpuOffer.restart` is true. On first run it is
  false, since ONNX Runtime has not loaded yet.
- — → "No" / "Yes"
- — → "Files to download" (title), "Coral downloads these files from their owners.", "Cancel" / "Download"
- — → one row per file, from the pinned file:
  - "ONNX Runtime GPU" · "Runs the analysis models on the graphics card." · "Microsoft · nuget.org"
  - "CUDA Runtime" · "Lets programs use the graphics card." · "NVIDIA · developer.download.nvidia.com"
  - "cuBLAS" · "Does the maths for the models." · "NVIDIA · developer.download.nvidia.com"
  - "cuRAND" · "Makes random numbers for the models." · "NVIDIA · developer.download.nvidia.com"
  - "cuDNN" · "Runs the layers of the models." · "NVIDIA · developer.download.nvidia.com"
- — → "Graphics card" (title), "Downloading: cuBLAS", "41% · 352 MB of 839 MB", "File 3 of 5", "Cancel"
  ("Downloading: <item>" is the user's own wording, kept with its colon)
- — → "Restart Coral" (title), "The download is done. Restart Coral to start the scan.", "Restart"
- — → "Coral is restarting. The scan starts after that." (while it restarts)
- — → "Start Coral again to finish." (when the server is not back after 60 s)
- — → "Download failed" (title), "Coral scans your library on the CPU.", "OK"

Settings › Sound analysis:
- — → "Graphics card" (group header); the row title is the card's name ("NVIDIA GeForce RTX 3080")
- — → "Download 2.0 GB of files to use it." (X = the pinned `downloadBytes`) + "Download"
- — → "Downloading: cuBLAS", the file's bar, "41% · 352 MB of 839 MB · File 3 of 5" + "Cancel"
- — → "Restart Coral to use it." + "Remove"
- — → "Analysis runs on this card." (with a check) + "Remove"
- — → "Coral can’t use this card. Analysis runs on the CPU." + "Remove"
- — → "The download stopped. Try again." / "The files were damaged. Try again." / "The server is out of space." +
  "Try again"
- — → "Update the NVIDIA driver to version 580 or newer."
- — → "Restart Coral to remove the files."
- "More is faster. It uses more of the server’s processor. The server has 20 cores." → "More is faster. It uses
  more of the server’s CPU. The server has 20 cores." (the user asked for "CPU" over "processor")
- — → footer "Analysis is about 2 times faster on the graphics card. The files come from NVIDIA and Microsoft."
- — → Remove dialog "Remove the files?", "Analysis runs on the CPU after Coral restarts.", "Cancel" / "Remove"

## Designs

The UI is built on this branch with fake states (dev builds only): `/settings/sound-analysis?gpu=<state>` and
`/settings/folders?gpuOffer=<step>` (the same dialog shows in first-run setup). Screenshots are on the kiruna task.

## Assumptions

- "Before the scan starts" means the whole scan of the new folder waits for the answer (reading tags too), as the user
  wrote. The 1,000 count is audio files in the folder, counted before the scan.
- "Restart Coral" in the web dialog restarts the server (`POST /api/gpu/restart`). It shows only when ONNX Runtime is
  already loaded. On first run it has not loaded, so the scan starts on the GPU as soon as the download is done.
- Cancel in the download dialog counts as a failed download: the scan runs on the CPU. The offer does not show
  again (same as No).
- A Remove asks first: 2 GB is slow to download again.

## Open questions

1. **tar.xz on Linux.** .NET has no xz decoder. Options: add a package (SharpCompress, MIT) or run the system `xz`
   (not in the Docker image today; adding `xz-utils` is 300 KB). Plan: SharpCompress, added when the build starts.
2. **Restart in Docker.** The server can only stop itself; Docker brings it back only with a restart policy. Plan: keep
   the Restart button, document `restart: unless-stopped`, and when the server does not come back within 60 s the
   dialog says "Start Coral again to finish." Alternative: no button, only the text.
3. **cuDNN sub-libraries.** cuDNN 9 dlopens several engines (`ops`, `cnn`, `adv`, `graph`, `engines_*`, `heuristic`).
   Plan: take them all (the 842 MB archive holds about 1.1 GB of them); the operator run on saturn can show which ones
   load, and unused ones can be dropped later.
4. **CUDA minor version.** Pinned to CUDA 13.0.2 (what the driver-580 minimum promises). Newer 13.x would also work
   with minor version compatibility.
