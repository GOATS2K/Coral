# 148: iOS track radio (finish task 121 / PR #138 on current main)

## Goal

Land task 121's iOS track radio (R92) on today's main. 121 built it on branch `kiruna/121-ios-track-radio`
(PR #138), which now conflicts with main. This task takes that branch as it is, merges main, fixes what main's
changes need, tests it on the simulator, and replaces #138. 121's plan (`docs/plans/121-ios-track-radio.md`) and
its approved R92 boards stay as they are: no redesign.

## Where 121 left it

Built and committed on its branch (3 code commits after the plan): `RadioForTrack` in the generated client,
`APIError.notFound` for 404, `PlaybackContext.Kind.radio`, `Player.startRadio` / `playRadio`, the hub mapping
(`.radio` → `Other` with the seed id, no name), a tolerant `HubContextKind` decoder, "Start radio" in
`TrackMenuItems` after Add to queue (offline: greyed .4, tappable, R24 banner, no request), the two failure
notices, the "Playing from <title> radio ›" line on Now Playing, `CoralTests/RadioTests.swift` and
`CoralUITests.testTrackRadio`. Board notes said the offline look was never seen on the simulator.

## What changed on main since, and what it means here

- **#137 offline-first loading (task 105)**: `APIError` is now `Equatable` and has `.timedOut` and `isNetwork`;
  `CoralAPI.run` reports network failures toward offline. A trial merge (`git merge-tree`) auto-merges
  `CoralAPI.swift` with both `.notFound` and `.timedOut` in the enum and in `errorDescription`; `.notFound(String)`
  keeps the synthesized `Equatable`. A radio request that times out or can't reach the server counts toward
  offline (as every call does) and shows "Can’t start radio right now". `startRadio` keeps plain `api.run`
  (no page first-load limit: it's a user action, like Add to playlist).
- **#143 smoke tests wait instead of sleeping**: `testTrackRadio` already waits on elements
  (`waitForExistence`, `tapButton(timeout:)`), no sleeps. I check it against the helpers as they are on main
  (`tapButton`, `openNowPlaying`, `enter(_:in:)`, `shot`) and the new waiting style.
- **#140/#144 web media session**: web only; nothing for iOS.
- **Desktop track radio (#140, task 120)**: hub mapping is `Other` with the seed id and no name
  (`Coral.Desktop/Playback/Player.cs:948`). 121 already sends no name (`RemoteControl.swift`, tested in
  `testRadioGoesToTheHubAsOtherWithTheSeedAndNoName`), so nothing changes. Desktop offline: Start radio greyed
  and tappable, a tap shows "You’re offline" / "You can start a radio when you’re back online."
  (`Menus.cs:132`, `Downloading.cs:212`). 121's iOS item does the same, with the same copy.

## Changes

1. `git merge origin/kiruna/121-ios-track-radio` into this branch (fast-forward onto main's base), then
   `git merge origin/main`.
2. The only text conflict is `docs/design/approved-boards.txt`: keep main's lines (R90 and the rule notes) and
   121's R92 block, R92 after R90.
3. Build, then fix whatever main's changes break at compile time (none expected from the trial merge).
4. Offline look check (121's open risk): on the simulator, offline, open a track menu and see whether the
   system `Menu` honours `.opacity(0.4)` on the Start radio label while the item stays tappable. If it doesn't
   dim, I report it and keep the item tappable with the banner (desktop's behaviour), rather than invent a
   new look; no board changes in this task.
5. Design check with the design-guardian agent on the R92 screens (menu, offline menu, banner, both notices,
   Playing from), from simulator screenshots.

Files (expected): `docs/design/approved-boards.txt` (conflict), possibly small fixes in
`src/clients/Coral.iOS/Coral/API/CoralAPI.swift`, `Coral/UI/LibraryPages.swift`, `Coral/UI/NowPlayingView.swift`,
`CoralUITests/CoralUITests.swift`. Everything else comes from 121 unchanged.

## Tests

- `xcodegen generate`, then `kiruna-xcodebuild` build and the unit tests (`CoralTests`, including
  `RadioTests`) on this task's simulator.
- Smoke tests: the CI subset (`testWrongPasswordShowsError`, `testStaleTokenRefreshes`, `testDownloadAlbum`,
  `testRound83`, `testPlaylistFlow`) against a throwaway API from `scripts/ci-server.sh` on a free port with its
  own work folder (never 5031), stopped by PID afterwards.
- `testTrackRadio` against the same server, with a debug session. The CI library is three sine tones on one
  album: the 404 path ("No similar tracks yet", queue unchanged) and the menu order work if a track has no
  embeddings; the full radio (Playing from, tap to the album) needs similar tracks on other albums. If the scratch
  server can't produce embeddings here, I run the 404 and menu parts and say the rest wasn't run.
- Manual on the simulator: offline Start radio (greyed, banner, no request), screenshots for the design check.

## Build notes (what the build found)

- Merge: only `approved-boards.txt` conflicted (kept R90 and R92). Main's changes needed no code fixes.
- Offline look, checked on the simulator: a system `Menu` ignores `.opacity(0.4)` on an item's label, so
  Start radio looked the same as online. Only `.disabled` dims an item, and then it takes no tap (no banner).
  Per open question 1 the item stays tappable with the banner (desktop's behaviour) and the no-op opacity is
  removed, and so is its "Unavailable offline" VoiceOver value (the item still acts). The greyed look on `R92TrackMenuRadioOffline` can't be
  built with a system menu; changing that is the user's call.
- `testTrackRadio`: a lone search match shows as the Top result card, which has no ··· menu, so the test's
  `openTrackMenu` uses the Tracks scope (and Show everything offline); it leaves search before opening Now
  Playing, as the keyboard covers the mini player.
- New `testTrackRadioOffline` (forced offline with `-uitest-offline`): Start radio is in the menu, a tap shows
  "You’re offline" / "You can start a radio when you’re back online." and the queue stays empty.
- The CI fixture's tones are 20 s, too short for embeddings (60 s minimum), so every radio there is a 404.
  For the full radio the scratch server also got three albums of 70 s tones (made locally, not committed).
- Second merge of main (#119, R91 hide a track from recommendations): the generated client keeps both
  `RadioForTrack` and #119's `ExcludedTracks` / `ExcludeTrack` / `IncludeTrack` (main's files plus 121's radio
  additions). `TrackMenuItems` has Start radio after Add to queue and #119's Don't recommend group last. #119's
  Recommend again treats a 404 as "not hidden on the server"; with this branch's middleware a 404 arrives as
  `APIError.notFound`, so it catches that too (on main the 404 arrived as `.server` and the branch was never hit).

## Delivery

kiruna pushes the branch and opens the PR after the code review. The PR text says it replaces #138.

## Open questions (my defaults)

1. Offline look if a system `Menu` won't dim an enabled item: keep it tappable with the banner (as desktop) and
   report it. Default: this.
2. No embeddings on this Mac's scratch server: run what can run, report the rest. Default: this.
3. Radio timeouts: plain `api.run` (15 s idle / 60 s total), no shorter limit. Default: this.
