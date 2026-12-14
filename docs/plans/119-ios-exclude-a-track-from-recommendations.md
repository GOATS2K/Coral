# 119. iOS: exclude a track from recommendations

## Goal
Bring task 107's "exclude a track from recommendations" (server + Coral.Web, PR #134) to Coral.iOS, with the same
API and the same copy as the web. The server already filters every track recommendation (More like this,
autoplay, playlist suggestions, radio), so this is client work only.

API (already in `src/server/Coral.Api/openapi.json`, not yet in the iOS generated client):
- `GET api/recommendations/excluded-tracks` → `[ExcludedTrackDto]` (track, artworks, excludedAt), newest first. Operation `ExcludedTracks`.
- `PUT api/recommendations/excluded-tracks/{trackId}` (`ExcludeTrack`), `DELETE …/{trackId}` (`IncludeTrack`); 404 `ApiError` on an unknown track / not excluded.

## Design (no board, no UI)
iOS rules: CLAUDE.md "Design rules" (iOS canvas Final page, `docs/design/review/*.png`, `docs/design/approved-boards.txt`),
the user's rule to follow Apple's HIG, and the shared copy rule in `docs/design/web/README.md`. New boards, round R91,
dark and light, in `docs/design/ios/boards/` (the folder task 105 uses), each copied from the closest board (R34/R79 track menu,
R23PlayingNextAdded notice, R24AlbumOfflineTap banner, R17PageError, R20Settings, R20Sessions), 402×874:

| Board | What it shows |
|---|---|
| `R91TrackMenuDontRecommend` (+`Light`) | Any track menu gains a last group: “Don’t recommend this track” (SF Symbol `circle.slash`, the web and desktop’s circle-slash glyph). On a playlist page “Remove from playlist” moves into its own group after it. |
| `R91TrackMenuRecommendAgain` (+`Light`) | Same, on a hidden track: “Recommend this track again” (`sparkles`). |
| `R91HiddenNotice` (+`Light`) | After hiding: R23’s glass notice above the mini player, round thumb, “Hidden from recommendations”, hairline, Undo. “Recommended again” after recommending again, Undo hides it again. |
| `R91SettingsHiddenRow` (+`Light`) | Settings’ first card (you, Sessions) gains “Hidden from recommendations” with the count (no value at 0). |
| `R91HiddenTracks` (+`Light`) | The list: lede “Coral leaves these tracks out of More like this, radio and playlist suggestions.”, 64pt rows (cover, title, the artists only as the subtitle, like album and playlist track rows, so the “Recommend again” pill, kept as is, never squeezes an album name). `R91HiddenTracksOffline` uses the same rows. |
| `R91HiddenTracksEmpty` (+`Light`) | Empty: “To hide a track, open its menu and choose “Don’t recommend this track”.” |
| `R91HiddenTracksFailed` (+`Light`) | Load failed: “Couldn’t load your hidden tracks.” (web’s line) and a Try again pill (R17PageError). |
| `R91TrackMenuOffline` (+`Light`) | Offline: the item greyed to .4 (R82), still tappable. |
| `R91SettingsHiddenRowOffline` (+`Light`) | Offline: the Settings row greyed to .4, still tappable. |
| `R91HiddenTracksOffline` (+`Light`) | Offline: the list as last loaded, Recommend again pills greyed to .4, still tappable. |
| `R91OfflineNotice` (+`Light`) | A tap on any of those offline: R24’s banner, `icloud.slash`, “You’re offline” / “You can change recommendations when you’re back online.” Nothing changes. |

Copy is the web’s, word for word, plus one line from task #118: offline follows #118’s rule for every player (greyed
controls, “You’re offline” / “You can change recommendations when you’re back online.”), so iOS and desktop behave the same
(#98). The web has no offline state, so that line is the one piece of copy the web doesn’t have. If #118 changes the rule, iOS follows.
These boards are not on `approved-boards.txt`: they wait for the user’s approval (design-guardian / the iOS design agent),
and only then is the UI built.

## What changes (code, after the boards are approved)
1. **Generated client**: add `ExcludedTracks`, `ExcludeTrack`, `IncludeTrack` to `openapi/openapi-generator-config.yaml`
   and generate, so `Coral/API/Generated` gets `excludedTracks`, `excludeTrack`, `includeTrack` and `ExcludedTrackDto`
   (alias `ExcludedTrack` in `Models.swift`). Built: only those three operations and the one schema are spliced into
   the committed files. A full regeneration from today's spec also makes fields the app keeps optional required
   (`SimpleTrackDto.sortIndex`/`genres`, `localSignInAvailable`, `DeviceDto.os`), which breaks decoding saved offline
   data and older servers; that is a separate change.
2. **`Coral/App/Recommendations.swift`** (new, like `Favourites.swift`): `@MainActor @Observable` with `hidden: Set<String>`,
   `version` (bumped per change, the Settings list reloads on it), `load()` after sign-in, `reset()` on sign-out,
   `isHidden(_:)`, `hide(_ track:)` / `recommendAgain(_ track:)` (server first, then the set; on error, nothing changes, except a 404 on recommend again (the track is already not
   hidden), which removes the id locally as #118 rules for desktop, and
   it is logged), each posting the R91 notice with Undo. Owned by `AppModel` (`app.recommendations`), loaded where favourites are.
3. **`Player.swift`**: `dropRecommendation(_ trackId:)`: removes it from `recommendations` (so More like this loses it) and
   removes every autoplay item after `index` with that track (local: `remove(atOffsets:)`, then `refreshNext()` /
   `lineUpAuto()`; Play on: hub `Remove` for the other device's unplayed autoplay items of that track, as
   `skipRecommendation` does, matching desktop’s plan in #118). The playing item is left alone.
4. **`Playlists.swift` `QueueNotice`**: an optional `undoRecommend: RecommendUndo` (trackId + whether Undo hides or
   recommends again); **`OfflineViews.swift` `QueueNoticeView`** calls it on Undo.
5. **`LibraryPages.swift` `TrackMenuItems`** (the native SwiftUI `Menu`; the system may wrap “Don’t recommend this track” to two
   lines, which is fine): a `Divider()` and the R91 item at the end (covers album, artist, search,
   Tracks, favourites, More like this, and the Queue / Up next rows, which also use `TrackMenuItems`, see open questions). **`PlaylistViews.swift`**: a `Divider()` before “Remove from playlist”.
6. **Offline** (#118’s rule): `hide` / `recommendAgain` first check `app.offline`; offline they post
   `Toast(symbol: "icloud.slash", title: "You’re offline", detail: "You can change recommendations when you’re back online.")`
   and do nothing else. The menu item, the Settings row and the Recommend again pills draw at .4 offline but keep their tap.
7. **`SettingsView.swift`**: the row after Sessions (count from `app.recommendations.hidden.count`, nil at 0) and a
   `HiddenTracksPage` (GET on appear and on `version`; spinner, R91HiddenTracksFailed with Try again, rows with `track.artistLine` as the subtitle, empty lede, list with Recommend again).

Boards draw the SF Symbols the plan names as outlines: `circle.slash`, `sparkles`, `person` (Go to Artist),
`trash` (Remove from playlist), `icloud.slash` (offline banner). The app uses the real SF Symbols and the native `Menu`.

## Files
- `src/clients/Coral.iOS/Coral/API/Generated/*` (regenerated), `Coral/API/Models.swift`
- `src/clients/Coral.iOS/Coral/App/Recommendations.swift` (new), `Coral/App/AppModel.swift`, `Coral/App/Playlists.swift`
- `src/clients/Coral.iOS/Coral/Player/Player.swift`
- `src/clients/Coral.iOS/Coral/UI/LibraryPages.swift`, `PlaylistViews.swift`, `OfflineViews.swift`, `SettingsView.swift`
- `src/clients/Coral.iOS/CoralTests/RecommendationsTests.swift` (new)
- `docs/design/ios/boards/R91*.dc.html` (22 boards)

## Tests
- Unit (`CoralTests`, real `Player` as `PlayerQueueTests` does): a queue with autoplay items before and after the playing
  one; `dropRecommendation` removes only the unplayed auto items with that track, keeps the user’s own items and the
  playing one, and drops it from `recommendations`/`shownRecommendations`.
- Play on: with the player remote, `dropRecommendation` sends one hub `Remove` with the ids of the unplayed autoplay items
  of that track (checked on the `HubCommand` passed to `send`).
- Build with `kiruna-xcodebuild` and run `CoralTests` on the task simulator.
- Manual/UI against a scratch Coral API on a free port with its own data folder: hide a track from a menu → notice,
  Undo; Settings count and list; Recommend again; menu label flips; More like this loses the track; offline: greyed item, row
  and pills, the R91OfflineNotice on tap and nothing changed; server stopped while online: R91HiddenTracksFailed. Screenshots of each R91
  state for design-guardian.

## Open questions (my default in brackets)
- Now playing’s More options: add the item there too? The web’s player bar menu has none [none, as on the web; track menus only].
- Queue and Up next rows: iOS's `QueueView.swift:155` uses `TrackMenuItems`, so they get the item, but the web's `queueMenu`
  doesn't have it. Task #118 asks the user the same question for desktop; iOS takes the same default and #118's answer
  decides it for both [keep it on Queue/Up next rows, as #118].
- Icon: SF Symbol `circle.slash`, the circle-slash glyph the web (`I.NoRecommend`) and desktop (#118) use, so the apps
  match [circle.slash; `sparkles` for Recommend again, as the web's Sparkle].
- Swipe to “Recommend again” in the list as well as the pill? HIG allows both; web has only the pill [pill only].
- Boards couldn’t be checked with kiruna-render here: its Chrome (and a WebKit fallback) can’t start inside this task’s
  sandbox. They should be rendered and checked before approval. (Build: the redrawn boards were checked in the task
  simulator's Safari instead, served as .html from a local port.)

## Build notes
- Offline track menu item: a system `Menu` ignores opacity and only dims `.disabled` items, which can't be tapped.
  The item stays as drawn online and still taps (the R91OfflineNotice explains); the Settings row and the Recommend
  again pills are greyed to .4 as drawn. Making the menu item `.disabled` offline instead would grey it but drop the
  notice. #121's Start radio item follows this.
- Settings rows wrap a long title to two lines instead of cutting it off (“Hidden from recommendations” next to its
  count at 402pt). The Hidden from recommendations page uses the inline title, as its large title would be cut off.
- The notices (R91HiddenNotice, R91OfflineNotice) also show over Settings, which covers the app's own.
- UI test `CoralUITests.testHideFromRecommendations` (debug session: CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN) runs
  the whole flow, online and offline, with screenshots.
- The R91 boards the user approved were never committed by the first agent and were lost. They are redrawn in
  `docs/design/ios/boards/` from the table above and the user's ruling (artists-only subtitle), and also show the three
  build findings above. They are not yet on `approved-boards.txt`: the user (or the iOS design agent) records that.
