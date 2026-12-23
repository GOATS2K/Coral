# 447: The iPhone app shows that Coral is looking for your music right after you add a folder

## Goal

Settings › Music folders (`Coral/UI/Settings/MusicFoldersPage.swift`) shows the scan texts of task 446 (PR #340).
They use the same API fields and words as Coral.Web (`src/clients/Coral.Web/src/lib/folders.ts`) and Desktop. Today
the page shows a scan only once the server has counted its files, so a new folder reads "Checked …" or "Never
checked" until then.

## The API (from PR #340, no server change)

`GET /api/music-folders` → `MusicFolderDto`:
- `scan`: the scan that has counted its files and reads tracks (phase `Reading`). Older servers send this field too.
- `pendingScan` (new): when `scan` is null, the scan that waits (`phase: Waiting`) or lists files (`phase: Listing`,
  `filesFound` grows). Scheduled and file watcher scans never show here.
- `scanHeld` (new): the scan waits for the GPU answer or the restart after the GPU download.

`ScanJobProgress` gains `phase` (`Waiting | Listing | Reading | Analysing`), `filesFound` and `trigger`.

Nothing is missing for this task.

## Copy (before → after)

| State | Before | After |
|---|---|---|
| Queued, or held for the GPU | "Never checked" / "Checked 2 h ago" | "Waiting to scan" |
| Listing, no file yet | "Never checked" / "Checked 2 h ago" | "Scanning" |
| Listing | "Never checked" / "Checked 2 h ago" | "Scanning · 12,400 files found" |
| Reading | "Scanning · 840 of 1,350" | "Scanning · 840 of 1,350" (same) |
| No scan | "Checked 2 h ago" / "Never checked" | same |

The same words as Web and Desktop. The idle line stays "Checked …" as today (Web shows a track count there; iOS
keeps its own idle line).

## What changes

1. **Generated client.** Run `scripts/generate-client.sh` so `MusicFolderDto` gets `pendingScan` and `scanHeld`, and
   `ScanJobProgress` gets `phase`, `filesFound` and `trigger`.
   - Trap: the spec marks `scanHeld`, `phase`, `filesFound` and `trigger` as required. The generated decoder then
     fails on an older server's answer (the coral service today sends none of them), and the whole folder list
     would not load.
   - Fix: `generate-client.sh` drops these four names from `required` in its temporary copy of the spec, from a short
     list in the script with a comment ("fields newer than servers the app still supports"). They decode as
     optionals. `openapi.json` is not touched.
   - The regenerated files also take in older spec changes the client had not picked up: `AuthStatusResponse.instanceId`
     and `UserDto.hasPassword` (required), and `ChangePasswordRequest.currentPassword` (now optional). The coral
     service already sends both fields. They stay, since the generated files follow the spec.
2. **A plain type for the row's state**, `FolderScanState` in a new `Coral/App/FolderScan.swift` (models do not live in
   `Coral/UI` files):
   - `init(_ folder: MusicFolder)`: `scan ?? pendingScan`, kept only while `completedAt == nil` and not failed (as
     today).
   - Cases: `idle`, `waiting`, `listing(filesFound)`, `reading(done, total)`.
   - `phase == Waiting`, or no scan and `scanHeld` → `waiting`. `phase == Listing` → `listing`. Otherwise (Reading,
     or an older server with no phase) → `reading` with `tracksAdded + tracksUpdated` of
     `max(expectedTracks, done)`, as today.
   - `text(locale:)` gives the line. Numbers use `formatted()` as today; tests pass a fixed locale.
   - `fraction: Double?`: nil for idle, 0 for waiting and listing, done / total for reading.
   - `busy`: any non-idle state, for polling.
3. **MusicFoldersPage**:
   - The row reads `FolderScanState`. The layout stays: path, one footnote line, and the 4pt bar under it while a
     scan is shown. The bar is empty until there is a total, as the page does today when the total is 0.
   - `scanning` (which polls every 2 s and dims "Scan all folders now") counts `pendingScan` too, so the page follows
     a scan from the moment it is queued. Polling also goes on while a folder is held, as on Web. The button is
     dimmed for a scan, as on Web; a held folder does not dim it.
   - After Add folder and Scan all folders now, the page wakes its poll: it loads the list at once and then every
     2 s until no scan is left. Before, the page loaded once and then finished the 10 s idle wait, so the first line
     could stay for up to 10 s (QA). `Coral/App/Poll.swift` (new) replaces the `poll` function in
     `SettingsParts.swift`: the same 2 s / 10 s waits, plus `wake()`. Sound analysis uses it too, with no change.
4. **Previews and shots.** A `#Preview` with fake folders for each state (waiting, held, listing with no file,
   listing with files, reading, idle), light and dark, and a `music-folders-scan` case in
   `CoralTests/Shots/ShotCases.swift`. The page needs `AppModel` for its API, so the previews draw the rows from a
   small view the page also uses, fed with fake `MusicFolder` values.
5. **Docs.** `docs/design/ios/README.md`, Music folders: list the new lines ("Waiting to scan", "Scanning",
   "Scanning · 12,400 files found").

## Files

- `src/clients/Coral.iOS/scripts/generate-client.sh`
- `src/clients/Coral.iOS/Coral/API/Generated/*` (regenerated)
- `src/clients/Coral.iOS/Coral/App/FolderScan.swift` (new)
- `src/clients/Coral.iOS/Coral/App/Poll.swift` (new), `Coral/UI/Settings/SettingsParts.swift`, `SoundAnalysisPage.swift`
- `src/clients/Coral.iOS/Coral/UI/Settings/MusicFoldersPage.swift`
- `src/clients/Coral.iOS/CoralTests/FolderScanTests.swift` (new)
- `src/clients/Coral.iOS/CoralTests/PollTests.swift` (new): wake() ends an idle wait and loads at once, a wake during
  a load loads again, 2 s while busy and 10 s otherwise, and cancelling ends the wait.
- `src/clients/Coral.iOS/CoralTests/Shots/ShotCases.swift`
- `docs/design/ios/README.md`

## Tests

- **Unit tests** (`FolderScanTests`), fake data, en_GB locale:
  - waiting phase → "Waiting to scan", fraction 0
  - held with no scan → "Waiting to scan"
  - listing, 0 files → "Scanning"
  - listing, 12,400 files → "Scanning · 12,400 files found"
  - reading 840 of 1,350 → "Scanning · 840 of 1,350", fraction ≈ 0.62
  - an older server's JSON (no `pendingScan`, `scanHeld`, `phase`, `filesFound`, `trigger`) decodes, and its counted
    scan reads "Scanning · 840 of 1,350"
  - a completed or failed scan → idle
- **Shots**: the new ShotCases case, light and dark.
- **Simulator, real server** (`scripts/test-server.sh`, the coral service):
  - First check what the service sends: `GET /api/music-folders` and `GET /api/version`. When I wrote this plan it
    sent no `pendingScan`, `scanHeld` or `phase` (version 2.1.0, commit 57de7392, an image built before PR #340
    was merged). The image may be newer when I build, so I check again then.
  - If it sends the new fields: check the new states there. Add a second folder from the phone and take screenshots
    of "Waiting to scan", "Scanning · n files found" and "Scanning · n of m". The test library is small, so the
    listing state may pass fast. The previews cover each state exactly.
  - If it does not: open Music folders there and check that it loads and reads "Checked …" as today
    (`SettingsUITests.testMusicFoldersLoad`, kept). Then check the new states on the branch's own server.
    `.kiruna/scratch-api.sh` picks a random port, and this task may only use its own ports. So the branch's Coral.Api
    runs with `dotnet run` on a task port with an empty data folder (first user registered with
    `POST /api/auth/register`), and the phone adds the test music folder from Add folder. That is the first-scan
    case this task is about.
  - The older-server case is always covered by the decode unit test above.
- `scripts/lint.sh`, and the CoralTests unit tests. No UI test change: no UI test opens Music folders today.

## Open questions

- The spec lists `scanHeld`, `phase`, `filesFound` and `trigger` as required. I plan to make them optional in the
  iOS client only (step 1). The other way is to mark them optional in the server's model, which changes
  `openapi.json` and is outside this task.
- A later server could add a new `phase` value. The generated enum would then fail to decode. I leave this as it is
  (all four values are known today) unless you want the client to read `phase` as a plain string.
