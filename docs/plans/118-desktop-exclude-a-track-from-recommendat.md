# 118: Desktop: exclude a track from recommendations

## Goal

Coral.Desktop gets the feature #107 added to the server and Coral.Web: hide a track from recommendations from its
track menu, undo it from a toast, and manage the hidden tracks in Settings. Same API, same copy as the web.

The server already filters every track recommendation (More like this, autoplay, playlist suggestions, track radio),
so the desktop only calls the endpoints and updates what is already on screen.

## API (already on the server)

- `GET api/recommendations/excluded-tracks`: `ExcludedTrackDto[]` (`track`, `artworks`, `excludedAt`), newest first.
- `PUT api/recommendations/excluded-tracks/{trackId}`: hide. 404 ApiError on an unknown track.
- `DELETE api/recommendations/excluded-tracks/{trackId}`: recommend again. 404 ApiError when it isn't hidden.

## Boards (Round W23, drawn first, draft for approval)

In `docs/design/web/boards/`, each with a Light variant, 1520×980 (the size of the Ava boards they copy).
Listed in `docs/design/web/README.md` as Round W23.
- `AvaTrackMenuDontRecommend`: `AvaTrackMenu` (macOS, right-click at the pointer) with the W22 last group,
  "Don’t recommend this track" (circle-slash glyph). The menu is 272px, as W22.
- `AvaTrackMenuRecommendAgain`: the same on a hidden track, "Recommend this track again" (sparkle glyph).
- `AvaDontRecommendToast`: W22's toast in the macOS window: cover, "Hidden from recommendations", Undo.
- `AvaSettingsHiddenRow`: `AvaSettings` (Windows) with the "Hidden from recommendations" row and count under Sessions.
- `AvaHiddenTracks` / `AvaHiddenTracksEmpty`: the W22 Settings page and its empty state in the Windows window.
- `AvaHiddenTracksFailed`: the same page when the list fails to load, with the web's "Couldn’t load your hidden
  tracks." (W22 has no board for it; drawn from `AvaHiddenTracksEmpty`).
- `AvaTrackMenuDontRecommendOffline`: the menu offline, its last item greyed to .4.
- `AvaDontRecommendOfflineToast`: the cloud-slash toast after that click (the W8 two-line toast, no button).
  The Settings row and pills offline are greyed the same way, with the same toast (noted in W23).

The boards are the web W22 boards in the desktop frame, so nothing new is invented. The track rows on the boards
have no ··· (rule "Track rows lose the ··· button"); the old `AvaTrackMenu` still shows one.

## Behaviour

- **Hidden set:** the shell keeps the ids of the user's hidden tracks. It loads them after sign-in, next to the
  sidebar (`LoadSidebar`), from the GET endpoint. A failure is logged and leaves the set empty (as the web).
- **Track menu (`TrackMenu`):** after the Go to group, a separator, then one item:
  - not hidden: "Don’t recommend this track" (new `Icons.NoRecommend`, the web's circle-slash);
  - hidden: "Recommend this track again" (`Icons.Sparkle`).
  It comes before the "Remove from playlist" / "Remove from queue" group. It shows wherever `TrackMenu` is used:
  album, playlist, search, favourites, recently played, Queue, Up next and More like this rows. The player bar ···
  (W12) does not get it, as on the web (`playerMenu` in `src/lib/menus.tsx` has no such item).
- **Hide:** `PUT`, then add the id to the set, then:
  - `Player.DropRecommendation(trackId)`: removes the track from `Recommendations` (Now playing's More like this),
    removes its autoplay (`Auto`) items after the playing one, and lines up the next autoplay item again. The playing
    track itself keeps playing. The autoplay items go through `Player.Remove(ids)`, so when this computer controls
    another device it sends the hub `Remove` command for those item ids (as `Remove` already does): the other device doesn't know about the hide, so its queue must be told.
    This is the default for both players: #119 owns iOS and should match it (the user asked for the iOS and
    desktop players to behave the same, #98).
  - the playlist page's More like this (W20) drops the row too, if it shows.
  - toast: the track's cover, "Hidden from recommendations", Undo (= recommend again, no second toast).
- **Recommend again (menu or Settings):** `DELETE`, remove the id from the set, toast "Recommended again" with Undo
  (= hide again). The track is not put back into lists on screen; it comes back with the next refresh or reseed.
- **Offline (the shared rule, owned here; #119 has to adopt it):** as the README's shared offline rulings and Download / New
  playlist on desktop (`ShowOfflineDownload`, `ShowOfflineNewPlaylist`). The menu item, the Settings row and the
  "Recommend again" pills are greyed to .4. A click calls nothing and shows the W4 toast with the cloud-slash:
  "You’re offline" / "You can change recommendations when you’re back online." #119 must change its offline default
  (nothing greyed, "You’re offline" alone) to this rule, so both players behave the same (#98). The detail line is
  new copy, so it is an open question below. Boards `AvaTrackMenuDontRecommendOffline`,
  `AvaDontRecommendOfflineToast`.
- **Failures:** through `Shell.Guarded`, as the other menu actions: logged, or the W7 offline state when the server
  is unreachable. Nothing changes locally and no toast shows. A 404 on recommend again (already not hidden) just
  removes the id locally.
- **Settings:** a row "Hidden from recommendations" (circle-slash, count, chevron) under Sessions in the account
  card. The count is the set's size; it shows no count when 0. It opens the new page.
- **Hidden from recommendations page:** h1, then "Coral leaves these tracks out of More like this, radio and playlist
  suggestions.", then a card of 64px rows: 40px cover, title, "Artist · Album", a glass "Recommend again" pill.
  The row leaves the list at once and the toast shows; Undo on that toast reloads the page. Empty: the h1, then
  "To hide a track, open its menu and choose “Don’t recommend this track”." A failed load: the h1, then
  "Couldn’t load your hidden tracks." (the web's text, 13/18 secondary, `role="alert"`; board `AvaHiddenTracksFailed`).

## Files

- `src/clients/Coral.Desktop/Api/Models.g.cs`: `ExcludedTrackDto`. The generator (`Api/generate-models.py`)
  needs Python, which this box doesn't have; if it still doesn't, I add the record by hand in the generator's exact
  format, so a later run gives the same file.
- `src/clients/Coral.Desktop/Api/CoralApi.cs`: `ExcludedTracks()`, `ExcludeTrack(id)`, `IncludeTrack(id)` on
  `ICoralApi` and `CoralApi`.
- `src/clients/Coral.Desktop/ViewModels/Recommendations.cs` (new, `partial ShellViewModel`): the hidden set,
  `LoadExcludedTracks`, `IsExcluded`, `HideFromRecommendations`, `RecommendAgain`, the toasts.
- `src/clients/Coral.Desktop/ViewModels/Menus.cs`: the last group in `TrackMenu`. `MenuEntry` gets a `Greyed` flag (.4 in
  `Views/MenuHost.cs`). `ViewModels/Downloading.cs`: `ShowOfflineRecommendations()` next to `ShowOfflineDownload`.
- `src/clients/Coral.Desktop/ViewModels/ShellViewModel.cs`: load the set after sign-in; clear it on sign-out.
- `src/clients/Coral.Desktop/Playback/Player.cs`: `DropRecommendation(Guid trackId)`.
- `src/clients/Coral.Desktop/ViewModels/LibraryPages.cs`: playlist page More like this drops a hidden track.
- `src/clients/Coral.Desktop/ViewModels/Settings.cs`: the row's count and `OpenHiddenTracksCommand`; new
  `HiddenTracksPageViewModel` and its row.
- `src/clients/Coral.Desktop/Views/SettingsView.axaml`: the row. `Views/HiddenTracksView.axaml(.cs)` (new), and its
  DataTemplate in `Views/MainWindow.axaml`. Reuses the Sessions page's card, rows and small glass pill styles.
- `src/clients/Coral.Desktop/Theme/Icons.cs`: `NoRecommend` (circle r8 + the 6.4→17.6 slash, from the board).
- `tests/clients/Coral.Desktop.Tests/HiddenTracksTests.cs` and `HiddenTracksViewTests.cs` (new).
- Docs: boards and README Round W23 (this commit).

## Tests (tests/clients, NSubstitute `ICoralApi` from `Fakes.cs`)

- Menu: a track not hidden ends with "Don’t recommend this track"; a hidden one with "Recommend this track again";
  in a playlist and in the queue, the item comes before the Remove group.
- Hide calls `ExcludeTrack`, marks the id, shows "Hidden from recommendations" with Undo; Undo calls `IncludeTrack`.
- Hide drops the track from `Player.Recommendations` and its unplayed autoplay items from the queue; the playing
  track and the user's own queued copies of it stay.
- With `Player.Remote` set (controlling another device), hide sends one hub `Remove` with the ids of the unplayed
  autoplay items of that track.
- Offline: the item, the Settings row and the pills are greyed; a click shows "You’re offline" / "You can change
  recommendations when you’re back online." and calls no endpoint.
- Recommend again calls `IncludeTrack` and shows "Recommended again"; Undo calls `ExcludeTrack`.
- A failed call (`CoralApiException`) leaves the set, the lists and the queue as they were, and shows no toast.
- Settings: the count follows the set, empty shows none; the page lists the GET result in order, Recommend again
  removes the row; the empty and failed states show their text.
- Headless view test (as `PlaylistMoreLikeThisViewTests`): the Settings row and the page render with their texts;
  `CORAL_VIEW_OUT=<dir>` saves PNGs to compare with the boards.
- Run `dotnet test tests/clients/Coral.Desktop.Tests`. No server needed.

## Open questions

- **Queue rows:** the desktop uses one track menu for every row, so Queue and Up next rows get the item too (useful
  for an autoplay track you don't want). The web's queue menu doesn't have it. I keep it unless you say otherwise.
- **Offline detail line (default: keep it):** "You can change recommendations when you’re back online." is new
  copy; the web has no offline state for this. It follows the desktop's existing offline toasts ("You can download
  music when you’re back online."). The other choice is "You’re offline" alone, with no second line. Either way
  the item stays greyed, and iOS #119 uses the same text.
- **#119:** it has to adopt this offline rule (greyed, the same toast) in place of its option A.
- Approval of the W23 boards.
