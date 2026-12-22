# 390 Coral.iOS: split the large files and move models out of Coral/UI

## Goal

The code is easier to read and change. No behaviour or look changes. Every file under `Coral/` (outside
`API/Generated`) is under about 500 lines, one screen per file (`docs/ios-code-rules.md`). Models live in `Coral/App`
or `Coral/Player`. `AppModel` is split into the parts it already has. `Player` and `RemoteControl` are split along
their MARK sections.

Paths below are under `src/clients/Coral.iOS/`. Line counts are main at ad252112.

## What is over 500 lines now

| File | Lines |
| --- | --- |
| `Coral/UI/LibraryPages.swift` | 1261 |
| `Coral/UI/NowPlayingView.swift` | 1252 |
| `Coral/UI/SettingsView.swift` | 1242 |
| `Coral/Player/Player.swift` | 1126 |
| `Coral/UI/PlaylistViews.swift` | 869 |
| `Coral/App/RemoteControl.swift` | 754 |
| `Coral/App/AppModel.swift` | 722 |
| `Coral/UI/SearchView.swift` | 574 |
| `Coral/UI/CollectionPages.swift` | 519 |
| `Coral/Player/Downloads.swift` | 508 (stays: see below) |

`LibraryTracks` already moved to `Coral/App/LibraryTracks.swift` (an earlier task).

## How the commits go

Git history stays readable. Three kinds of commit, never mixed:

1. **Access commits** (edits only). A type or member that moves to another file can no longer be `private` or
   `fileprivate`. An access commit drops `private` from exactly those declarations (to internal): one for the UI
   files, one for `Player` and `RemoteControl`. Nothing else changes.
2. **Move commits** (moves only). Declarations are cut from one file and pasted unchanged into a new or existing file,
   with the file's `import` lines. Members of `Player` and `RemoteControl` are wrapped in `extension Player { }`.
   `work/check-move.sh <commit>` checks each one: the removed lines and the added lines are the same lines, apart
   from `import`, blank lines and the extension wrappers.
3. **Edit commits** for the `AppModel` split, which cannot be a pure move (see below). It says what it rewires.

`xcodegen generate` runs after every commit that adds a file (`Coral.xcodeproj` is not in git). Every commit builds.
New screen folders sit under `Coral/UI/` (`ci-smoke-tests.sh` matches `Coral/UI/*` and `Coral/App/*` with
subfolders, so it still picks every smoke test).

## What moves where

### `Coral/UI/NowPlayingView.swift` → `Coral/UI/NowPlaying/`

| New file | Moves there | About |
| --- | --- | --- |
| `NowPlayingView.swift` | `NowPlayingView` | 475 |
| `NowPlayingParts.swift` | `OverArtIcon`, `PanelGlass`, `MoreLikeThisTap`, `Fade`, `Swap`, `Wash`, `SeekBar`, `BufferSweep`, `SheetScroll`, `OffsetReader`, `HeroStatusBar`, `StatusBarScheme`, `ModeCircle` | 210 |
| `UpNextRows.swift` | `QueueRow`, `AutoplayButton`, `SimilarRow`, `LoadingRing`, `ProgressLine` | 195 |
| `MoreOptionsMenu.swift` | `MoreOptionsMenu` | 125 |
| `PlayOnSheet.swift` | `PlayOn`, `DevicesGlyph`, `deviceSymbol`, `PlayOnSheet`, `VolumeSlider`, `OptionalAccessibilityFocus`, `RoutePicker` | 195 |
| `UpNextDesign.swift` | `UpNextDesign` and its 5 `#Preview`s | 90 |

`SheetScroll` is an `@Observable` class, but it is the sheet's own scroll offset (view state), so it stays in UI.

### `Coral/UI/SettingsView.swift` → `Coral/UI/Settings/`

| New file | Moves there |
| --- | --- |
| `SettingsSheet.swift` | `SettingsSheet`, `serverHost` |
| `SettingsParts.swift` | `SettingsPage`, `SettingsColor`, `SettingsCard`, `SettingsSection`, `SettingsSeparator`, `Chevron`, `SettingsLink`, `SettingsValueRow`, `AboutSection`, `Checklist`, `poll`, `ago` |
| `AccountPage.swift` | `AccountPage`, `Avatar`, `SignOutCard` |
| `ChangePasswordPage.swift` | `ChangePasswordPage` |
| `AppearancePage.swift` | `AppearancePage` |
| `PlaybackPage.swift` | `PlaybackPage` |
| `QualityPage.swift` | `QualityPage` |
| `HiddenTracksPage.swift` | `HiddenTracksPage`, `HiddenTrackRow` |
| `SessionsPage.swift` | `SessionsPage`, `DeviceRow` |
| `RenameDevicePage.swift` | `RenameDevicePage` |
| `MusicFoldersPage.swift` | `MusicFoldersPage`, `PlusMinus` |
| `AddFolderSheet.swift` | `AddFolderSheet`, `FolderField` |
| `SoundAnalysisPage.swift` | `SoundAnalysisPage`, `ScanBar` |
| `AboutPreview.swift` | `AboutPreview` and its 6 `#Preview`s |

Each file is under 230 lines.

### `Coral/UI/LibraryPages.swift` → `Coral/UI/Library/`

| New file | Moves there | About |
| --- | --- | --- |
| `AlbumView.swift` | `AlbumView`, `AlbumTrackRow` | 370 |
| `ArtistView.swift` | `ArtistView`, `MostPlayedRow` | 220 |
| `DiscographyView.swift` | `DiscographyView`, `ReleaseRow`, `GlassPill` | 220 |
| `TrackMenuItems.swift` | `TrackMenuItems` | 100 |
| `PageParts.swift` | `PageBar`, `PageSectionHeader`, `PlayShuffle`, `PagePill`, `FavouriteButton`, `ArtScrim`, `BottomScrim`, `LoadFailedNotice`, `PageError`, `ArtCover` | 280 |
| `Coral/App/ReleaseGroup.swift` (model) | `ReleaseGroup`, `yearText` | 70 |

### `Coral/UI/PlaylistViews.swift` → `Coral/UI/Playlists/`

| New file | Moves there |
| --- | --- |
| `PlaylistsPage.swift` | `PlaylistsPage`, `PlaylistsControls`, `PlaylistArt` |
| `UserPlaylistView.swift` | `UserPlaylistView`, `PlaylistTrackRow` (about 400) |
| `NewPlaylistSheet.swift` | `NewPlaylistSheet` |
| `AddToPlaylistSheet.swift` | `AddToPlaylistSheet`, `SheetInk2` |
| `AddMusicSheet.swift` | `AddMusicSheet` |
| `PlaylistSheetParts.swift` | `SheetTitle`, `NewPlaylistInk`, `SheetField`, `PlaylistsLine` |
| `Coral/App/Playlists.swift` (end of file) | `NewPlaylistRequest` (model) |

### `Coral/UI/CollectionPages.swift` → `Coral/UI/Collections/`

| New file | Moves there |
| --- | --- |
| `CollectionPage.swift` | `CollectionPage` and its extension, `LibraryTrackRow`, `PageSegments`, `startPlaying`, `CardSection` |
| `FavouritesView.swift` | `FavouritesView`, `FavouriteArtistRow` |
| `TracksView.swift` | `TracksView` |
| `RecentlyPlayedView.swift` | `RecentlyPlayedView` |
| `RecentlyAddedView.swift` | `RecentlyAddedView` |
| `Coral/App/DayGroup.swift` (model) | `DayGroup` |
| `Coral/App/FavouriteLists.swift` (model) | `FavouriteLists` |

### Other models in `Coral/UI`

| From | Moves | To |
| --- | --- | --- |
| `UI/SearchView.swift` (574 → about 495) | `SearchPage`, `TopResult`, `RecentSearches` | `Coral/App/SearchModels.swift` |
| `UI/Images.swift` | `ImageStore`, `GlowStore` (actors), the `UIImage` colour extension | `Coral/App/ImageStore.swift` |
| `UI/DownloadsView.swift` | `DownloadQuality`, `DownloadFormat` | `Coral/Player/DownloadQuality.swift` |
| `UI/TrackDetails.swift` | the `Track` analysis extension, `MoodScore` | `Coral/App/TrackAnalysis.swift` |
| `UI/VolumeHold.swift` | the whole file (`git mv`) | `Coral/App/VolumeHold.swift` |

`LetterJump`, `DotGridView`, `downloadStatus` and the colour enums stay: they are UI.

### `Coral/Player/Player.swift` (1126 → about 410)

The parts are moved as `extension Player` files. Stored properties cannot go in an extension, so they stay in
`Player.swift`. An access commit first drops `private` from the members the new files share. That is 63 members of
`Player` and 42 of `RemoteControl` (and the setters of their `private(set)` state), so the rest of the app can now
reach them too. Swift has no access level for "these files only". Giving the parts their own objects (open question
2) would take that back.

| New file | Moves there | About |
| --- | --- | --- |
| `Coral/Player/QueueItem.swift` | `QueueItem`, `PlaybackContext` | 40 |
| `Coral/Player/Player+PlayOn.swift` | MARK Play on: `mirror`, `tick`, `resume`, `halt`, `Mirrored`, the remote queue edits | 145 |
| `Coral/Player/Player+Engine.swift` | MARK Queue → mpv and MARK mpv events | 290 |
| `Coral/Player/Player+Autoplay.swift` | MARK Autoplay: `reseed`, `lineUpAuto`, `bestSeeds`, `autoChanged`, `dropPendingAuto` | 100 |
| `Coral/Player/Player+LockScreen.swift` | MARK Lock screen and Control Center, MARK Audio session | 140 |

I keep them as extensions. Autoplay and the lock screen read and write the queue, the index and the pause state on
every change. As their own objects they would need new wiring, which can change what they do. See open question 2.

### `Coral/App/RemoteControl.swift` (754 → about 280)

| New file | Moves there |
| --- | --- |
| `Coral/App/HubMapping.swift` | the `UUID`, `Player.RepeatMode` and `Player` hub extensions at the top |
| `Coral/App/RemoteControl+State.swift` | MARK State from the server, MARK Silence |
| `Coral/App/RemoteControl+Playing.swift` | MARK Being the player |
| `Coral/App/RemoteControl+PlayOn.swift` | MARK Play on (`Row`, `rows`, `playOn`, volume, failures, problems) |

### `Coral/App/AppModel.swift` (722 → about 260)

Four `@MainActor @Observable` parts, made from code `AppModel` already has. `AppModel` owns them as `let`s.

| Part | File | What it holds |
| --- | --- | --- |
| `Navigation` (`app.nav`) | `Coral/App/Navigation.swift` (with `TabPath`) | `tab`, `lastTab`, `stacks`, `path`, `searchOpen`, `accountOpen`, `nowPlayingOpen`, `settingsOpensDownloads`, `backTitle`, `title`, and what is shown over everything: `toast`, `queueNotice`, `heroStatusBar`, `offlineInfo`, `newPlaylist`, `addToPlaylist`, `trackDetails`, `downloadTrack`. `Route` and `Section` move here. |
| `AppSettings` (`app.settings`) | `Coral/App/AppSettings.swift` | `theme`, `wifiQuality`, `mobileQuality`, `gapless`, `loadAhead`, `playlistSort`, `downloadQuality`, `downloadOnMobile`. `ThemeChoice` and `StreamQuality` move here. |
| `Reachability` (`app.reachability`) | `Coral/App/Reachability.swift` | `offline`, `backOnline`, `onMobile`, `hubConnected`, `networkReturned`, the probe loop, `checkServer`, `requestFailed`, `networkPath`, `reachable`, the `NWPathMonitor`, `FailureCount` |
| `Catalog` (`app.catalog`) | `Coral/App/Catalog.swift` | `albums`, `albumsById`, `artists`, `artistIndex`, `albumOrder`, `libraryError`, `restore`, `loadFirst`, `loadLibrary`, `design(albums:)`, `design(artists:)`, `artwork`, `artistCover`, `remember`, `LibraryLists`, `LibraryRefresh`, `LibraryArtist` |

`AppModel` keeps the session (`api`, `username`, `server`, `role`, `signIn`, `signOut`, `forgetLibrary`, `makeAPI`),
`init`, the models it already owns (`downloads`, `favourites`, `recommendations`, `ratings`, `playlists`, `library`,
`offlineLibrary`, `listening`) and the helpers that join two parts (`greyed`, `hasFiles`, `explainGreyed`,
`explainOfflineDownload`, `quality`).

The wiring between parts stays what it is now, written as closures set in `AppModel.init`:
- Back online: `Reachability` calls `onBack`, and `AppModel` loads the playlists and the library, as the `didSet` does now.
- `onMobile` changes: `downloads.run()`. `downloadOnMobile` changes: `downloads.mobileChanged()`.
- `Reachability` reads the API through `AppModel` and tells `remote` about the network, as now.
- `Catalog` gets `listening`, `store`, `playlists` and `offlineLibrary` in its `init`.

Commits: one edit commit makes the four parts (the moved lines stay as they were, only the wiring lines change; one
commit, since the four parts are cut from the same lines of `AppModel.swift`), with forwarders so no call site
changes. Then one commit per part renames the call sites in the app (`app.offline` → `app.reachability.offline`, `app.tab` → `app.nav.tab`,
and so on), with no other change. The 9 types with `weak var app` keep it and read through the parts.

The tests stay unchanged (see open question 1), so `AppModel` keeps a forwarding property for each name the tests
use: `offline`, `networkReturned`, `networkPath`, `countRequestFailure`, `reachable`, `networkFailure`, `tab`,
`path`, `stacks`, `albums`, `albumsById`, `artists`, `artistIndex`, `albumOrder`, `libraryError`,
`loadLibrary(fetch:)`, `LibraryAnswer`, `artistCover`, `design`. (`backTitle` stays a method of `AppModel`.) They sit in one marked block. A view reading a forwarder is tracked on the part's
property, so it redraws as now.

### What stays over or near 500

- `Coral/Player/Downloads.swift` (508): about 500, as the task allows. It is one model with no MARK part that stands
  alone. The PR says so.
- `Coral/UI/NowPlaying/NowPlayingView.swift` (553 after the merge of main's Now playing work: cover swipes, pull to
  close, the scrolling title). It is one view. Moving its panel to an extension file would make its 13 `@State` and
  `@Environment` properties non-private; making the panel a child view is a change of its own. `SearchView.swift`
  (about 495) is one view too.
- Main's new Now playing parts went to their own files: `CoverSwipe.swift`, `Marquee.swift`, `PullToClose.swift`.

### Docs

- `README.md` Layout: `Player.swift` line, plus the new parts of `AppModel` and the UI folders. Own commit.

## Copy

No copy changes. Every string moves with its view, unchanged.

## How I test it

- **Builds**: Debug and Release (`kiruna-xcodebuild build`), 0 warnings in Swift 6 mode, after every commit.
- **Moves**: `work/check-move.sh` on every move commit, and `git diff main --stat -M -C` in the PR.
- **Unit tests**: all of `CoralTests`, test files unchanged (`git diff main -- CoralTests CoralUITests` is empty).
- **UI tests**: the whole `CoralUITests` suite once against the coral service (`scripts/test-server.sh`, about
  30 min), since `AppModel` is app-wide state. Smoke tests while building.
- **Lint**: `scripts/lint.sh` (SwiftLint is not on this Mac; CI runs it).
- **Line counts**: `find Coral -name '*.swift' -not -path '*Generated*' | xargs wc -l` in the PR, none over about 500.
- **Same look**, before (main from `kiruna-main-checkout`) and after (the branch), same simulator, same coral server data:
  - With real music: `PageShotsUITests.testCopyScreens` (Home, Settings pages, offline info), `ShotsUITests`
    (album hero, top bars, glass surfaces), `DotGridUITests` (Home, album, artist, Now playing, queue, equalizer)
    and `UpNextUITests`. The other screenshot tests type a username and password, and the coral service's user
    has none, so they stop at sign-in on main and on the branch.
  - `ViewShots` with `CORAL_SHOTS` (every `ShotCases` case, light and dark, fake data). These cover the previews of
    the moved views, such as Up next and About.
  - A small Swift script in `work/` compares each pair pixel for pixel. Shots with playing bars or spinners
    differ between two runs of the same build (repo note), so I compare those by eye and say which.
- **No performance change**, so no `sample` numbers.
- **After a merge of main** (the user's rule, to keep the iOS slot free): the unit tests, plus only the UI tests of
  the files that conflicted. The whole UI suite runs once per task; CI runs the smoke tests on the PR.

## UI tests that fail on main too

Against the coral service, these fail on main (21b3a167) and on this branch, in the same way:
- `DownloadsUITests.testAlbumFinishesAfterCoralIsClosed`: "no download card on the Lock Screen". It failed before
  this task's changes too (tasks 386 and 390's first build).
- `DownloadsUITests.testAlbumFinishesInTheBackground`: the same message. The server keeps its transcodes, so the album
  finishes before the screen locks. It passed in this task's first full run.
- `StoredLibraryUITests.testTheSavedLibraryComesBackAfterARelaunch`: "Late night isn't listed" (the test library
  has no such playlist).
- The tests that type a username and password (`PageShotsUITests` except `testCopyScreens`, `ShotsUITests`
  `testShotsHomeScrolled`, `testShotsNowPlaying`, `testScreenshotBugs`, `testShotsPullToSearch`): the coral
  service's user has no password.
- `RatingUITests.testLikeDislikeAndClearFromNowPlaying`: the test reads `GET /api/recommendations/ratings`, which
  is no longer in main's `openapi.json` and answers 404 on the coral service.
- `PlaybackUITests.testAutoplay` fails when the autoplay setting kept on the simulator is off: the test does not turn
  it on, and with it off nothing is lined up after the last track, so Next stays put (the app's log shows More like
  this loaded and no track lined up). It passes when it runs alone or after `QueueUITests`, which turns autoplay on.
  The autoplay code is moved unchanged from main.

## Open questions

1. Tests must stay unchanged, so `AppModel` keeps about 18 forwarding properties for the names tests use. The other
   way: point the tests at the parts (`app.reachability.offline`) in one rename-only commit, with no forwarders. I
   plan the forwarders.
2. `Player` and `RemoteControl` are split into extension files. Autoplay and the lock screen as their own objects
   would be a larger change with new wiring. I plan extensions now and leave the objects for a later task.
3. The 9 `weak var app` back-references stay. Giving each type only the part it needs is a separate change.
