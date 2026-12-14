# 105 iOS: offline-first loading; downloads always shown on a poor network

## Goal

QA (iOS): on a poor network the app shows a spinner that never ends and hides downloaded music while it
fetches; in Airplane Mode the app freezes.

After this task:
- Downloaded albums, playlists and tracks show at once from the phone, before and during any fetch. A slow
  or failed fetch never hides them.
- Every request has a time limit. The first fetch of a page gets a short one (4 s). A failure keeps the local
  content and shows one plain notice (R90). No spinner runs forever.
- Without a network the main thread never waits on the network. The cause of the freeze is found and fixed.
- The app knows when the network goes (NWPathMonitor, which `AppModel` already has) and tries again when it
  comes back.

## What the code does today (read for this plan)

- `AppModel.offline` (R24/R82) is the only switch to local data. It turns on only after **two** failed probes of
  `/api/status` (`AppModel.checkServer`). Each probe uses the API session's `timeoutIntervalForRequest = 15`
  (`CoralAPI.transport`). That is an *idle* limit: a link that trickles bytes never hits it, and
  `timeoutIntervalForResource` is still the 7-day default. So on a poor network `offline` stays false for 30 s
  or more, sometimes for good.
- While `offline` is false the pages ignore local data and show `Spinner` until the fetch ends:
  - `AlbumView` (`UI/LibraryPages.swift`, `.task(id:)`): uses `offlineLibrary.detail(id)` only when offline;
    otherwise a spinner, then `PageError` after the fetch fails. The downloaded tracks stay hidden.
  - `UserPlaylistView` (`UI/PlaylistViews.swift`): `Playlists.open(id)` only; no saved details and no use of
    the playlist's download (`Downloads.Item.entries`). Spinner, then error, even offline.
  - Tracks page (`LibraryTracks.loadTracks`, `UI/CollectionPages.swift`): spinner until the full track list loads.
  - Favourites and Recently played (`UI/CollectionPages.swift`): spinner until the fetch ends.
  - Home (`HubView`, `LibraryStatus`): already local first (saved album list from `OfflineLibrary.savedAlbums()`).
- The playback hub (`App/PlaybackHub.swift`) has no limit on the handshake: `send`/`receive` on
  `URLSession.shared.webSocketTask` can wait a long time. It runs off the main actor's thread in async code, so it
  delays "connected" but does not block the UI by itself.
- `Prefetch`, `LiveDownloads` and `Downloads` use `URLSession.shared` with default limits; `ImageStore` has its own
  session, also with default limits.

### The Airplane Mode freeze: likely cause

In Airplane Mode `noNetwork` makes `offline` true at once, so every offline code path runs. Several of them are
quadratic on the main thread and run on every render:
- `AppModel.downloadedArtistIds` rebuilds `offlineLibrary.tracks` (a flatMap over every download entry, a dedupe
  set and a `local()` lookup each) **on every call**. `hasFiles(artist:)` and `greyed(artist:)` call it once per
  artist: Home's Favourites filter (`app.artists.filter { app.hasFiles(artist:) }`), every row on the Artists tab
  (`LibraryTabs.swift:88`), and Search (`SearchView.swift:251, 283`). With 1,000 artists and 1,000 downloaded
  tracks that is millions of steps and allocations per render.
- `OfflineLibrary.tracks(album:)`, `albums(crediting:)` and `detail(_:)` rebuild the same list each call.

On a poor network `offline` stays false, so these paths don't run, which fits the QA notes (spinner there, freeze
only in Airplane Mode). I will confirm this before fixing it (see Testing): time the main thread in the simulator
with `-uitest-offline` and a library with many downloads, and also rule out the other suspects (a synchronous
call in `Player`/`MPV` on a remote URL, the hub's restart loop, the scene-phase `loadLibrary`).

## What changes

1. **Time limits on every request** (`API/CoralAPI.swift`)
   - API session: `timeoutIntervalForRequest = 15` (as before), `timeoutIntervalForResource = 60` (was 7 days).
   - Sign-in and session refresh: their own session, 60 s idle and no total. A server that has just started
     scans its library and can take 20 s or more to answer; a shorter limit left CI's smoke tests on the sign-in
     screen ("hub did not appear"), and a failed refresh signs the user out.
   - A small `withTimeout(_ seconds:, operation:)` helper (a task group that races the call against a sleep,
     cancels the loser and throws `APIError.timedOut`). `CoralAPI.run` takes an optional `timeout:`; page first
     loads pass 4 s.
   - The probe in `checkServer` uses 4 s, so `offline` turns on in about 6 s on a dead link (two probes, 2 s apart)
     instead of 30 s or more.
   - Hub handshake: 10 s limit; then the existing backoff. Prefetch, live-activity art and `ImageStore` get a
     session with a 15 s request limit.
   - Downloads (`Downloads.download`, today `URLSession.shared`): their own session with a 90 s idle limit
     (`timeoutIntervalForRequest`), so a stalled transfer fails and the item stops and is tried again later, as
     for any network failure. Not shorter: the server holds a track's request, sending nothing, while it
     transcodes it. No total limit: a large lossless album on a slow link can rightly take many
     minutes, and downloads never block a page or the main thread. The server-side job polling goes through
     `CoralAPI.run`, so it gets the API limits.
   - A first-load timeout or network error counts as a failed probe (`AppModel.requestFailed()`), so the app
     goes offline sooner when every request fails, without waiting for the next 30 s probe.

2. **One local-first loader** (new `App/LocalFirst.swift`, plain Swift, no SwiftUI, so it is testable)
   - `LocalFirst<Value>` takes `local: () -> Value?`, `remote: () async throws -> Value` and a timeout. It
     publishes a `state`: `.local(Value)` at once when there is local data, `.loading` when not, then
     `.loaded(Value)` or `.failed(local: Value?, message:)`.
   - It never replaces content with a spinner: a refresh keeps what is showing.
   - `retry()` runs the remote part again. Pages call it from Try again and when the network comes back.

3. **Pages use it**
   - **Album** (`AlbumView`): local = saved details (`offlineLibrary.detail(id)`), shown at once. Online, the
     fetched details replace them. Failed with local data: tracks stay, R90 notice above them. Failed with no
     local data: R17PageError as today (now bounded by the 4 s limit). Offline: unchanged (R82AlbumOffline).
   - **Playlist** (`UserPlaylistView`, `App/Playlists.swift`): save each opened playlist (`details`) in the existing
     `Offline/playlists.json`; local = saved playlist, or a playlist built from its download's entries. Same
     states as the album page. Offline the page follows the new R90PlaylistOffline boards (built from
     R82AlbumOffline on R19Playlist): every saved track listed, downloaded rows marked ↓, the rest greyed (.4) with
     R24AlbumOfflineTap's banner on tap, "Playlist · N of M tracks downloaded", Download circle dimmed, no Add music.
     With no saved playlist and no download it shows R82NotDownloaded ("This playlist isn’t downloaded…"; the
     `NotDownloaded` view already takes the noun). Today it shows an error.
   - **Tracks** (`TracksView`, `LibraryTracks`): local = the downloaded tracks (`offlineLibrary.tracks`, cached in
     step 5), shown at once with the usual count, Play/Shuffle and letter groups. The full list replaces them when
     it loads. Failed: the downloaded tracks stay with the R90 notice under the find field (R90TracksLoadFailed).
     Nothing downloaded and failed: R17PageError. The whole library can be a large answer, so this call keeps the
     session limits (15 s idle, 60 s in all) rather than 4 s: the downloaded tracks show meanwhile, and a slow but
     working link isn't counted as offline.
   - **Favourites, Recently played**: kept on the 4 s first-load limit and R17PageError (Favourites' three lists
     share one limit, so one slow moment doesn't count three times toward offline). Which tracks, albums and artists are
     favourites, and what was played on other devices, is known only to the server; a downloaded track's saved
     `favorited` flag is a copy from when it was downloaded, so showing it first could show wrong favourites. (Open
     question 3.)
   - **Home and the library tabs**: already local first. `loadLibrary` (the whole album and artist lists) keeps
     the session limits (15 s idle, 60 s in all), for the same reason as Tracks; `LibraryStatus` keeps its spinner
     only when nothing has ever been saved.

4. **Network comes back** (`App/AppModel.swift`)
   - `AppModel` already runs `NWPathMonitor`. When the path comes back, it bumps a `networkReturned` counter.
     Pages in a failed state watch it (`onChange`, not their task's id, so a loaded page never reloads) and load
     again. `loadLibrary` and `playlists.load` already rerun when
     `offline` turns off.

5. **Fix the freeze** (`App/OfflineLibrary.swift`, `Player/Downloads.swift`, `App/AppModel.swift`)
   - Cache the downloaded track list, the downloaded album ids and `downloadedArtistIds` next to
     `Downloads.localIndex`, rebuilt only when `items` or `onDisk` change (the same invalidation `localIndex`
     uses). `hasFiles(artist:)` becomes a set lookup.
   - Any other cause found while profiling gets fixed at its source, not with a time limit.

6. **Logging**: `console()` lines for timeouts and fallbacks ("album <id>: timed out after 4 s, showing 3 local
   tracks"), and `PlayLog` lines when the app goes offline because requests failed.

## UI and boards

The UI is in the iOS app (`src/clients/Coral.iOS`). Its design rules: the user's rule (follow Apple's HIG), and
the iOS canvas's Final page (renders in `docs/design/review/`, approvals in `docs/design/approved-boards.txt`).
Those name no boards folder in the repo (the iOS boards live on the canvas), so the new boards are in
`docs/design/ios/boards/`, next to the iOS design docs. The user approved all eight R90 boards on 2026-12-14 with
one copy change (applied); they are listed in `approved-boards.txt`.

New boards (one notice, the only new UI):
- `R90AlbumLoadFailed.dc.html`, `R90AlbumLoadFailedLight.dc.html`: album page online, the fetch failed, the
  downloaded tracks shown, and above them the notice.
- `R90PlaylistLoadFailed.dc.html`, `R90PlaylistLoadFailedLight.dc.html`: the same on a playlist page.
- `R90TracksLoadFailed.dc.html`, `R90TracksLoadFailedLight.dc.html`: the Tracks page with the downloaded tracks
  and the notice under the find field.
- `R90PlaylistOffline.dc.html`, `R90PlaylistOfflineLight.dc.html`: a playlist page offline (see What changes, 3).

Approved by the user ("Approved with one copy change: cut the second sentence."). For the build: the boards'
tab bar (labels, no icons) and status bar glyphs are stand-ins; build the existing tab bar and the system status
bar as they are.

Round number: task #99 also needs a new iOS board round. This plan drew its boards first (committed), so it keeps
R90; #99 takes the next free number. If #99's boards land first after all, these are renamed to the next number
before merge.

The notice copies R17PageError's look (15pt subheadline in the cover's secondary colour, Try again as the
existing `PillButton`), in the place where R82NotDownloaded sits, above the track list:
"Couldn’t reach saturn." with the Try again pill under it (`saturn` = the server's host name, as R82). No second
sentence: the list and its download marks already show what is on the phone. VoiceOver reads "Couldn’t reach
saturn." as a status, then the Try again button. The album, playlist and Tracks pages show it.

Changed loading states with no new look: a page with local data shows it in place of the spinner (the
R17Album / R19Playlist layouts with fewer rows). The spinner (R17PageLoading) shows only when there is nothing
local. No board needed for that.

## Files

- `src/clients/Coral.iOS/Coral/API/CoralAPI.swift`: timeouts, `withTimeout`, `APIError.timedOut`.
- `src/clients/Coral.iOS/Coral/App/LocalFirst.swift` (new): the loader.
- `src/clients/Coral.iOS/Coral/App/AppModel.swift`: probe timeout, `requestFailed()`, `networkReturned`,
  cached `downloadedArtistIds`.
- `src/clients/Coral.iOS/Coral/App/OfflineLibrary.swift`, `Player/Downloads.swift`: cached lists.
- `src/clients/Coral.iOS/Coral/App/Playlists.swift`: saved playlist details, local playlist from a download.
- `src/clients/Coral.iOS/Coral/App/PlaybackHub.swift`: handshake limit.
- `src/clients/Coral.iOS/Coral/Player/Prefetch.swift`, `Player/LiveDownloads.swift`, `UI/Images.swift`: sessions
  with limits.
- `src/clients/Coral.iOS/Coral/UI/LibraryPages.swift` (album page, R90 notice view next to `PageError`),
  `UI/PlaylistViews.swift` (online R90 and the R82AlbumOffline layout offline), `UI/CollectionPages.swift`
  (Tracks local first with R90; Favourites, Recently played: timeout only).
- `src/clients/Coral.iOS/CoralTests/OfflineFirstTests.swift`: this task's unit tests. Task #99 owns the
  `CoralTests` target. #99 hadn't merged, so `project.yml` carries #99's hunk byte for byte (same name, type, host
  app, scheme entry), and the two merge cleanly. #99 has since dropped its `.github/workflows/ios.yml` line (CI for
  CoralTests is a separate task), so this task doesn't touch CI either.
- `src/clients/Coral.iOS/CoralUITests/StalledServerUITests.swift`: a UI test that needs no Coral server (it runs
  its own silent listener).
- `docs/design/ios/boards/R90*.dc.html` (committed with the plan).
- `src/clients/Coral.iOS/Coral/Player/Downloads.swift`: also the download session with a 90 s idle limit, and
  `Downloads.index` (one pass building files, albums, tracks and artists; testable).

## Testing

Unit tests in `CoralTests` (the target from #99; no server needed; not in CI yet, see Files).
Run them the way #99 does on this Mac: regenerate the project after `project.yml` has the target, then test
without signing:

```bash
bash .kiruna/setup-ios.sh   # xcodegen generate, needed once project.yml has CoralTests
cd src/clients/Coral.iOS
kiruna-xcodebuild -project Coral.xcodeproj -scheme Coral test -only-testing:CoralTests \
  CODE_SIGN_STYLE=Manual CODE_SIGN_IDENTITY=- DEVELOPMENT_TEAM= PROVISIONING_PROFILE_SPECIFIER=
```

If #99's merged invocation differs from this, use #99's exactly. The tests cover:
- `LocalFirst`: local value shows before the remote call returns; a remote success replaces it; a remote call
  slower than the timeout ends as `.failed` with the local value kept, within the timeout plus a small margin; a
  remote error with no local value is `.failed(local: nil)`; `retry()` after a failure reaches `.loaded`; a
  refresh never goes back to `.loading` while something is showing.
- `withTimeout`: returns the value when fast, throws `timedOut` and cancels the operation when slow.
- Fallback builders: the album detail from saved data or downloads, and the playlist built from a download's
  entries (order kept, only tracks on disk).
- The cached `downloadedArtistIds` equals the old computation, and changes when a download is added or removed;
  a performance test with 2,000 artists and 2,000 downloaded tracks.
- `AppModel`: failed first loads count toward going offline; a network-path return bumps `networkReturned`.

UI test `StalledServerUITests` (no Coral server): the app against a listener that accepts connections and never
answers must show the Offline pill within 15 s (it took 3.1 s; before, every request waited out 15 s with no total
limit and two probes were needed).

Measured, not profiled: this Mac's sandbox can't restore NuGet packages, so no scratch Coral server and no
downloads in the simulator. The freeze's cause was measured in CoralTests instead: the old per-artist rebuild
against 2,000 artists and 2,000 downloaded tracks against the new cached index.

By hand in the simulator (`kiruna-simctl`), when a scratch server is available:
- Freeze: launch with `-uitest-offline` and many downloads; open Home, Artists and Search.
- Poor network: a scratch "server" on a free port that accepts connections and never answers (a few lines of
  Python), set as the server address. Album and playlist pages must show local content at once and the R90 notice
  after about 4 s, Tracks the same with its downloaded tracks; a download in progress fails after 30 s
  of silence and shows Failed; the app goes offline (R24 pill) after the probes fail.
- Recovery: stop the stall server and start a scratch Coral API on its own port and data folder
  (`CORAL_Paths__Data=…`); pages in R90 reload on Try again or when the app goes back online. Stop both by PID.
- Existing UI tests keep passing (`CoralUITests`, against the scratch server).

## Open questions

1. Copy of the notice: answered by the user: "Couldn’t reach saturn." only, with Try again under it.
2. First-load limit of 4 s, and going offline after two failed requests in a row: right balance for a slow
   Tailscale link? (Assumed yes.)
3. Favourites and Recently played have nothing reliable on the phone. Save their last result too, so they also
   open at once? (Assumed no: they get the timeout and the existing error state. Saving them would need R90
   boards for those pages first.)
4. Render check: `kiruna-render` is installed, but the Claude Code sandbox stops the Chrome it starts (it can't
   bind its socket), so the R90 boards were not rendered here.
