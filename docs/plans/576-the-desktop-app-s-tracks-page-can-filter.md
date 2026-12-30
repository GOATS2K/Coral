# Desktop: the Tracks page filters by key and BPM, and starts from a track

## In the app now

Opened Tracks in the desktop app (headless window, the branch's API on the real test library, 300 tracks). It has "Find in tracks", Play and Shuffle, and the sort button in the top bar with Title, Artist, Album and Recently modified. There is no way to filter by key or BPM. The rows show key and BPM only when Settings turns them on.

Did the same job in the web app: Start from a track, found "hybrid minds", picked one, and got the card and the tracks that mix. At 768 wide the web page pushes Play, Shuffle and the Key panel off the right edge. Desktop does not copy that.

The `coral` service runs a build from before PR 536 and has no filters, so the screens use `.kiruna/scratch-api.sh`.

## Goal

A DJ picks one tune and sees what mixes with it, by key and tempo, the most alike first. The same as on the web (PR 536), with the same copy and rules (`docs/design/web/README.md`: Tracks, Sort menus, Key and BPM columns).

## What changes

Done with this plan (the UI, for the designs):

- The chips Start from a track, Key, BPM and Sort by, with their panels.
- The card "Mixes with", with its key and BPM chips.
- The sort chip replaces the top bar's button on this page only. BPM and Key are new sorts. Most alike is first with a track, and that sort is not remembered.
- When Find, the chips, Play and Shuffle don't fit on one line, the chips get their own line.
- The rows can show key and BPM for this page alone (`TrackColumns.Mixing`). A filter turns them on. A sort does not yet: see step 3. Settings stays as it is.
- Until the build below, the filters stay hidden: `Shell.FiltersTracks` is never set.

To build after approval:

1. **API client:** `TrackPage`, `TrackIds` and `Shuffle` take the `TrackMix` and add `keys` (repeated), `bpmFrom`, `bpmTo` and `seed`. Numbers are written with a point in every language.
2. **The list:** `Load` keeps the filter it loaded with, beside its sort and Find. `LoadPage`, `PickedTracks`, `PlayFrom` and `ShufflePlay` send that one, so they give the tracks the list shows. A changed filter loads again and clears the pick. The three new sorts go to the server.
3. **A picked sort shows at once:** without a track, picking a sort only raises `SortChoices` and `CurrentSort` (`PageViewModel.OnSortChanged`). The chip keeps its old name and the columns stay off. The Tracks page will also raise `SortChip` and set `TrackInfo.Mixing` then, and when the server's answer in step 5 changes the sort.
4. **The count line** counts the matches while a filter is on, and goes back to the library's count without one.
5. **Older servers:** once per sign-in, ask for one track sorted by BPM. A 400 means no filters and no BPM or Key sort. A remembered BPM or Key sort waits for the answer, as Recently modified does. Any other error asks again on the next visit.
6. **Offline:** the filters are hidden and the downloaded tracks show unfiltered. Back online the filter is on again and the list loads.
7. **Start from a track:** the panel opens with an empty field, the cursor in it, and the playing track. Typing asks the server after 200 ms, for up to 30 tracks. An answer for older text is dropped.
8. **BPM fields:** From and To are filled from the filter each time the panel opens, so an old range never shows after "Show all tracks". Filling them does not change the filter. A range counts 400 ms after typing stops. Text that is no number counts as empty.
9. **The filter stays** when the user leaves Tracks and comes back, as on the web, until the app closes or the server changes. It moves from the page to the shell.
10. **Design rules:** one line in `docs/design/web/README.md` for the chips' own line on desktop.

## Copy

All lines are the web's.

| Where | Before | After |
| --- | --- | --- |
| Chips | — | Start from a track |
| | — | Key / 8A / 8A and keys that mix |
| | — | BPM / 172 to 176 BPM / From 172 BPM / To 176 BPM |
| | Sort (top bar tooltip) | Sort by: Title |
| Sort menu | — | Most alike, BPM, Key |
| Start panel | — | Find a track |
| | — | Playing now |
| | — | No tracks found. |
| Key panel | — | Minor, Major, Any key |
| | — | Include keys that mix |
| BPM panel | — | From, To, Any BPM |
| Card | — | Mixes with |
| | — | Key, BPM, Any, ±2%, ±4%, ±6%, 165 to 179 |
| Card, tooltips | — | Show all tracks |
| | — | One step down, Same key, One step up, Two steps up, Relative major, Relative minor |
| Card, screen readers | — | Tracks that mix with Blue Shadow |
| List | — | No tracks match. |

## Files

In `src/clients/Coral.Desktop`:

- `ViewModels/MixFilter.cs` (new): the filter, its chips, panels and card.
- `ViewModels/LibraryPages.cs`: `TracksPageViewModel`.
- `ViewModels/TrackAnalysis.cs`: the key wheel and names, `TrackColumns.Mixing`.
- `ViewModels/ShellViewModel.cs`, `ViewModels/PageViewModel.cs`: what the server can do, the sort can be the page's own.
- `Views/TracksView.axaml` and `.cs`, `Views/Controls/ToolsRow.cs` (new), `Views/MainWindow.axaml.cs`, `Views/Styles.axaml`.
- `Views/TrackCells.axaml`, `TrackCoverRow.axaml`, `TrackNumberRow.axaml`, `AlbumView.axaml`: read `KeyShown` and `BpmShown`.
- `Api/CoralApi.cs`: the filter in the three calls.

In `tests/clients/Coral.Desktop.Tests`: `TracksPageTests.cs`, and `Fakes.cs` for the new parameter.

## Tests

- One new test in `TracksPageTests`: start from a track, change a key, then back to all tracks. It checks the requests, the count line and the sort. In the same test, a row click and Shuffle send the filter.
- The tests of the changed code and of what uses it: `TracksPageTests`, `StateTests`, `LibraryPageTests`, `DownloadTests`, `TrackAnalysis*`, `PickRowsViewTests`, `TrackNumberViewTests`, `MenuTests`, `TopBarViewTests`, `ButtonNameTests`, `CopyViewTests`. CI runs the whole suite.
- By hand on the scratch API: each filter, each sort (the chip's name and the columns change with it), a BPM range, then a track, then "Show all tracks" (the BPM panel is empty), a pick over rows not loaded, 768×640, and Key notation in Traditional. On the `coral` service, while it is older: no filters, and no BPM or Key sort. The tests use a fake player, so no sound plays.

## Open questions

None that stop the work. Assumed:

- Quick search opened over a filtered Tracks page shows key and BPM on its rows too. It shares the columns.
- Key and BPM show in the sort menu also without a filter, as on the web.

## Size

About 650 lines of app code: 516 are here with the designs, about 130 to come. 185 are the page's XAML.

## Next tasks

- Web: at 768 to about 1100 wide, the Tracks page's tools run off the right edge.
