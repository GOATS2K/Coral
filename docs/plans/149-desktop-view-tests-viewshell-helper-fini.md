# 149 Desktop view tests: ViewShell helper (finish 125 / PR #141 on current main)

## Goal

Finish task 125: one `ViewShell` helper that gives Coral.Desktop view tests a signed-in shell with a `Lighting`
(so the `Now.*` / `Page.*` accent brushes exist) and a fake API whose `Me()` and other sign-in calls are stubbed.
PR #141 (branch `kiruna/125-desktop-view-tests-one-helper-that-gives`) conflicts with main and can't be reopened, so
this branch takes it over and the new PR replaces #141. 125's plan
(`docs/plans/125-desktop-view-tests-one-helper-that-gives.md`) stays the design; this plan only covers what main
added since. Test-only change: no product code, no UI.

## Where things stand

- Branch 125 is one test commit (`b4e635de`) plus its plan, based on `e52addc7` (merge of PR #139, hidden tracks
  / hide from recommendations, task 118). So the hide-from-recommendations view test (`HiddenTracksViewTests`) is
  already on `ViewShell` there.
- Since then main gained PR #140 (track radio, task 120): `TrackRadioViewTests.cs`, `TrackRadioTests.cs` and a
  `RadioForTrack` default stub in `Make.Api()`. PR #142 added `HubContextKindTests.cs` (no shell, not affected).
- `git merge-tree` shows one conflict: `Fakes.cs`, where 125's new stubs and #140's `RadioForTrack` stub sit at the
  same place in `Make.Api()`.

## What changes

1. **Merge** `origin/kiruna/125-desktop-view-tests-one-helper-that-gives` into this branch, then `origin/main`.
   Resolve `Fakes.cs` by keeping both: `Make.Api(bool admin)` with the `RecommendationsForTrack`, `RadioForTrack`,
   `Me()`, `Playlists()`, `ExcludedTracks()` and `Devices()` defaults. The doc comment lists radio as empty too.
2. **`TrackRadioViewTests` onto `ViewShell`** (the step 125's plan left to "whichever PR lands second"):
   - `var vs = await ViewShell.Create(api, name: "radio-view")` and `vs.Window()` replace the hand-built `Player`,
     `ShellViewModel`, inline `Lighting` and `MainWindow`.
   - Its `Playlists()` stub and the `Me()` 404 workaround go (the defaults cover them). Its own `Playlist`,
     `RecommendationsForPlaylist` and per-step `RadioForTrack` stubs stay, set on the API before `Create`.
   - One difference: the player's API getter now follows `shell.Api` instead of the captured `api`; same object, so
     no change in behaviour.
3. **Drop now-redundant stubs in the view-model tests** that main or #118 added (these draw nothing, so they stay off
   `ViewShell`, as 125's plan says, but they use `Make.Api()` and get the defaults):
   - `HiddenTracksTests.OfflineTheSettingsRowExplainsInsteadOfOpening`: its `Me()` and `Devices()` stubs.
   - `PlaylistMoreLikeThisTests.PlusAddsTheTrackAndThePageShowsIt`: its `Playlists()` stub and `Me()` 404 workaround.
   If a test turns out to rely on the 404 (e.g. a check on `IsAdmin` or the user name), its stub stays.
4. **`ViewShellTests` capture folder** (found while testing): its `CORAL_VIEW_OUT` capture saved without creating the
   folder, so with `CORAL_VIEW_OUT` set to a folder that doesn't exist yet it failed whenever it captured first. It now
   calls `Directory.CreateDirectory` like the other view tests.
5. **Everything else from 125 as built**: `ViewShell.cs`, `ViewShellTests.cs` (accent brushes set, `IsAdmin`
   false/true, primary dialog button draws the accent), and the moves of `BannerMenuTests`, `MergeOthersTests`,
   `PlaylistMoreLikeThisViewTests`, `OfflineViewTests`, `RemoteControlTests` and `HiddenTracksViewTests`. After the
   merge I re-check each against main's versions of those files (none changed on main besides the files above, but
   I'll grep for any new `new Lighting(` / `new MainWindow` outside `ViewShell` and `Snapshots`).

## Files

- `tests/clients/Coral.Desktop.Tests/Fakes.cs` (merge conflict)
- `tests/clients/Coral.Desktop.Tests/TrackRadioViewTests.cs` (onto `ViewShell`)
- `tests/clients/Coral.Desktop.Tests/HiddenTracksTests.cs`, `PlaylistMoreLikeThisTests.cs` (drop redundant stubs)
- From 125, via the merge: `ViewShell.cs`, `ViewShellTests.cs`, `BannerMenuTests.cs`, `MergeOthersTests.cs`,
  `PlaylistMoreLikeThisViewTests.cs`, `OfflineViewTests.cs`, `RemoteControlTests.cs`, `HiddenTracksViewTests.cs`,
  `docs/plans/125-…md`
- This plan.

## How it is tested

- `dotnet test tests/clients/Coral.Desktop.Tests`, twice in a row, to check nothing depends on test order (the
  accent brushes live in shared `Application.Current.Resources`). Report pass counts from both runs.
- `ViewShellTests` (from 125) is the test that accent brushes are set.
- One run of `TrackRadioViewTests` with `CORAL_VIEW_OUT` set, to see the radio menu and toasts still draw with the
  coral accent; one frame attached to the report.
- `grep` that no view test outside `ViewShell.cs` and `Snapshots.cs` builds its own `Lighting` or `MainWindow`
  around a hand-built shell (`RemoteControlTests` keeps its own small window on the `ViewShell` shell, per 125).

## Open questions

- **Which "#139"**: I read "hide-from-recommendations (#139)" as GitHub PR #139 (task 118, hidden tracks), which
  125's branch already covers; task #139 (kiruna QA scratch server) has no Desktop tests. Nothing more to move there
  beyond the VM-test stub cleanup above.
- **Push and PR**: the task asks to push and open the PR, but this box's rules say kiruna pushes and opens it after
  review. I'll commit only, and put "Replaces #141" at the top of the PR description text in my report for kiruna
  to use.
- 125's own open questions (leave `Snapshots.cs` alone, coral as the fixed accent, leaked `Lighting`s) stand as they
  were.
