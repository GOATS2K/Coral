# 471: Search now shows every match: scroll on through tracks, albums and artists

## In the app now

A scratch server of this branch, with the test library's 300 tracks copied to 27,000 (3,060 albums, 21,690 artists).
Search text: "a". It matches 8,910 tracks, 2,160 albums and 8,010 artists.

**Web (1280x800)**
- All: Top result, 4 tracks with "See all", a row of albums and a row of artists. Albums and Artists have no "See all".
- Tracks: the list ends after 100 rows. Nothing says that 8,810 more match. Albums and Artists ask for 100 too.
- I scrolled down in Artists, opened a card and went Back: the page was at the top again.

**Desktop (the real window, headless, on the same server)**
- Tracks, Albums and Artists each show 24. The pills only filter the one answer for All.
- All has no Artists row, though the design rules name one.
- I scrolled down in Albums, opened an album and went Back: the page was at the top. The pill was still Albums, and the
  search field was empty while its results were on the page.

**Server**
- Paging works for each type: `type=Tracks|Albums|Artists` with `offset` and `limit` (at most 200) gives that list and
  its total. With `type=All`, a page after the first has tracks only. So the apps page with the filter's own type.
- For "a", a page took 0.17 to 0.27 s at any offset (debug build). The first search after the start took 0.72 s.

## Goal

- Tracks, Albums and Artists go on as you scroll, to the last match, 200 at a time. Never all at once.
- The number of matches shows under a filter.
- All stays short. "See all" opens the section's filter.
- New text or another filter starts at the top. An answer for old text never gets into the new list.
- Back returns to the same place in the list.
- Play on a track plays on through the results, past the loaded ones.
- The iPhone app stays as it is.

## What changes

### 1. Server: a fixed order

No new endpoint and no API change, so `VERSION` stays.

`SearchService` orders by `bm25` alone. Tracks with the same score have no fixed order, so a track could show on two
pages or on none. Each ranked query gets the row id as its second key. The artists of the matching tracks can share both,
so they also sort by their place on the track, then by id.

There is no cache of the ranked ids. A page takes about 0.2 s, and a click no longer waits for one. A cache isn't small:
scans, artist merges and removed folders change what matches, so each would have to clear it.

### 2. Web: `pages/Search.tsx`

- All keeps its one request (24) and its query.
- Tracks, Albums and Artists load 200 a page, the next one 800 px before the end (`useMore`, as on the Tracks page).
  Each page is its own query (`lib/searchMatches.ts`), and only the pages on screen are on. So Back draws the cached
  pages at once and loads only what is on screen. After a library change every page is marked old and loads when it
  shows, never all in a row. The key has the text and the filter, so an old answer stays with its old text. The old rows
  are not kept while new text loads (Search does that today too).
- A match that comes twice (the library changed between two pages) shows once.
- The count line (`.count`) under the pills, from the type's total.
- "See all" on Tracks, Albums and Artists under All, shown when the section's total is larger than what it shows. For
  a row of cards that is measured from the row's and a card's width.
- **Place:** Search remembers its scroll position per history entry and sets it again on Back or Forward, also when
  Search opened from Search (the player's title, Quick search): each visit gets its own page. The loaded
  pages are still in the query cache (30 min). New text or another filter goes to the top. On phones and tablets the
  page's search field takes focus with `preventScroll`.
- **Smooth scrolling:** with all 8,910 rows in the page a frame took 100 ms, also with `content-visibility: auto`. So
  only the rows near the screen are in the page, with padding in place of the others (`lib/rowWindow.ts`). The
  browser's own Find sees only those rows.
- **Place, with #464:** the artist page also keeps its place per history entry. #464 isn't merged. The desktop names
  (`KeepsPlace`, `ScrollY`, `ShowPlace`) and the web's `restoreScroll` are the same as on its branch. On web,
  `lib/keepPlace.ts` is the one helper to use.

### 3. Desktop: `SearchPageViewModel`, `SearchView.axaml`

- All keeps its one request (24). A filter asks for its own list, first page first, when it is picked.
- As on the Tracks page, the list has a row for every match from the start, so the scroll bar is the whole list's. A
  page loads when one of its rows shows. Albums and Artists use the Albums page's `CardGrid`, which now tells which
  cards show. A card that hasn't loaded is an empty tile.
- A small class, `SearchMatches`, holds the list: the total, the loaded items and the pages asked for. Every search makes
  a new one, so an old answer has nowhere to go. It runs on the UI thread, with no lock.
- The count line under the pills.
- All gets the Artists row with "See all", as the design rules say.
- **Place:** a page can keep its scroll position when you leave it. Only Search uses this. Back and Forward set it
  again, and the search field shows the page's text again.
- **The library changed:** the list loads again in place: its total, and the pages on screen.
- **Downloaded only:** today the toggle filters the first 24 matches, so most downloaded matches are missing. Paging
  the server until enough downloaded rows show could load every match. So the list is made of two parts:
  1. The server's first page for the text, filtered to what is downloaded, as today (24 under All, 200 under a filter).
     So everything the toggle finds today is still found, also by a merged-away spelling ("Dj Marky"). Offline, this is
     the saved answer, if there is one.
  2. Then the other downloads that match on this computer. The server already sends each downloaded track's search text
     (`DownloadTrackDto.SearchText`: title, artists, album, year, genres, label, catalogue number, ISRC). Desktop drops
     it today. `DownloadEntry` now saves it, and each word of the search must start a word of it, as on the server. An
     album or artist matches when one of its downloaded tracks does.

  Downloads from before this change have no saved search text. Coral gets it once, quietly, at the next start or
  reconnect with the server: a sync job at original quality, which starts no transcode, removed again at once. A server
  that doesn't know the download (the app has one list for every library) leaves it to ask again later. Until then
  part 2 finds them by title, artist, album and genre. The count is that of the list shown.
- **Offline, without Downloaded only:** the list has only the rows that are here: the first page as last saved, or the
  rows that had loaded when the server went away. The count is of the rows shown, and the line under it says "Offline.
  These are the saved results." A filter with no saved answer shows what is of its type in the answer saved for All.
  Later pages are not saved. Back online, the whole list loads again.

### 4. Play on a track (web and desktop)

The Tracks page's range: up to 100 matches before the row for Previous, and 500 from the row on. With the shuffle button
on, that row plays first and the rest follow in random order. It works under All and Tracks. Top result still plays
alone.

- **At once:** the clicked track starts with the loaded matches around it, with no request first. The others load (at
  most 200 an answer, sent together) and join the queue before and after them. The playing track goes on, with no restart.
- **Dropped:** a play or a queue change by the user (another track or album, Add to queue, Clear) drops the rest. Pause,
  seek, Next and Previous don't: the list goes on.
- **It fails:** the track plays on with the matches that were loaded.
- **Play on another device** takes the whole queue in one command, so there the whole list loads first. So does a
  desktop row that hasn't loaded.
- The Tracks page plays as before: `playFromServer` (web) and `PlayFromServer` (desktop) moved to where both can use them.

**Desktop, Downloaded only or offline:** a click sends no request. It plays from the list on the page, as the Tracks page
does with `_offline`, with the same 100 before and 500 on. The list remembers that it is a local one, so a row's number
is never used as a place in the server's results. As everywhere offline, tracks that aren't downloaded are left out of
the queue.

### 5. Keyboard (web)

The row with the focus stays in the page when the list scrolls away from it, at its own place. Without it, Firefox stopped
scrolling with the keys. The Tracks page doesn't have the fault, since all its loaded rows stay in the page (it doesn't
use `lib/rowWindow.ts`). Tab from a row that has scrolled away goes to the first row on screen, so the list never jumps.

`e2e/search-keys.spec.ts` runs in Firefox too: in CI, and in a box that has Playwright's Firefox.

### Copy

- — → "8,910 tracks", "2,160 albums", "8,010 artists" (count line under a filter, web and desktop; "1 track" for one)
- — → "See all" (web: Albums and Artists under All. Desktop: Artists under All)
- — → "Artists" (desktop: section title under All)
- — → "Can’t play. Try again." (web toast on Search, the same line as on Tracks)
- — → "Offline. These are the saved results." (desktop: under the count of a filter, offline)

## Files

- Server: `src/lib/Coral.Services/SearchService.cs`, `tests/lib/Coral.Services.Tests/SearchRankingTests.cs`.
- Web: `pages/Search.tsx`, `pages/Library.tsx`, `ui/Shell.tsx`, `ui/Cards.tsx`,
  `ui/SearchField.tsx`, and new in `lib`: `searchMatches.ts`, `rowWindow.ts`, `keepPlace.ts`, `playFromServer.ts`.
  Tests: `e2e/mock-api.ts`, `e2e/search-pages.spec.ts` (new).
- Desktop: `ViewModels/Pages.cs`, `ViewModels/SearchMatches.cs` (new), `ViewModels/LibraryPages.cs`,
  `ViewModels/PageViewModel.cs`, `ViewModels/ShellViewModel.cs`, `Views/SearchView.axaml(.cs)`,
  `Views/MainWindow.axaml.cs`, `Api/CoralApi.cs` (a search call with an offset; later pages stay out of the saved
  answers), `Services/Downloads.cs` (saves the search text), and a new `SearchPagingTests.cs`.
- `docs/design/web/README.md`, Search: the count line, See all, paging, place, and Play.

`src/clients` is outside this task's area, but the change is mostly there.

## Tests

- **Server:** pages of tracks with equal scores, put together, give every match once. The same for albums and artists.
- **Web e2e, phone and desktop** (`mock-api.ts` learns type, offset and limit): each filter goes on to its last match;
  the count; each See all; new text starts at the top; a held answer for old text never shows; Back returns to the
  place; a row past the first page plays 100 before and 500 on; an album started meanwhile keeps its queue; a page that
  fails doesn't ask in a loop.
- **Desktop:** the same rules on the view model and in the real window. Also:
  - Offline, and with Downloaded only on, a click plays that track and the shown list after it, with no request.
  - Downloaded only finds a download past the server's first page by year, genre, label and catalogue number, and one
    that only the server's answer finds (a merged-away spelling).
  - A saved downloads file without search text still opens, its tracks are found by title, artist, album and genre, and
    it gets the texts once when online.
- The whole server, web and desktop suites, and eslint.
- **By hand, 27,000 tracks, a one-letter search, before and after:** time to the first row, frames while scrolling to
  the end, time from click to the queue, and the number of requests. Screenshots of web (phone and desktop) and the
  desktop app, light and dark, from the real library.

## Settled with the user

1. A queue from Search ends after its 500 tracks, as on the Tracks page.
2. The count shows under Tracks, Albums and Artists. All shows no count.
3. Keeping your place on Back is for Search only. The other pages still go to the top.
4. The desktop app gets the Artists row under All, because the design rules name it and it needs a "See all".
