# 358: download the NVIDIA GPU libraries so analysis runs on the GPU

## Goal

Coral ships only the CPU build of ONNX Runtime (`Microsoft.ML.OnnxRuntime` 1.32.0). PR #210 already picks CUDA when the
loaded ONNX Runtime has it and its outputs match the CPU's (ProviderCheck). This task lets an admin download the GPU
build of ONNX Runtime plus the CUDA and cuDNN files it loads, straight from nuget.org and NVIDIA, into Coral's data
folder. At start Coral loads that build when it is there and matches the pinned versions. One mechanism serves the
Docker server and a server run on Windows or Linux. Coral.Desktop doesn't host the server yet (SingleInstance.cs: "later");
the loader is set up in `CoralServer.Build`, which `CoralHost.StartEmbedded` also uses, so an embedded server gets it
too. The desktop Settings UI is a later task.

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
  archive is on disk next to the files already kept). The free-space check uses `spaceBytes` (a server with less
  space gets "The server is out of space."). The offer dialog's "This needs X of space" and Settings' "Download X of
  files" both show `downloadBytes`, as the user asked: on Linux 2,014,709,167 bytes, shown as "2 GB" (the sum of the
  five measured archives above; the screenshots use this number).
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
        { "name": "onnxruntime-gpu", "title": "ONNX Runtime GPU", "does": "Runs the analysis models on the GPU.",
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
- Each extracted file's path in the archive, installed name, size and sha256 are pinned in the archive's `files`. The
  extractor checks size and sha256 as it writes. A start compares the `installed.json` stamp and each file's size, so it
  never hashes 2 GB. The installed names are the libraries' SONAMEs on Linux (pin.py reads them from the ELF files,
  skipping `lib/stubs`). `load` is the CUDA and cuDNN libraries ordered so each comes after the ones it needs (pin.py
  reads ELF NEEDED and PE imports).
- `src/tools/gpu-runtime/pin.py <cache>` writes the file from the version numbers (reads the manifests and the
  nupkgs, downloads into the cache, checks NVIDIA's sha256, hashes the kept files). It is how the file is updated when
  ONNX Runtime moves. Measured: linux-x64 downloads 2,014,709,167 bytes, keeps 1,919,261,960, needs 2,761,370,984 at
  most; win-x64 1,916,801,262 / 1,411,880,376 / 2,712,163,339. No kept library needs a file outside the list (nvrtc
  isn't needed).

### 2. Detection (`Coral.Inference/GpuRuntime/NvidiaGpu.cs`)

- Only on linux-x64 and win-x64 (`RuntimeInformation`). Elsewhere: `state: none` and the option is hidden.
- `CudaDriver` loads the driver library with `NativeLibrary.TryLoad`: `libcuda.so.1` on Linux, `nvcuda.dll` on Windows. No extra
  tools. Calls `cuInit`, `cuDriverGetVersion` (≥ 13000 means the driver runs CUDA 13, i.e. 580 or newer),
  `cuDeviceGetCount`, `cuDeviceGetName` and `cuDeviceGetAttribute` (compute capability ≥ 7.5).
- Results: no library or no device → `none`. A device older than Turing → `none`. Driver too old → `driverTooOld` with
  the minimum. Else the card's name. Behind an `INvidiaDriver` interface so tests use fakes.
- In Docker the driver library only exists with `--gpus all` (the NVIDIA container toolkit mounts it). The image sets
  `NVIDIA_DRIVER_CAPABILITIES=compute,utility` so `docker run --gpus all` gives CUDA access with no extra flags.

### 3. Download (`Coral.Services/GpuRuntimeService.cs`, run by `GpuRuntimeWorker` in `Coral.Api/GpuRuntimeSetup.cs`)

- One owner: `RunAsync` reads a channel of commands (Start, Cancel, Remove, and the download's Finished). The phase
  is an immutable record only the loop writes; the running download writes only its progress record. No locks.
- Downloads each archive with `HttpClient` into `<data>/gpu-runtime/.staging-<random>/`, hashing while it streams
  (`IncrementalHash`). Progress = bytes received over the pinned total, updated in the state every 250 ms.
- After an archive's sha256 matches, it extracts only the pinned files (zip: `System.IO.Compression`; tar.xz:
  SharpCompress's `XZStream` under .NET's `TarReader`), checks each file's size and sha256, and deletes the archive at
  once to keep disk use low. A read that gets no data for 60 s fails the download.
- Nothing is written outside the staging folder: a file is only written under its pinned name, which must be a plain
  file name (no "..", no separators, not rooted), and only regular entries are read, so links are never made or
  followed. An entry the archive names "../x" or "/x" still lands inside, under its pinned name. This holds without
  the hash pins. Tests: `Extract_RefusesAPinnedNameThatLeavesTheFolder` (7 names), `Extract_EntriesNamedOutside...`
  and `Extract_NeverFollowsALink` on `Fixtures/gpu-hostile.tar.xz`, and a zip with "../../outside.dll".
- Files for another ONNX Runtime (an older or newer Coral downloaded them) never load. They are deleted at start, after
  the log line that names them ("The GPU files are for ONNX Runtime 1.31.0. …"), and again before a download's
  free-space check, so about 2 GB never stays behind. New log line: — → "Removed the GPU files for ONNX Runtime
  1.31.0."
- When all are done: writes `installed.json` (the pinned file's version and the file list), then renames the staging
  folder to `<data>/gpu-runtime/<onnxruntime version>/` in one step. Any failure or Cancel deletes the staging folder:
  nothing is half installed. A staging folder left by a crash is deleted at start.
- Before starting it checks free space against the pinned `spaceBytes` (installed + the largest archive); less →
  `failed: space`. A full disk during the download is `space` too. The tests use the same rule (one byte less fails,
  exactly `spaceBytes` passes).
- Failure reasons sent to clients: `download` (network, HTTP error, cancelled by the server stopping), `checksum`,
  `space`. The full error goes to the log.
- `Paths.Data` is under `/data` in Docker and Coral's app data folder on the desktop, so updates keep the files.
- Remove: deletes the folder. On Windows a loaded DLL can't be deleted, so when the GPU build is loaded Remove writes a
  `remove` marker and the folder is deleted at the next start, before anything loads (state `removeRestart`).

### 4. Loading (`Coral.Inference/GpuRuntime/OnnxRuntimeLoader.cs`)

- At start, before any ONNX Runtime call, `CoralServer.Build` (`AddGpuRuntime`) calls `OnnxRuntimeLoader.Install()`.
  It first cleans the folder (staging folders a stopped download left, an install Remove marked). It sets `NativeLibrary.SetDllImportResolver` on the
  `Microsoft.ML.OnnxRuntime` assembly for the name `onnxruntime`.
- The resolver runs when ONNX Runtime is first used. If `installed.json` matches the pinned file and the
  sizes match, it first loads the CUDA and cuDNN libraries in the pinned `load` order with `NativeLibrary.Load` (so the
  CUDA provider's NEEDED names are already in the process), then returns the GPU `libonnxruntime.so` /
  `onnxruntime.dll` from that folder. ONNX Runtime finds `providers_cuda` next to itself. Else it returns 0 and .NET
  loads the bundled CPU build.
- The user's flow is followed: after a download Coral always restarts once, then the scan runs on the GPU. The loader
  only reads the install stamp at start (the files a running Coral sees never change under it). Status is
  `restartNeeded` from the end of the download until the restart. The resolver records which build it loaded
  (`LoadedBuild: Cpu | Gpu`) for the status.
- PR #210's check still decides. The loader logs its own lines (all new, — → after):
  - — → "The GPU files are not installed. Analysis runs on the CPU."
  - — → "The GPU files are for ONNX Runtime 1.31.0. This Coral uses 1.32.0. Analysis runs on the CPU."
  - — → "The GPU files are damaged. Analysis runs on the CPU."
  - — → "Loading the GPU build of ONNX Runtime 1.32.0." (at start, when installed)
  - — → "Loaded the GPU build of ONNX Runtime 1.32.0." (at first use)
  - — → "Couldn't load the GPU build of ONNX Runtime. Analysis runs on the CPU. Error <message>"
  - — → "Removed the GPU files." (at start, after Remove)
  - PR #210's own lines stay as they are (out of scope here).
- A GPU build loaded but the check fell back → state `notUsed` (the reason is in the log).

### 5. Restart

- `POST /api/gpu/restart` calls `IHostApplicationLifetime.StopApplication()` after the response, with exit code 3 (so
  `on-failure` also restarts). Today that only brings Coral back in
  Docker with a restart policy of `unless-stopped` or `always` (docker-compose.yml already has `unless-stopped`). A
  server run by hand or as a service without restart stays stopped, and the dialog says "Start Coral again to finish."
  after 60 s. Nothing in Coral.Desktop changes. See open question 2.

### 6. Holding the scan for the question

- `POST /api/music-folders` (the web's first-run setup and Settings both use it) counts the folder's audio files first
  (the indexer's extensions, stops counting at 1,001). The offer applies when: count > 1,000, the status is
  `available` (usable GPU, no files, no download), and the admin has not said No before (`Inference:GpuOfferDeclined`,
  saved in the config file). `POST /api/Onboarding/register` (no client in this repo calls it for the offer) is
  unchanged.
- When it applies, the folder is added with **`MusicLibrary.ScanHeld = true`** (a database column, migration
  `AddMusicLibraryScanHeld`) and its scan is not queued. The response gets `gpuOffer: { downloadBytes }`. `ScanWorker`
  skips any scan job for a held folder (scheduled scans, the file watcher, Scan all), so nothing starts it early.
- Releasing means: clear `ScanHeld` and queue a `LibraryAdded` scan. Only the loop releases (start, Decline, a failed or
  cancelled download all go through it), and a folder is queued only by the update that flips its flag from true to
  false, so Cancel then Decline (the web dialog sends both) queues one scan. Every start releases all held folders (the
  service's loop does it first; `Ready` completes after). After a finished download the GPU build is loaded by then;
  after an interrupted one the staging folder is gone and the scan runs on the CPU.
- Answers:
  - `POST /api/gpu/offer/decline`: saves Declined and queues the held scans now (CPU).
  - `POST /api/gpu/download` (no body): starts the download. Held scans stay held. When it ends:
    - installed → state `restartNeeded`. The scans stay held, and no analysis starts on the CPU. The client shows
      Restart. At the next start the GPU build loads and the held scans are released.
    - failed or cancelled → the held scans are queued at once on the CPU and the dialog says so.
- If the admin closes the browser mid-download, the server still finishes the steps above.
- No path leaves a folder unscanned:
  - Page closed or reloaded with the offer open: `GET /api/gpu` has `heldScans`, and the signed-in app
    (`HeldScanOffer`, admins) shows the offer again on any page, at the step the server is at (the question, the
    download, or Restart). Closed by hand, it stays closed on that page until no scan waits.
  - Remove (also while waiting for the restart) releases the held scans: the files they waited for are going.
  - A start or another step of the offer that fails: a download that runs or waits for the restart keeps its step;
    else the dialog sends No (the scans run on the CPU) and says "Download failed".
  - Every start releases them.

### 7. API (`GpuController`, `api/gpu`, admin only, `ApiError` for errors)

- `GET /api/gpu` → `GpuStatusDto { state, gpu, minDriver, downloadBytes, files, download, reason, heldScans }`.
  `files`: the pinned list for this platform (`title, does, owner, source, bytes`). `download` while downloading:
  `{ item, index, count, doneBytes, totalBytes }` for the current file.
  `state`: `none | driverTooOld | available | downloading | restartNeeded | inUse | notUsed | failed | removeRestart`.
- `POST /api/gpu/download` → 202; 409 if already downloading or installed; 400 when not usable.
- `POST /api/gpu/cancel` → 204. `DELETE /api/gpu` (remove) → 204, 202 when it needs a restart, 409 while a download
  runs (cancel it first: the download owns the staging folder and the phase). A second download start while one runs
  is also 409.
- `POST /api/gpu/offer/decline` → 204. `POST /api/gpu/restart` → 202.
- `AddMusicFolder` response (`MusicFolderDto`) gains nullable `gpuOffer { downloadBytes }`. This is an addition: minor bump in `VERSION`.
- Regenerate `openapi.json` (build), `schema.d.ts` (`bun generate-client`) and `Models.g.cs` (`generate-models.py`).
- Progress: the client polls `GET /api/gpu` every second while downloading (as Sound analysis polls today). No hub.

### 8. Coral.Web (designed on this branch; see Designs)

- `src/ui/GpuOffer.tsx`: the dialog. First-run setup (`Auth.tsx` AddMusic) opens it when the add answers `gpuOffer`.
  In the signed-in app `HeldScanOffer` (in `App.tsx`) opens it whenever `heldScans` > 0, so Music folders' add only
  refreshes the status. Steps: offer → files (Yes) → downloading (Download) → restart →
  closes; or failed. Settings' Download opens the same files step.
- The files step lists each archive: its title and size, what it does, and "owner · source". The downloading step
  shows "Downloading: <title>", that file's bar, "41% · 352 MB of 839 MB" and "File 3 of 5". So the status carries the
  current file (`item`, `index`, `count`, `doneBytes`, `totalBytes`), not only a total.
- Settings › Sound analysis: a "GPU" group under Tracks at once, only when `state` is not `none`.
- `src/lib/gpu.ts`: the status query (every second while downloading), byte format, actions. Restart waits with a
  plain `fetch` of `/api/gpu` every 2 s (the app's client would show the offline card meanwhile) and closes when
  Coral answers from a new start.
- `Dialog` gains `single` (one button) and `cancelLabel` ("No").
- The `?gpu=` / `?gpuOffer=` design switches are removed when the API is wired.
- `docs/design/web/README.md`: the GPU group, Files to download and the GPU offer are in the Settings section.

### 9. Upkeep

- **CI (no GPU)**, `GpuRuntimeTests.Pins_MatchTheOnnxRuntimePackageInTheBuild` in `Coral.Inference.Tests`: the pinned `onnxRuntime` equals the `Microsoft.ML.OnnxRuntime`
  version in `Coral.Inference.csproj` (read from the assembly's `AssemblyInformationalVersion` or the csproj), and
  each nuget.org URL contains that version. The NVIDIA URLs carry their own versions and are checked by the scheduled
  job only. Runs in the existing `dotnet.yml`.
- **Scheduled check**, `.github/workflows/gpu-runtime-urls.yml` (weekly + manual, `contents: read`) runs
  `src/tools/gpu-runtime/check_pins.py`. It downloads no archive. It compares the pinned file with the published
  metadata: NVIDIA's redist manifests (`redistrib_<cuda>.json`, `redistrib_<cudnn>.json`: size and sha256 per
  `relative_path`), and for nuget.org the registration leaf (`packageContent` must be the pinned URL), its catalog entry
  (`packageHash`, SHA512 base64, and `packageSize`) and a HEAD on the flat-container URL (`Content-Length`). nuget.org
  publishes SHA512, so pin.py also pins each nupkg's `sha512` in that form. One line per archive, one line per
  mismatch, exit 1 when any differs or can't be read. About 3 seconds.

### 10. Licences (for the PR text)

- ONNX Runtime GPU packages: MIT (the nupkg's LICENSE), with ThirdPartyNotices.
- CUDA runtime, cuBLAS, cuRAND: NVIDIA CUDA Toolkit EULA (manifest `license: "CUDA Toolkit"`); these are in its
  Attachment A redistributable list. The user's own Coral downloads them from NVIDIA to their machine; Coral does not
  redistribute them.
- cuDNN: the NVIDIA cuDNN Software License Agreement (Supplement to the NVIDIA SLA); download for use on the user's
  machine.
- The PR quotes the exact sections and links them.

## Files

- New: `src/lib/Coral.Inference/GpuRuntime/{gpu-runtime.json, GpuRuntimePins.cs, NvidiaGpu.cs, GpuRuntimeFolder.cs,
  OnnxRuntimeLoader.cs, ArchiveExtractor.cs}`; `Coral.Inference.csproj` embeds the json and adds SharpCompress 0.50.12
  (MIT, for xz).
- New: `src/lib/Coral.Services/GpuRuntimeService.cs`, `src/server/Coral.Api/GpuRuntimeSetup.cs` (registration, the
  worker, `ConfigGpuOfferSettings`), `src/server/Coral.Api/Controllers/GpuController.cs`
- New: `MusicLibrary.ScanHeld` and the migration `AddMusicLibraryScanHeld`
- Changed: `CoralServer.cs` (`AddGpuRuntime`), `MusicFoldersController.cs` (offer), `ScanWorker.cs` (skips held),
  `LibraryService.cs` (`AddMusicLibrary(path, holdScan)`), `InferenceService.cs` (reports the provider for the
  status), `ServerConfiguration.cs` (`Inference:GpuOfferDeclined`), `Dockerfile` (NVIDIA env), `VERSION` (1.1.0),
  `openapi.json`, `schema.d.ts`, `Models.g.cs`
- New: `src/tools/gpu-runtime/pin.py`, `src/tools/gpu-runtime/check_pins.py`, `.github/workflows/gpu-runtime-urls.yml`
- Desktop: none in this task.
- Web: `src/ui/GpuOffer.tsx`, `src/lib/gpu.ts`, `src/ui/Dialog.tsx`, `src/pages/Settings.tsx`, `src/pages/Auth.tsx`,
  `src/api/queries.ts`, `src/index.css`, `e2e/gpu.spec.ts`, `e2e/mock-api.ts`
- Tests: `tests/lib/Coral.Inference.Tests/GpuRuntimeTests.cs` (+ `Fixtures/gpu-fake.tar.xz`),
  `tests/lib/Coral.Services.Tests/GpuRuntimeServiceTests.cs`
- Docs: `docs/design/web/README.md`

## Tests

- Unit (`tests/lib/Coral.Inference.Tests`, `Coral.Services.Tests`), all with fakes:
  - Detection: fake `INvidiaDriver` → none / old card / driver too old / usable; non-x64 → none.
  - Pins: the file parses; one entry per platform; version matches the csproj (the CI check).
  - Download: a fake `HttpMessageHandler` serving small zip and tar.xz archives with pinned hashes → installed; wrong
    hash → `failed: checksum` and no folder; cancel mid-stream → no folder; a crash-left staging folder is cleaned.
  - Resolver choice: install stamp matches → GPU path; other version, missing file, wrong size, remove marker → CPU.
  - Offer: count > 1,000 + usable + not declined → held and offered; each other case → scanned at once; decline,
    download success → held until the restart, then run; failure → the held scans run on the CPU.
  - Restart (the user's review point): after an interrupted download (a staging folder left, a folder with
    `ScanHeld`), the start cleans the staging folder, clears the flag and queues the scan, and the status is
    `available`. After a finished download the start releases the scan and the status is `inUse`.
  - Free space: the check uses `spaceBytes`; the dialog and Settings show `downloadBytes`.
  - The real archives (when `CORAL_GPU_CACHE` points at pin.py's cache): Coral's extractor gives every pinned file of
    both platforms.
- Web e2e (`e2e/gpu.spec.ts`, mocked): the offer after Add, Yes → progress → closes; No; failure; Settings states.
- Real GPU (operator, written in the PR): saturn (Windows, RTX 3080, driver 621) with Coral.Api run by
  `dotnet run --project src/server/Coral.Api` and a scratch data folder (restart = stop and run again), and Docker `docker run --gpus all` on a Linux NVIDIA host: add a folder with > 1,000 tracks, Yes, watch the
  progress, check the log line "Analysis runs on the GPU with ONNX Runtime's CUDA provider.", time per track, Remove,
  restart, check it is back on the CPU. Then pull the network mid-download and check nothing is left in
  `<data>/gpu-runtime`.

## Copy (every line new: — → after)

Dialog after adding a folder:
- — → "Use your GPU?" (title; the user's "Would you like Coral to use your GPU?", moved to the title because the copy
  rule has no questions in body text)
- — → "Coral can scan your library faster with your GPU. This needs 2 GB of space. Coral must restart once." (the
  user's wording with the grammar fixed; X = the pinned `downloadBytes`)
- — → "No" / "Yes"
- — → "Files to download" (title), "Coral downloads these files from their owners.", "Cancel" / "Download"
- — → one row per file, from the pinned file:
  - "ONNX Runtime GPU" · "Runs the analysis models on the GPU." · "Microsoft · nuget.org"
  - "CUDA Runtime" · "Lets programs use the GPU." · "NVIDIA · developer.download.nvidia.com"
  - "cuBLAS" · "Does the maths for the models." · "NVIDIA · developer.download.nvidia.com"
  - "cuRAND" · "Makes random numbers for the models." · "NVIDIA · developer.download.nvidia.com"
  - "cuDNN" · "Runs the layers of the models." · "NVIDIA · developer.download.nvidia.com"
- — → "GPU" (title), "Downloading: cuBLAS", "41% · 352 MB of 839 MB", "File 3 of 5", "Cancel"
  ("Downloading: <item>" is the user's own wording, kept with its colon)
- — → "Restart Coral" (title), "The download is done. Restart Coral to start the scan.", "Restart"
- — → "Coral is restarting. The scan starts after that." (while it restarts)
- — → "Start Coral again to finish." (when the server is not back after 60 s)
- — → "Download failed" (title), "Coral scans your library on the CPU.", "OK"

Settings › Sound analysis:
- — → "GPU" (group header); the row title is the card's name ("NVIDIA GeForce RTX 3080")
- — → "Download 2 GB of files to use it." (X = the pinned `downloadBytes`) + "Download"
- — → "Downloading: cuBLAS", the file's bar, "41% · 352 MB of 839 MB · File 3 of 5" + "Cancel"
- — → "Restart Coral to use it." + "Remove"
- — → "Analysis runs on this GPU." (with a check) + "Remove"
- — → "Coral can’t use this GPU. Analysis runs on the CPU." + "Remove"
- — → "The download stopped. Try again." / "The files were damaged. Try again." / "The server is out of space." +
  "Try again"
- — → "Update the NVIDIA driver to version 580 or newer."
- — → "Restart Coral to remove the files."
- "More is faster. It uses more of the server’s processor. The server has 20 cores." → "More is faster. It uses
  more of the server’s CPU. The server has 20 cores." (the user asked for "CPU" over "processor")
- — → footer "Analysis is about 2 times faster on the GPU. The files come from NVIDIA and Microsoft."
- — → Remove dialog "Remove the files?", "Analysis runs on the CPU after Coral restarts.", "Cancel" / "Remove"

## Designs

The UI is built on this branch with fake states (dev builds only): `/settings/sound-analysis?gpu=<state>` and
`/settings/folders?gpuOffer=<step>` (the same dialog shows in first-run setup). Screenshots are on the kiruna task.

## Assumptions

- "Before the scan starts" means the whole scan of the new folder waits for the answer (reading tags too), as the user
  wrote. The 1,000 count is audio files in the folder, counted before the scan.
- "Restart Coral" in the web dialog restarts the server (`POST /api/gpu/restart`). It always follows a download, as the
  user's flow says.
- The copy says "GPU", as the user wrote it, and "CPU" in place of "processor".
- Cancel in the download dialog counts as a failed download: the scan runs on the CPU. The offer does not show
  again (same as No).
- A Remove asks first: 2 GB is slow to download again.

## Open questions

1. **tar.xz on Linux.** Done: SharpCompress 0.50.12 (MIT), its `XZStream` only. 0.50.12 is the newest listed
   release: 1.0.0 was pushed to nuget.org on 2026-12-07 and unlisted the same day, and GitHub has no 1.0.0 release.
   No GitHub advisory covers 0.50.12; the zip-slip fix GHSA-6c8g-7p36-r338 is in 0.48.0 and later (Coral's own
   extractor also refuses paths that leave the folder). Its xz decoder is slower than 1.0.0's: all ten real archives
   of both platforms took 7 min 8 s in the box (1.0.0: 2 min 41 s), so a Linux install spends a few minutes
   unpacking after the download.
2. **Restart in Docker.** The server can only stop itself; Docker brings it back only with a restart policy. Plan: keep
   the Restart button, document `restart: unless-stopped`, and when the server does not come back within 60 s the
   dialog says "Start Coral again to finish." Alternative: no button, only the text.
3. **cuDNN sub-libraries.** cuDNN 9 dlopens several engines (`ops`, `cnn`, `adv`, `graph`, `engines_*`, `heuristic`).
   Plan: take them all (the 842 MB archive holds about 1.1 GB of them); the operator run on saturn can show which ones
   load, and unused ones can be dropped later.
4. **CUDA minor version.** Pinned to CUDA 13.0.2 (what the driver-580 minimum promises). Newer 13.x would also work
   with minor version compatibility.

## For the PR: the real GPU runs (no box has an NVIDIA GPU)

What the box ran for real: pin.py against nuget.org and NVIDIA, and check_pins.py against their published metadata (every size and hash matches); the
extractor on all ten real archives; and a branch server with the Linux GPU files in its data folder. That server
loaded the GPU build (the 14 CUDA and cuDNN libraries first), ONNX Runtime found its CUDA provider and stopped only
at `libcuda.so.1` (the driver, absent without a GPU), PR #210's check put analysis on the CPU, and 3 of 3 tracks were
analysed. A restart with a held folder and a leftover staging folder cleaned the folder and ran the scan.

saturn (Windows, RTX 3080, driver 621):
1. `git checkout <branch>`; `dotnet run --project src/server/Coral.Api --no-launch-profile` with
   `CORAL_Paths__Data=C:\coral-gpu-test` (an empty folder) and `ASPNETCORE_URLS=http://127.0.0.1:5040`.
2. `cd src/clients/Coral.Web`, `CORAL_API=http://127.0.0.1:5040 bun dev`, open it, set up the first user.
3. Add a music folder with more than 1,000 tracks. Check "Use your GPU?" shows with "2 GB" (1.9 GB on Windows).
4. Yes → check the five files with owner and source → Download. Watch "Downloading: <file>" move through 5 files.
5. When "Restart Coral" shows: Restart, then stop the server (Ctrl+C if it is still up) and run step 1 again.
6. The log shows "Loading the GPU build of ONNX Runtime 1.32.0.", then "Loaded the GPU build of ONNX Runtime 1.32.0."
   and "Analysis runs on the GPU with ONNX Runtime's CUDA provider." Note ms per track against the CPU (318 ms).
7. Settings › Sound analysis shows "Analysis runs on this GPU." Remove → "Restart Coral to remove the files." Restart
   (step 1), check `C:\coral-gpu-test\gpu-runtime` has no `1.32.0` folder and the log says the files are not installed.
8. Interrupted download: start a download in Settings, stop the server half way, start it again: no `.staging-*`
   folder is left, and Settings shows Download again.

Docker on a Linux host with an NVIDIA GPU, driver 580 or newer, and the NVIDIA container toolkit:
1. `docker build -t coral:gpu-test .`
2. `docker run -d --name coral-gpu --gpus all --restart unless-stopped -p 5040:5000 -v coral-gpu-config:/config
   -v coral-gpu-data:/data -v /path/to/music:/music:ro coral:gpu-test`
3. Open http://<host>:5040, set up, add /music (more than 1,000 tracks). Steps 3 to 7 above; Restart brings the
   container back by its restart policy. `docker logs coral-gpu` has the log lines.
4. `docker run` without `--gpus all` on the same volumes: Settings has no GPU group, and analysis runs on the CPU.

Operator results on 2760d725 (saturn, RTX 3080, driver 621):
- Direct: Available; 1.9 GB downloaded and unpacked in 47 s; restart through the API; InUse; 288 of 288 coral-lib
  tracks analysed on CUDA in 110 s.
- Docker `--gpus all`, `restart: unless-stopped`: Available (2.0 GB); downloaded in about 600 s (a bind mount from
  Windows, slow I/O); the restart brought the container back; InUse; 288 of 288 on CUDA in 441 s.
- Seen once, not from this change: the image build's test run failed
  `ConfigurationLocationTests.DesignTimeFactory_WithConfigurationLocation_UsesTheConfiguredDatabase` (empty config
  JSON) and passed on a rebuild. Filed separately.

Licences (downloading to the user's own machine; Coral does not host or ship the files):
- ONNX Runtime GPU packages (Microsoft.ML.OnnxRuntime.Gpu.Linux / .Windows): MIT, the LICENSE in each nupkg, with its
  ThirdPartyNotices.txt.
- CUDA runtime, cuBLAS, cuRAND: the NVIDIA CUDA Toolkit EULA (NVIDIA's manifest says `"license": "CUDA Toolkit"`).
  These libraries are in its Attachment A list of redistributable files.
- cuDNN: the NVIDIA cuDNN Software License Agreement (Supplement to the NVIDIA Software License Agreement), which
  allows use on the user's own systems.
- SharpCompress 0.50.12 (in the build, for xz): MIT. Why this version: open question 1.
