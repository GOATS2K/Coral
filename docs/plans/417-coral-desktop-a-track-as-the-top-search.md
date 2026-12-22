# 417: Coral.Desktop: a track as the top search result plays

## Goal

When the Top result in Search is a track, Desktop plays it, as iOS does (`open(_ top:)` in
`src/clients/Coral.iOS/Coral/UI/SearchView.swift`). Today `OpenTop` in `SearchPageViewModel`
(`src/clients/Coral.Desktop/ViewModels/Pages.cs`) opens the track's album and adds the album to recent searches.

Desktop only. Coral.Web, Coral.iOS and the server don't change. In the design rules (`docs/design/web/README.md`,
"Recent searches") one line changes, as the user asked. Task 416 (Web) adds the general line under "Search".

## Behaviour

- **Track.** A click on a track Top result plays that track alone:
  `Shell.Play([t.Simple()], 0, new PlaybackContext(PlaybackContextKind.Search, Guid.Empty, Query))`, the same
  context the Tracks rows use. The page stays on Search.
- **Recent searches.** The track is added as a played track: `Remember(RecentSearches.Track(t.Simple()))`, the same
  entry a Tracks row adds. The album is no longer added.
- **Offline.** When the track isn't downloaded (`Shell.Downloads.Missing(new TrackTarget(...))`), it doesn't play,
  isn't added to recent searches, and `DownloadMarks.Blocked` shows the same toast as a greyed track row
  (`TrackRowViewModel.Play`). Note: offline, a Top result with nothing downloaded is already left out by `Shows(...)`
  when Downloaded only is on; with it off it shows, so the check is needed.
- **Can't play audio here.** Same as the track rows: it calls `Shell.Play`, and the player's `Blocked` shows the
  banner and keeps the request for Play on. It is still added to recent searches, as a row is.
- **Artist and album.** Unchanged: they open their page and are added.
- **Accessibility.** The Top result button gets `AutomationProperties.Name="{Binding TopName}"`, with
  `TopName => $"Top result: {TopTitle}, {TopKind}"`. So a track reads "Top result: <title>, Track", and an artist or
  album reads "Top result: <name>, Artist" / "Album", as on iOS (which uses one label for every kind).
- **Look.** The card doesn't change. Only a binding is added to the button.

## Copy

- Design rule line: see above.
- Top result accessibility name: — → "Top result: <title>, Track" (and ", Artist", ", Album").

No visible copy changes.

## Design rule

- "Recent searches", What adds: "A track Top result opens its album, so the album is added." → "Playing a track Top result adds the track."

## Files

- `docs/design/web/README.md`: the one line above.

- `src/clients/Coral.Desktop/ViewModels/Pages.cs`: `OpenTop` track branch; new `TopName` (raised in `OnTopChanged`);
  update the class summary and the comment on the track branch.
- `src/clients/Coral.Desktop/Views/SearchView.axaml`: `AutomationProperties.Name` on the Top result button.
- `tests/clients/Coral.Desktop.Tests/RecentSearchesTests.cs`: replace `TopResultTrackAddsItsAlbum`.
- `tests/clients/Coral.Desktop.Tests/` new `TopResultTests.cs` (or in `RecentSearchesTests.cs`, reusing its helpers):
  the cases below, and a render of the card.

## Tests

Headless view-model tests from `ViewShell.Create()` with `Make.Api()` and a stubbed `Search`:

1. **Track plays.** `OpenTopCommand` on a track Top result: `Player.Current` is that track, the queue holds only it,
   the context is Search with the query, and `CurrentPage` is still the Search page.
2. **Recent entry.** After (1), recent searches holds one Track item with the track's id and `Track` set.
3. **Album opens.** An album Top result: `CurrentPage` is `AlbumPageViewModel` for that id; recent holds the album.
4. **Artist opens.** An artist Top result: `CurrentPage` is `ArtistPageViewModel`; recent holds the artist.
5. **Offline, not downloaded.** With a `DownloadStore` and `Offline = true`: nothing plays, the toast shows the
   track's title (as in `OfflineATrackWithNothingDownloadedSaysSo`), recent searches stays empty, page stays Search.
6. **Can't play audio.** `Player.CanPlayHere = false`: nothing plays here, `Player.Attempted` holds the track, as a
   Tracks row does.
7. **Label.** The Top result button's `AutomationProperties.Name` is "Top result: Song, Track".

Screenshot: a view test renders the Search page with a track Top result (fake API) and saves
`CaptureRenderedFrame()` to `CORAL_VIEW_OUT`. Run it on main in a worktree (before) and on the branch (after), and
compare the PNGs pixel by pixel; they should be the same. Shots go on the task, not in the repo.

Run: `dotnet test tests/clients/Coral.Desktop.Tests`.

## Open questions

- None that block. Assumed: the label applies to every kind ("Top result: X, Artist"), as iOS does. The context name
  is the query, as the Tracks rows use (a recent track uses its title; that stays as it is).
