# 412: Coral.Desktop recent searches

## Goal

When the search field is empty, the Desktop Search page shows recent searches, as iOS does (`RecentSearches` in
`src/clients/Coral.iOS/Coral/UI/SearchView.swift`). A recent search is something the user opened from the results:
an artist, an album or a track. The typed text is never kept. The list is newest first, ten at most, and kept on this
computer per server and user.

Desktop only. The server, Coral.Web and Coral.iOS don't change. The server already has everything needed.

## Behaviour

- **Adding.** These add an item, or move it to the top when it is already in the list:
  - opening an artist (Top result or an Artists card) or an album (Top result or an album card, also its hover Play);
  - playing a track from the Tracks rows.
  - A Top result that is a track opens its album, so it adds the album.
  - Menus (Go to album, Add to queue...) add nothing.
- **Limit.** Ten items. The 11th drops the oldest.
- **Using.** Clicking a recent artist or album opens its page. Clicking a recent track plays it alone, with the
  Search context. Opening a recent item also moves it to the top ("opening it again"). Each row has the item's own right-click menu (track, album or artist menu), as rows do elsewhere.
- **Removing.** × on a row removes it. "Clear" removes all, with no confirm (as iOS).
- **Kept.** In `prefs.json` (`PreferencesStore`), keyed per server and user by the same hash the API cache uses
  (`Hash($"{server}\n{username}")`). It shows after a restart. Another user, or the same user on another server,
  gets their own list. Sign out leaves the list on disk for that user's next sign-in.
- **Missing items.** A row keeps its title and second line, so the page draws without the server. A track keeps its
  `SimpleTrackDto`, so it plays and greys offline without a call. An album keeps its `SimpleAlbumDto`, so its
  menu has its artists (Go to artist), as the album's menu elsewhere. An album or artist that is gone opens its page,
  which shows the usual page error. A track that is gone gets the player's "Can’t play this track · skipping".
  Covers that fail show the cover tile.
- **Offline.** Rows with nothing downloaded are greyed (.4) through `c:Offline.Target`, as on other pages. Clicking
  one gives the usual offline toast.
- **Reaching the page.** Today the Search page opens only once text is typed. Clicking the empty sidebar field, or
  pressing Down in it, now opens the Search page too, so the list shows. Tab only focuses the field. Clearing the field on the Search page (× or deleting the text)
  shows the list again.

## Design (approved rules go into `docs/design/web/README.md`, "Search")

- The empty field hides the pills and the Downloaded only toggle.
- "Recent searches" h2, 8 below the top bar, with "Clear" (See all style) on its baseline at the right. 16 below.
- Rows: 52 tall, padding 0 12, r8, −12 side margins, as track rows with art. 40px art: the album cover at r4 with the
  art inner edge, a round 40px Tile-fill person tile with a 22px secondary glyph for artists. Title 15, second line
  13 secondary: "Artist", "Album · <artist line>", "Track · <artist line>".
- Hover: the Row hover fill and a 32px round × at the right end (16px glyph, secondary; Pill fill and text colour on
  its own hover). The × also shows on the keyboard-focused row.
- No recent searches: centred, 96 down, like No results: "Your search history is empty" 22/700, alone.
- **Keyboard:** Down in the empty search field moves to the first row. Up and Down move between rows; Up on the first
  row goes back to the field. Enter opens or plays. Delete removes the focused row and focus moves to the next row
  (or the previous one, or the field when the list is empty). The × is not a tab stop. Tab reaches Clear and the
  rows. The Menu key or Shift+F10 opens the item's menu. Each row's accessible name is its title; × reads
  "Remove <title>"; Clear reads "Clear recent searches".

### Copy (before → after)

- — → "Recent searches" (section header)
- — → "Clear" (button; accessible name "Clear recent searches")
- — → "Remove" (× tooltip; accessible name "Remove <title>")
- — → "Artist" / "Album · <artist>" / "Track · <artist>" (second lines)
- — → "Your search history is empty" (empty title)
- — → "Remove: Delete. Actions: Shift+F10" (row accessible description)

## Files

- `src/clients/Coral.Desktop/ViewModels/Pages.cs`: `RecentSearch` record, `RecentSearchRowViewModel`, and on
  `SearchPageViewModel` the `Recent` list, `ShowPills`/`ShowRecent`/`ShowNoRecent`, `ClearRecent`, and recording on
  open/play (done in the design step: the record, row view model, list and visibility; the rest after approval).
- `src/clients/Coral.Desktop/ViewModels/RecentSearches.cs` (new): the list logic (add/move to top, limit 10, remove,
  clear), loaded and saved through the shell's preferences under the server+user key. One owner on the UI thread, no
  locks.
- `src/clients/Coral.Desktop/Services/PreferencesStore.cs`: `RecentSearchKind`, the `RecentSearch` record (moved here
  from Pages.cs, since prefs.json stores it) and `Preferences.RecentSearches`
  (`IReadOnlyDictionary<string, IReadOnlyList<RecentSearch>>?`).
- `src/clients/Coral.Desktop/ViewModels/Rows.cs`, `Views/CardTile.axaml.cs`: `CardViewModel.Opened`, run when a card
  opens or its hover Play plays, so album cards in search add to the list.
- `src/clients/Coral.Desktop/ViewModels/ShellViewModel.cs`: the server+user key on sign-in, cleared on sign out;
  open the Search page on a click or Down in the empty field.
- `src/clients/Coral.Desktop/Views/SearchView.axaml` (+ `.axaml.cs` for Delete/Up/Down), `Views/Styles.axaml`
  (the × style), `Views/MainWindow.axaml(.cs)` (field focus and Down).
- `docs/design/web/README.md`: the approved rules under "Search".

## Tests (`tests/clients/Coral.Desktop.Tests`)

- `RecentSearchesTests` (fake API, temp prefs folder): adding; opening again moves to the top; the limit of ten;
  removing one; clearing; a restart (a new shell on the same prefs folder shows the list); another user and another
  server see an empty list; a missing item (album 404) still draws the page and opens the page error; a recent track
  plays from its stored DTO; menu actions add nothing.
- View test: rows render, × shows on hover, Delete removes the focused row, offline greys rows with nothing
  downloaded.
- `RecentSearchesViewTests` (real `coral` server, opt-in): the design renders, dark and light. Screenshots go on the
  task.

## Open questions

- Opening on focus would make Tab through the sidebar jump to Search. Assumed: a click or Down opens it, Tab doesn't.
- Should a recent item that turns out to be gone (404) remove itself? Assumed no: the row stays until removed, as iOS.
