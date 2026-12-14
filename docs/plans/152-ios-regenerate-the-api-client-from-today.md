# 152. iOS: regenerate the API client from today's openapi.json

## Goal
`src/clients/Coral.iOS/Coral/API/Generated` comes from `scripts/generate-client.sh` (swift-openapi-generator 1.14.4,
pinned in `openapi/Package.swift`, filtered by `openapi/openapi-generator-config.yaml`). Since then the spec has made
more fields required, and agents have been hand-editing the generated files (e.g. `DeviceDto.os` is already
non-optional by hand). Regenerate the client exactly as the script makes it, fix the app code the stricter types
break, make the README's steps to regenerate it correct, and keep every saved file on the phone loading. No UI change.

## What the regeneration changes
Compared field by field (spec `required` vs the committed Swift), within the operations the config keeps:

| Schema | Field | Now |
|---|---|---|
| `AlbumDto` | `genres` | required (was optional) |
| `SimpleTrackDto`, `TrackDto` | `sortIndex`, `genres` | required |
| `AuthStatusResponse` | `localSignInAvailable` | required |
| `SystemInfoDto` | `os` | required |
| `DeviceDto` | `os` | already hand-edited to required; regeneration makes it real |
| `ScanJobProgress` | `tracksSkipped` | new field |

The real regenerated diff is the source of truth; if it shows more (enum cases, operations), I handle those too and
note them in the PR.

**Overlap with task #148** (PR pending): it adds `RadioForTrack` to the config filter and to `Generated`. Main's
config doesn't list it yet, so this regeneration would drop it or conflict. Whichever of the two lands second adds
`RadioForTrack` to `openapi/openapi-generator-config.yaml` and re-runs `scripts/generate-client.sh`; nobody merges
the generated files by hand. If #148 is on main when I start, I merge main first and keep its config entry.

## Code changes
1. **Regenerate** with `scripts/generate-client.sh`, commit the output untouched.
2. **Call sites** (compile errors from new required init parameters):
   - `Coral/API/Models.swift`: `Track.init(_ TrackDto)` passes `sortIndex` and `genres` through (today it drops them).
     `Track.albumOrder` sorts by `sortIndex` only; the fallback for servers without it goes, since the field is now
     always there.
   - `Coral/App/OfflineLibrary.swift`: the offline-built `AlbumDetail` gets `genres: []` instead of `nil`.
   - Any other `Track(...)` / `.init(...)` in the app and `CoralTests` (about 6 sites) gets the new arguments.
3. **Edges: saved data on the phone.** The downloads index (`Downloads.Item.entries[].track`), the offline album
   details (`Offline/details.json`), saved playlists (`Offline/playlists.json`) and play history (UserDefaults
   `history`) store `Track`/`AlbumDetail` JSON. Ones saved by today's app can lack `sortIndex`/`genres` (e.g. tracks
   made by `Track.init(_ TrackDto)`). With strict types they'd fail to decode and the app would silently drop the
   user's downloads list. Fix, kept small and in one place: a `SavedJSON.upgrade(_ data:)` helper (new file
   `Coral/App/SavedJSON.swift`) that, only when the strict decode fails, walks the JSON and fills the missing values,
   then decodes again:
   - a track object missing `genres` → `[]`; missing `sortIndex` → `(disc - 1) * 1000 + trackNumber` (disc 0
     counts as 1, the server's rule in `AlbumTrackOrder.cs`), so album order stays right;
   - an album detail missing `genres` → `[]`.
   The four loaders above call it. History is always upgraded first, because its `init(from:)` drops songs that
   don't decode instead of failing. Server responses stay strict: a field missing there is a server bug, not something
   to paper over.
4. **README** (`src/clients/Coral.iOS/README.md`): it has no regeneration steps today. Add an "API client" section:
   `scripts/generate-client.sh` (with `SPEC=` for another spec), add an operationId to the config's filter for a new
   endpoint, never edit `Coral/API/Generated` by hand. I'll run the steps exactly as written.

## Files
- `src/clients/Coral.iOS/Coral/API/Generated/*` (regenerated)
- `src/clients/Coral.iOS/Coral/API/Models.swift`
- `src/clients/Coral.iOS/Coral/App/OfflineLibrary.swift`, `Coral/App/Playlists.swift`, `Coral/App/AppModel.swift` (History), `Coral/Player/Downloads.swift`
- new `src/clients/Coral.iOS/Coral/App/SavedJSON.swift`
- other call sites the compiler points at, `CoralTests/*`
- `src/clients/Coral.iOS/README.md`

## Testing
- Build with `kiruna-xcodebuild` (after `xcodegen generate`).
- Unit tests (`CoralTests`) on the simulator, plus new ones: a saved downloads index / album details / history in
  today's shape (no `sortIndex`, no `genres`) still loads with the tracks in album order.
- Smoke UI tests (CI's set: `testWrongPasswordShowsError`, `testStaleTokenRefreshes`, `testDownloadAlbum`, …) against a
  scratch server from `scripts/ci-server.sh` on a free port with its own data folder, stopped by PID afterwards.
- Check `git diff` of `Generated` is only what the generator wrote (re-running the script gives no diff).

## Open questions
1. **Running the generator here.** `swift run` in the script fails in this sandbox (SwiftPM's own `sandbox-exec`
   can't nest), its `--disable-sandbox` was refused, and `kiruna-xcodebuild` only builds for the simulator, not
   macOS. Unless that's allowed, the regeneration step needs to be run by you on your Mac
   (`src/clients/Coral.iOS/scripts/generate-client.sh`), or I need permission to run `swift run --disable-sandbox`.
   I can do every other step around it. I'd also add `--disable-sandbox` to the script only if you want it to work
   inside agent sandboxes; on a normal Mac it isn't needed.
   **Default if there's no answer:** I don't get around the refusal. I do the steps that don't need the new code
   (README section, the `SavedJSON` helper and its tests against today's types), commit, and stop with the exact
   command for you: `cd /Users/jpg/.kiruna/jobs/152/repo/src/clients/Coral.iOS && scripts/generate-client.sh`.
   Once the regenerated files are in the folder, I commit them untouched, fix the call sites and run the tests.
   If you allow `swift run --disable-sandbox`, I run it for this one call only and leave the script unchanged.
2. **Older servers.** With `localSignInAvailable`/`sortIndex` required, the app can't talk to a server older than
   today's spec (sign-in status and albums fail to decode). I assume the server is updated first, as with
   `DeviceDto.os` already. Say if older servers must keep working.

## Outcome
The user ran `scripts/generate-client.sh` on the host (question 1); its output is committed unchanged. Besides the
required fields above, it gives five operations (the favourite calls) a typed `ApiError` body and moves
`ExcludedTrackDto` to where the generator puts it.

#148 (PR #149) landed first, so this branch merges main, keeps its `RadioForTrack` config entry, and the client is
regenerated again on the host with that config (not merged by hand). Main's `RadioTests` sample track gets
`sortIndex` and `genres`, like the other test helpers.
