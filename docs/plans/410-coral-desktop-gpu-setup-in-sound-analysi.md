# Plan 410: Coral.Desktop GPU setup in Sound analysis, and the GPU offer after adding a folder

## Goal

Desktop gets what Coral.Web has for the server's NVIDIA GPU files:

1. Settings › Sound analysis › **GPU** group (admins, hidden when the server has no usable GPU), with every state
   and working Download, Cancel, Try again and Remove.
2. The **GPU offer** after a music folder is added, with web's steps (offer, files, download, restart, restart took
   too long, failed). It also opens when the app starts while scans wait for the answer (`heldScans > 0`).
3. Esc and a click on the scrim never answer the offer.
4. While the server restarts (it can be another computer), the app shows no offline card or pill and keeps the
   dialog.

The layout and copy follow `docs/design/web/README.md`, "Settings", the "GPU", "Files to download" and "GPU offer"
lines. Web's behaviour (`src/clients/Coral.Web/src/lib/gpu.ts`, `src/ui/GpuOffer.tsx`, `GpuGroup` in
`src/pages/Settings.tsx`) is the reference for the steps.

The server already has everything (`/api/gpu`, `gpuOffer` on `POST /api/music-folders`, `heldScans`), and
`Api/Models.g.cs` already has `GpuStatusDto`, `GpuFileDto`, `GpuDownloadDto`, `GpuOfferDto` and
`MusicFolderDto.GpuOffer`. No server, web or iOS change.

## What changes

### API (`Api/CoralApi.cs`)

- `ICoralApi` gets: `Gpu()` (GET `api/gpu`), `StartGpuDownload()`, `CancelGpuDownload()`, `RemoveGpuFiles()`
  (DELETE), `DeclineGpuOffer()`, `RestartServer()` (POST `api/gpu/restart`).
- `ProbeGpu()`: GET `api/gpu` that answers null when the server can't be reached. Like web's `probeGpu`, it never
  throws for an unreachable server, so the restart wait can't make the app go offline.
- `api/gpu` is never cached (added to `CacheFile`'s list). A cached answer would call `onServedFromCache` and show
  the offline state.
- `AddMusicFolder` returns the `MusicFolderDto` the server answers (201), so the page can read `GpuOffer`.

### View models (new `ViewModels/Gpu.cs`)

- `Gpu` helpers, ported from `gpu.ts`: `Bytes` ("1.8 GB", "620 MB"), `DownloadLine` ("41% · 352 MB of 839 MB"),
  `CurrentDownload` (the first file at 0 before the first progress), and the group's line per state.
- `GpuGroupViewModel`, owned by `SoundAnalysisPageViewModel`: loads `Gpu()` for admins; hidden on `None` or on
  403. It reads the status every second while it downloads, while the page is open. Pill per state: Download (opens
  Files to download), Cancel, Try again, Remove (opens a `ConfirmDialog`: "Remove the files?"). No pill for driver
  too old and removed-waiting-for-restart. Footer only while available, downloading or failed.
- `GpuFilesDialog`: "Files to download", the file list, Cancel / Download. From Settings, Esc and the scrim close
  it as Cancel.
- `GpuOfferDialog`: the offer's steps as one modal: `Offer`, `Files`, `Watch` (download progress, or "Restart Coral"
  when the server says `RestartNeeded`), `Restarting`, `Gone`, `Failed`. It takes only an `ICoralApi`, the download
  size, the start step, a close callback and a small restart hook. It does not depend on the Settings pages, so the
  first-run setup task can open it.
  - No, Cancel in Files, and Cancel in Downloading are answers (decline, or cancel then decline), as on web.
  - A failed action probes: a download that runs or waits for the restart goes to `Watch`; else it declines
    and shows `Failed`.
  - `Restarting`: polls `ProbeGpu()` every 2 s. It closes when the server answered "down" once and then answers
    again, or answers with a state other than `RestartNeeded`. After 60 s it shows `Gone`. The poll and the wait
    times are constructor values, so tests run in milliseconds. The poll runs in one async loop that the dialog
    owns (no locks), and stops when the dialog closes.
- `ShellViewModel`:
  - `ServerRestarting`: set while the offer is in `Restarting`. `GoOffline()` does nothing while it is set. When
    the offer closes after the restart, the page reloads if its load failed meanwhile. At `Gone`, the flag clears,
    so the normal offline state can show again.
  - `CheckHeldScans()`, web's `HeldScanOffer`: for admins, after the sign-in loads (`LoadSidebar`) it reads
    `Gpu()`. With `heldScans > 0`, it opens the offer at `Offer` (state `Available`) or `Watch` (`Downloading`,
    `RestartNeeded`). Closed by hand, it stays closed in this session until no scan waits. If another dialog is
    open (the libmpv dialog at start), the offer opens when that one closes.
  - `CloseModal` does nothing while the modal is a `GpuOfferDialog`.
- `MusicFoldersPageViewModel.Add`: when the answer has `GpuOffer`, opens the offer with its `DownloadBytes`.
  Closing the offer reloads the folder list (the scan starts then).

### Views

- `Views/SoundAnalysisView.axaml`: the GPU group under "Tracks at once": "GPU" header, one `setCard` with padding 16:
  the name 17/600 (a check in the brand colour before it for In use) with a small 32px glass pill at the right; while
  downloading "Downloading: cuBLAS" 15px, the 8px coral bar 8 below, then the tabular line; one 15px secondary line
  8 below (the error colour for Failed); the footer 13px.
- `Views/ModalLayer.axaml`: templates for `GpuFilesDialog` (520 wide, top 120, 24 below 768 tall; the list in the
  Pill fill, r12, scrolls inside the dialog) and `GpuOfferDialog` (420 wide for Offer, Restart, Gone, Failed;
  520 for Files and the Downloading step titled "GPU", with "Downloading: cuBLAS" 15/600, the 8px bar 12 below,
  then the two 15px secondary tabular lines). Restart's button is busy while it restarts. A shared
  `GpuFileList` template draws the list in both dialogs.
- `Views/ModalLayer.axaml.cs`: Esc and the scrim are ignored for `GpuOfferDialog`. Enter presses the step's
  primary button (Yes, Download, Restart, OK); none while downloading. Focus starts on the step's left button.

## Copy (every line is new on Desktop: — → after)

All lines come from the design README. None is new to Coral.

- — → "GPU" (group header)
- — → "Download 2 GB of files to use it." / pill "Download"
- — → "Downloading: cuBLAS", "41% · 352 MB of 839 MB · File 3 of 5" / pill "Cancel"
- — → "Restart Coral to use it." / pill "Remove"
- — → "Analysis runs on this GPU." / pill "Remove"
- — → "Coral can’t use this GPU. Analysis runs on the CPU." / pill "Remove"
- — → "The download stopped. Try again." / "The files were damaged. Try again." / "The server is out of space." / pill "Try again"
- — → "Update the NVIDIA driver to version 580 or newer."
- — → "Restart Coral to remove the files."
- — → footer "Analysis is about 2 times faster on the GPU. The files come from NVIDIA and Microsoft."
- — → "Remove the files?", "Analysis runs on the CPU after Coral restarts.", Cancel / "Remove"
- — → "Files to download", "Coral downloads these files from their owners.", Cancel / "Download"; rows: title, size, what it does, "Owner · source" (from the server)
- — → "Use your GPU?", "Coral can scan your library faster with your GPU. This needs 2 GB of space. Coral must restart once.", "No" / "Yes"
- — → "GPU", "Downloading: cuBLAS", "41% · 352 MB of 839 MB", "File 3 of 5", "Cancel"
- — → "Restart Coral", "The download is done. Restart Coral to start the scan.", "Restart"
- — → "Coral is restarting. The scan starts after that." (busy Restart)
- — → "Restart Coral", "Start Coral again to finish.", "OK"
- — → "Download failed", "Coral scans your library on the CPU.", "OK"

## Files

- `src/clients/Coral.Desktop/Api/CoralApi.cs`
- `src/clients/Coral.Desktop/ViewModels/Gpu.cs` (new)
- `src/clients/Coral.Desktop/ViewModels/Settings.cs` (Sound analysis group, Music folders Add)
- `src/clients/Coral.Desktop/ViewModels/States.cs`, `ShellViewModel.cs`, `Menus.cs` (restart flag, held scans, CloseModal)
- `src/clients/Coral.Desktop/Views/SoundAnalysisView.axaml`, `Views/ModalLayer.axaml`, `Views/ModalLayer.axaml.cs`
- `tests/clients/Coral.Desktop.Tests/GpuTests.cs`, `GpuViewTests.cs` (new); `Fakes.cs` if the fake API needs a GPU stub

## Tests

Fake API (`Make.Api()` with NSubstitute), in `GpuTests.cs`:

- Helpers: bytes, the download line, the first file before progress, the line for each state and failure reason.
- Group: hidden on `None`, hidden and no error for a non-admin (403), each state's pill and line, the footer
  states, Download → Files → Download calls `StartGpuDownload`, Cancel, Try again, Remove → confirm → `RemoveGpuFiles`,
  the 1 s poll while downloading stops when it ends.
- Offer steps: No declines and closes; Yes → Files; Cancel in Files declines; Download → Watch with progress;
  Cancel in Downloading cancels and declines; `RestartNeeded` → Restart; Restart → Restarting → closes after the
  server is down and back; no answer for the wait → Gone; start fails → Failed with decline; start fails while
  the server downloads → Watch; cancelled from Settings meanwhile → closes.
- Esc and the scrim leave the offer open on every step (through `ModalLayer`, in an `[AvaloniaFact]`); from
  Settings, Esc closes Files to download.
- Restart: the server goes away (the fake throws unreachable, `ProbeGpu` null, page loads fail) and comes back.
  The shell never sets `Offline` and the modal stays the offer until it closes; after `Gone`, offline works again.
- Held scans: the app opens with `heldScans > 0` → the offer at the server's step; closed by hand stays closed;
  a non-admin never sees it; `Add` with `gpuOffer` opens the offer; `Add` without it does not.

Views, in `GpuViewTests.cs` (from `ViewShell.Create()`): renders each group state and each offer step, dark and
light, saved as PNGs when `CORAL_VIEW_OUT` is set. These are the screenshots for the task. No real GPU download or
restart: the shared `coral` server has no GPU, so every GPU screenshot uses the fake API.

Run: `dotnet test tests/clients/Coral.Desktop.Tests`.

## Open questions

- If another dialog is open at start (the libmpv dialog), the held-scan offer waits until it closes. Assumed fine.
- Desktop has no first-run setup yet. The offer takes only the API and callbacks, so that task can open it.
- The Downloading step's Cancel is the only button. Enter does nothing there, to match "only their buttons give
  them".
