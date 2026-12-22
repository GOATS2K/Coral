# 423: Coral.Desktop: quick search with Ctrl+K

## Goal

The desktop half of quick search (task 422 designed it for web and desktop and built web). Ctrl+K on Windows and
Linux, ⌘K on macOS, opens the "Quick search" panel over the page while Coral's window has focus. You type, pick a
result with the keys or the mouse, and the panel closes. Same results, order, keys and picking rules as web
("Quick search" in `docs/design/web/README.md`), with desktop's recent searches in the empty panel. Coral.Web,
Coral.iOS and the server don't change. No new endpoints: `GET /api/search?type=All&limit=24` (`ICoralApi.Search`)
and the sidebar's playlists (`ShellViewModel.Playlists`) are enough.

## Design (for approval)

Built on this branch with the real styles (`Views/QuickSearchView.axaml`, `ViewModels/QuickSearch.cs`) and drawn by
a headless view test with real music from the coral service (`QuickSearchViewTests`). The design stage fills the
panel from real search answers; the keys, the debounce and picking come after approval.

- **Panel:** a dialog in the modal layer (`ShellViewModel.Modal`), so it gets the scrim, Esc, a click on the scrim
  and the Tab cycle the other dialogs have. 640 wide (at most the window less 64), 120 from the window top, centred.
  Desktop's menu surface (`MenuBg`, the `MenuEdge` .5 edge), r16, the dialog shadow.
- **Field row:** 56 tall, padding 0 16, gap 12: the 22px magnifier (Secondary), a bare TextBox 22/28, placeholder
  "Search", the 22px spinner at the right end while loading.
- **List:** under a hairline, padding 0 8 8, at most 560 tall and never past the window (24 below), then it scrolls.
  Groups Top result (1), Tracks (4), Albums (3), Artists (3), Playlists (3), each under a 13/18 600 Secondary header
  (padding 12 12 4). The top result is left out of its own group.
- **Rows:** 52 tall, padding 0 12, gap 16, r8, as the Recent searches rows: a 40px cover at r4 with the art edge, a
  round Tile person tile for artists, the 40px mosaic for playlists. Title 15/20, second line 13/18 Secondary.
- **Selected row:** the menu highlight (`Pill`) and "Play" (track) or "Open" at the right end, 13/18 Secondary.
- **Show all results:** after a hairline (margin 8 12), a 40px Tile tile with a 20px magnifier.
- **Just opened:** "Recent searches" (a group header) and the saved rows, ten at most. With none, the field row alone.
- **No results / error:** centred, padding 32 24, gap 8: "No results for “term”" 17/22 600 and the hint 15/22
  Secondary; or the server's message (or "Couldn’t reach the server.") and the glass "Try again" pill.
- **Offline:** rows with nothing downloaded are greyed at .4 with `c:Offline.Target`, as on the Search page.
- **Sidebar hint:** "Ctrl K" (macOS "⌘K") at the right end of the sidebar's Search field, 13/18 Secondary, hidden
  while the field has focus or text. The rail shows none.

**Shots on the task** (real music, dark and light, 1440×900 unless named):
- Just opened with recent searches, results (top result selected), an album selected ("Open"), no results,
  loading (older rows and the spinner), error, long names (the list scrolled).
- Desktop states the rules don't have: offline (one album downloaded, the rest greyed), the smallest window
  (768×640, with the icon rail), macOS chrome (traffic lights, "⌘K" hint) and Windows chrome (caption buttons,
  "Ctrl K" hint).
- Sidebar hint, before (main) and after.

## Behaviour (after approval)

- **Keys** (`ShellViewModel.HandleKey`): Ctrl+K, and ⌘K (`KeyModifiers.Meta`) on macOS, with no other modifier,
  opens the panel. Today HandleKey ignores keys with modifiers; this one case comes first. MainWindow's tunnel
  handler already runs ahead of the focused control, so it works from a text box (the sidebar field, the Search
  page). The same keys close it. It only runs in the main window: the mini player is another window and its keys
  never reach it, and the shortcut is not system-wide. It does nothing while signed out (the sign-in page), while
  first-run setup shows (`Setup` is set: after step 1 the shell is already signed in under "Add your music"), while
  another dialog is up (`Modal` is set) or while a menu is open (`MenuHost`). The window's minimum width is 768, so
  the web's "below 768" rule never applies.
- **Space:** `HandleKey` already leaves Space to a focused text box, so it types a space and the music goes on.
- **Open:** MainWindow remembers the focused element, `Modal = new QuickSearchViewModel(shell)`, and the modal
  layer focuses the field. The text starts empty each time. `SearchText` and the Search page don't change.
- **Search:** each change of text cancels the last search and starts a new one 150 ms later
  (`Api.Search(q, SearchType.All, 24, ct)`). An answer is shown only when its text is still the field's text, so a
  late answer for older text never replaces newer rows. The older rows stay until the new answer comes. The spinner
  shows after 300 ms with no answer. Playlists: `shell.Playlists` whose name contains the text
  (case-insensitive), at most 3. The state is owned by the UI thread (no locks): a version number checked on read.
- **Keyboard:** the field keeps focus. Up and Down move the selection, stop at the ends and bring the row into view.
  Enter picks (the modal layer's Enter case). Esc closes. Tab: the field, and Try again when the error shows.
- **Enter waits** for the answer to the current text, then picks the first row. Typing, moving the selection or
  closing cancels it. No results or an error: nothing. An Enter while an input method is composing is not a pick
  (Avalonia's TextInputMethod preedit: ignored while there is preedit text).
- **Mouse:** moving over a row selects it, a click picks it, the scrim closes.
- **Pick:** the same as the Search page's Top result and track rows:
  - A track plays alone with the search as its context (`PlaybackContextKind.Search`, the query); the page stays.
    Offline with the track not downloaded: no play, the toast other pages show (`DownloadMarks.Blocked`). When this
    computer can't play audio, `Shell.Play` does what the track rows do (the banner, or Play on).
  - An album, artist or playlist opens its page (greyed ones too, as elsewhere).
  - "Show all results" opens the Search page with the text (`SearchText = q`).
  - A recent search row does what it does on the Search page.
  - The panel closes. Tracks, albums and artists are added to recent searches (`RecentSearches.Add`). Playlists and
    "Show all results" are not, since recent searches have no playlist kind (iOS's list has none either).
- **Close:** `Modal = null`; focus goes back to the remembered element when it is still in the window, else to the
  window. The page, its scroll and the music stay.
- **Screen readers:** the panel is named "Quick search", the field "Search", the list "Results"; rows carry their
  title and kind as `AutomationProperties.Name`.

## Copy

New lines on desktop (— → after); every line is web's, from the README's "Quick search":
- — → "Search" (placeholder), "Quick search" (panel name), "Results" (list name), "Searching" (spinner name)
- — → "Top result", "Tracks", "Albums", "Artists", "Playlists", "Recent searches" (group headers)
- — → "Track · <artist>", "Album · <artist>", "Artist", "<artist> · <album>", "<artist> · <year>", "N tracks"
- — → "Play", "Open"
- — → "Show all results"
- — → "No results for “term”", "Check the spelling, or try an artist, album or track name."
- — → "Couldn’t reach the server.", "Try again"
- — → "Ctrl K" / "⌘K" (sidebar hint)

## Files

- `src/clients/Coral.Desktop/ViewModels/QuickSearch.cs` (new): `QuickSearchViewModel`, `QuickGroup`, `QuickRow`;
  the rows from an answer, selection, then the search, the waiting Enter and picking.
- `src/clients/Coral.Desktop/Views/QuickSearchView.axaml(.cs)` (new): the panel; Up/Down, the mouse, scroll into view.
- `src/clients/Coral.Desktop/Views/ModalLayer.axaml(.cs)`: the panel's template and margin, its Enter case.
- `src/clients/Coral.Desktop/ViewModels/Keys.cs`: Ctrl+K / ⌘K.
- `src/clients/Coral.Desktop/Views/MainWindow.axaml(.cs)`: the sidebar hint; remember and give back focus.
- `src/clients/Coral.Desktop/ViewModels/Menus.cs`: CloseModal (Esc, the scrim) also drops quick search's search and
  waiting Enter. `Views/MenuHost.cs`: `IsOpen`. The Search page (`Pages.cs`) is unchanged: the panel picks the same
  way as its Top result and Recent searches, and refreshes an open Search page's recent list.
- `tests/clients/Coral.Desktop.Tests/QuickSearchTests.cs` (new, fake API) and `QuickSearchViewTests.cs` (new,
  real server renders).

## Tests

`QuickSearchTests` (headless, `ViewShell.Create()` with the fake API):
1. Keys: Ctrl+K (⌘K with `Chrome.ForceMac`) opens from a page and from the focused sidebar field; Ctrl+K and Esc
   close. Not over a dialog, not signed out, not while setup shows (`Setup` set on a signed-in shell). Space in the field types a space and the player stays paused/playing.
2. Picking each kind with the keys: a track plays alone with the search context and the page stays; an album, an
   artist and a playlist open their pages; Show all results opens Search with the text.
3. A late answer: the first text's answer is held until the second's has shown; the rows stay the second's.
4. Enter before the answer waits and picks the new first row; typing again cancels it.
5. Recent searches: a picked track, album and artist head the list; the empty panel shows them and picks them.
6. Offline: a track with nothing downloaded is greyed, and picking it shows the not-downloaded toast and plays
   nothing. With no audio engine, picking a track does what a track row does.
7. Focus goes back to the sidebar field and to a row button after close.
8. No results and error states; the mouse selects and picks.

`QuickSearchViewTests` (real coral server, `CORAL_VIEW_OUT`): every state above in dark and light, 1440×900 and
768×640, and the macOS and Windows chrome.

Run: `dotnet test tests/clients/Coral.Desktop.Tests --filter QuickSearch` (and the whole project once). The view test
needs a server as new as the branch: `KIRUNA_SERVICE_CORAL_URL=<.kiruna/scratch-api.sh URL>` when the coral service
runs an older image.

## Open questions

- Assumed: picking a playlist or "Show all results" is not added to recent searches (recent searches only hold
  artists, albums and tracks, on desktop and iOS).
- Assumed: "Downloaded only" (the Search page's filter) doesn't filter the panel; web has no such filter.
- Assumed: the empty panel's recent rows sit under a "Recent searches" header, as the other groups.
