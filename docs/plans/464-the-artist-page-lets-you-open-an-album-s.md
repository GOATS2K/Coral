# 464: The artist page shows the whole discography with its tracks

Apps: Coral.Web and Coral.Desktop, and one server addition for speed (below).

**Status:** the user finished the design in the running web page and approved it ("Nice, approved"). Its code
(origin/design/artist-page, Artist.tsx, ReleaseTracks.tsx, Album.tsx, format.ts and index.css) is merged and kept as it
looks; index.css is tidied to one line per rule with no leftovers (pixel-for-pixel the same in 9 web shots). The
desktop app draws the same page. After the "Now" pictures the user changed the grid: a click on a cover opens the
album's own page, as in the old discography grid, and the column beside the covers and the phone sheet go. The phone
header stands at the left, and the desktop name line is tall enough for its descenders. The design below is what is
there now. "Still to build" lists the rest.

## Goal

- The artist page shows the whole discography, by type: Albums, EPs, Singles, Featured in, Remixer in, Appears in.
  The Discography page goes. Old links open the artist page.
- Like Spotify's discography, every release is open by default: its cover, title, year and Play, then all its tracks.
  A click on a track plays it. The title leads to the album page.
- It stays easy to browse with 3 releases and with 300 (3,000 tracks), scrolls smoothly and opens quickly.
- Mouse, keyboard and touch.
- The place on the page never moves when something opens or closes, or when coming back from an album.

## Design (decided by the user: the page opens with the list view)

**Header:** no artist pictures, so the person tile goes. The header (name, count line and buttons) is left-aligned
on every size, phones too. The name, 64/72 700 (phones 34/40; desktop draws it on an 80 line with -4 above and below,
so the y in "Hybrid Minds" shows and the 72 line's place is kept), and under it the
artist's own releases, 15/20 secondary: "2 albums · 26 EPs · 27 singles" (a type with none is left out). Then Play,
Shuffle, heart and ···. The wash takes the newest release's colour as an even gradient (dark: the colour, then 78%,
48% and 20% of it into the ground, no blurred cover), 600 tall (web: at least 62% of the window).

Order: header, Your most played (as now), then **Discography** (28/36 700; not on phones, where the bar takes its
place and the pills never overlap it), then the bar, then the types.

**The bar (web):** the type pills (All, then one per type the artist has; none under 2 types), then at the right the
sort (Newest, Oldest, Title) and the grid/list switch. It sticks under the top bar while the page scrolls. See-through
at rest over the wash; the ground colour and a bottom hairline once stuck, and the top bar above it turns solid too.
On phones the pills scroll sideways. The chosen view is remembered (web: in this browser; desktop: with the other
display settings). Desktop keeps the sort and the switch in its top bar. Its pills sit above the types and stay in
reach while the page scrolls: once their row reaches the top bar, a 56px pill bar (the ground and a hairline) stays
under the top bar, and the small bar goes under the pill bar.

**Type headings:** in All, each type has a 22/28 700 heading (phones 20/26), 24 above its first release. A picked type
shows only its releases, without a heading. Own releases sit under their type's heading, so their line starts with
the year, never "Album".

**List view (the default, everywhere):**
- One line per release: the 128px cover (phones 88), the title (28/36 700, phones 20/26) at the cover's top edge, the
  line under it ("2015 · 26 tracks · 2 h 12 min", 13/18 secondary), and at the cover's bottom edge the icons Play (a
  glass circle), Shuffle, heart and ···. Phones leave out the icons and show a Play circle at the right of the line.
  The cover and the title open the album. A hairline 16 below, then the numbered 52px track rows. Releases 72 apart.
- Other artists by name, as links: "with SpectraSoul · 2021 · …" for an own release with others, the release's artists
  for someone else's release ("Riya · 2016 · …"), "Compilation" for a compilation. Under each track that isn't by the
  page's artist alone, its artists as links.
- The rows' hover reaches 12 past the cover's edge and past the times, with round corners, and nothing cuts it off
  (desktop: the release view no longer clips, checked with the mouse in a scrolled list).
- **Small bar:** while a release's tracks scroll under the top bar, a 64px bar shows its cover (44), title and Play.
  The next release's bar takes its place. Desktop places it from the scroller's offset inside the page, so the scroll
  bar stays above it and keeps its clicks, and the top bar turns solid while it shows.
- A click on a track plays it, with the album as the context. Right-click, Shift+F10 and the Menu key open its menu.

**Grid view (the compact one):**
- Covers, 180px minimum, rows 40 apart. Own releases show the year under the title.
- Big screens: in All, a type with more than two rows shows two rows and **See all**, which picks its pill. Phones:
  in All, one row per type that scrolls sideways, then See all.
- A click or tap on a cover opens the album's own page, exactly as in the old discography grid. Right-click and ··· on
  a cover open its menu, as today. There is no column beside the covers, no sheet, no "Go to album" and no ring on an
  open cover (all removed with their code and styles, web and desktop).

The first option A (the tracklist under the card's row) is dropped. After that, the screenshots of the list view still
carried the label "A" (one stayed tagged until the last design run), so the user's later "A" is this list view:
"the render for A is broken" (300 releases, an EP open) and "option A is the one I want" both mean it. This list view,
with the grid as the compact view, is what gets built.

The broken render (300 releases, the EPs pill picked, scrolled into "Mountains (Remixed)") had two faults, fixed in the
design code (commit 01659a33): tracks showed through the see-through top bar once the Discography bar stuck, and the
no-cover note sat off centre. The fixes are the two lines above about the top bar and the no-cover tile. The shot was
taken again with the same title, and the e2e test for 300 releases checks the solid top bar while the bar is stuck.

Renders: the task's screenshots titled "Now: …" (web), "Now, phone: …" and "Now, desktop: …" are taken from the code
as it is, with the test library: Hybrid Minds (3 albums and a compilation), and the same artist with 300 releases (30
albums, 90 EPs, 170 singles, 10 featured in: the library's albums again under new ids). States: list, small bar stuck,
grid, 300 releases at the top, scrolled and in the grid, and on web a type's See
all; dark and light. `ArtistDiscographyViewTests` draws the desktop ones (wide 1440×900 and tablet 900×1100) on the
coral server, with a wrapped API for the 300 releases. The older pictures (rows that open, options, drafts) go once
kiruna can remove them (#479). The pictures of the column and the sheet, and every picture whose title doesn't start
with "Now", are removed.

The desktop app can't show yet: the pill bar that stays in reach while scrolling (not built, so the 300-release grid
scrolled shows the pills gone under the top bar) and a type's See all picked from the grid.

## Done in the design run

- Web: the approved code merged; index.css tidied; `e2e/artist.spec.ts` (list, track plays, title opens the album, the
  icons or the phone's Play circle, other artists as links, a cover in the grid opens the album, back returns to the
  same view, type, sort and scroll position, the remembered view); `e2e/cache.spec.ts` opens the artist page again where it opened the Discography page.
- Desktop: the header, the count line, the even wash, the release line and icons, 72 between releases, the large
  headings, the small bar, other artists as links (line and rows), a cover in the grid opens the album, back and
  forward keep the view, type, sort and scroll offset, the 80 name line, the rows' hover. `ArtistPageTests` checks the counts, the names and links, the small bar, and the hover in a scrolled
  list (12 past the cover's edge, no parent cutting it). A refresh with nothing new keeps every section.

## Still to build

The server's discography endpoint and paged loading, the Discography page's removal and its redirect, the artist menu
and player bar changes, the keyboard, the desktop pill bar that stays in reach while scrolling, and the tests for those, as listed below.

## Speed with 300 releases

- Server: `GET /api/artists/{id}/discography?offset=&limit=` returns releases in the page's order with their tracks,
  20 at a time, so the list doesn't make 300 album requests. `SimpleAlbumDto` gets `trackCount`, so a block that has
  not loaded keeps its real height. A new endpoint and field: a minor version (`VERSION`, `docs/versioning.md`).
  `VERSION` is set to one minor above main's at merge time (main is 2.2.0 now; #466 also adds endpoints and plans
  2.3.0). After each merge of main into this branch, it is checked again: if main has moved on, this branch takes the
  next minor above it, so two branches never claim the same version. Regenerate `openapi.json`, `schema.d.ts` and
  `Models.g.cs`.
- Web: blocks load their tracks when they come within 1,200px of the window. Blocks off screen use
  `content-visibility: auto` with their height from `trackCount`, so 3,000 rows cost little to lay out and paint.
- Desktop: the list is one virtualized list of heads and rows (a `VirtualizingStackPanel`), so only what shows is
  built. Pages of 20 load as the list nears them.
- The grid renders covers in windows of 200, as the Albums page does.

## Keeping the place

- **Sort, pills, See all, view switch:** the bar stays at the same place on screen. The page scrolls so the bar's top
  stays where it was.
- **Back from an album, forward again** (done): the same view (list or grid), the picked type, the sort and the
  scroll position.
  - Web: per history entry. The picked type and the page's scroll position are kept for each entry (`location.key`);
    the view and the sort are remembered in the browser. After the artist loads, `Page` puts the scroll back
    (`restoreScroll`), where it would reset to 0 on a new title.
  - Desktop: back and forward show the same `ArtistPageViewModel`, so the view, type and sort stay. The page keeps the
    scroller's offset and puts it back.
- A library refresh keeps the scroll position.

## Keyboard and touch

- Tab reaches the bar, then each release's row link and Play, then its rows. Up and Down move between rows.
- Grid: a cover is a link to the album (a tab stop; Enter, a click, middle-click and Ctrl/⌘-click work as on any
  link). Shift+F10 and the Menu key open its menu. There is no sheet or column to open or close.
- Touch: a tap on a release's row in the list opens the album, and a tap on a cover in the grid opens the album. No
  hover buttons on touch.

## What changes

Server (`src/server`, `src/lib`):
- `Coral.Api` ArtistsController: the discography endpoint. `Coral.Services` LibraryService: the query (releases in
  order, tracks by sortIndex). `Coral.Dto`: `trackCount` on `SimpleAlbumDto`, the page DTO. Tests in
  `tests/lib/Coral.Services.Tests`.

Web (`src/clients/Coral.Web`):
- `src/pages/Artist.tsx`: the bar, the list and grid views, the place per history entry, scroll restore.
- `src/ui/ReleaseTracks.tsx` (new): a release as a block in the list.
- `src/lib/discography.ts` (new): release groups and sorts, moved from `pages/Library.tsx`.
- `src/lib/stuck.ts` (new): tells a sticky bar when it is stuck.
- `src/state/atoms.ts`: `artistViewAtom` (list by default, remembered).
- `src/pages/Library.tsx`: the `Discography` page goes. `src/App.tsx`: `/artists/:id/discography` redirects to
  `/artists/:id`.
- `src/pages/Album.tsx`: More by's "See discography" opens the artist page at its Discography heading.
- `src/lib/menus.tsx`: the artist menu loses "Discography".
- `src/lib/playingFrom.ts`: a `discography` context opens the artist page and reads "Playing from <artist>".
  `src/remote/context.ts` keeps reading the hub's `Discography` kind, so other clients stay compatible.
- `src/index.css`: the styles under "Artist page discography".
- `e2e/mock-api.ts`: an artist with releases of several types and the discography endpoint.

Desktop (`src/clients/Coral.Desktop`):
- `ViewModels/Pages.cs` (`ArtistPageViewModel`): pills, sections, sort, list or grid (remembered), the scroll
  offset, paged loading.
- `ViewModels/ArtistDiscography.cs` (new): `ArtistReleaseSection`, `ReleaseTracksViewModel` (the list's blocks).
- `Views/ArtistView.axaml`, `Views/ReleaseTracksView.axaml` (new), `Views/TrackNumberRow.axaml` (new: the album
  page's numbered row, which `AlbumView` then uses too).
- The small bar (done): `ArtistView.axaml.cs` places it inside the page, under the top bar, from the scroller's
  offset. It lies inside the scroller, so the scroll bar (#469's `Scroller` in `MainWindow.axaml`) stays above it and
  keeps its clicks along its whole length. The sort and the switch stay in the top bar.
- The pill bar (to build): `ArtistView.axaml.cs` places it the same way, once the pills' place has scrolled under the top
  bar, with the same pills and commands. The small bar then sits 56 lower. A pick keeps the bar where it is on screen
  (the page scrolls so the pills' top stays put). No pill bar under 2 types.
- `Views/CardTile.axaml`, `Views/Styles.axaml`, `ViewModels/Rows.cs`: the open cover's ring is removed (done).
- `ViewModels/ShellViewModel.cs`: `OpenDiscography` goes; its callers open the artist.
- `ViewModels/LibraryPages.cs`, `Views/DiscographyView.axaml(.cs)`: the Discography page goes. `Groups` and `Newest`
  move to a small static class.
- `ViewModels/Menus.cs`: the artist menu loses "Discography". `Views/MainWindow.axaml`: its DataTemplate goes.
- The player bar title: a Discography context opens the artist page.
- `Api/CoralApi.cs`: the discography call; `Models.g.cs` regenerated.

Docs: `docs/design/web/README.md`: Cards, Artist page, Discography (folded into the artist page), Menus (Artist),
Sort menus, Wash heights, and the phone header at the left.

`tests/clients/Coral.Desktop.Tests/ArtistDiscographyViewTests.cs` draws the design renders; it becomes a view test with
fake data.

## Copy (before → after)

- Artist page section "Releases" → "Discography"
- Artist page section "Appears on" → — (its releases go under "Featured in", "Remixer in" and "Appears in")
- Artist page link "See discography" → "See all" (grid view, one per type)
- Card subtitle under own types "Album · 2017" → "2017"
- — → artist header line "2 albums · 26 EPs · 27 singles"
- — → release line "2017 · 15 tracks · 1 h 5 min" (other artists: "Charli Brix · 2023 · 11 tracks · 50 min"; an own
  release with others: "with SpectraSoul · 2021 · 6 tracks · 28 min")
- — → "Shuffle <release>", "More options for <release>", "Add to favourites" / "Remove from favourites" (the line's
  icons: names and tooltips)
- — → "Play <release>" (the glass circle's name), "Pause <release>"
- Page title "Discography" → — (the page goes)
- Artist menu item "Discography" → — (removed)
- Player bar tooltip "Playing from Discography" → "Playing from <artist name>"
- Album page "See discography" (More by) → "See discography" (unchanged; opens the artist page at Discography)

## Tests

Server: the discography endpoint's order, paging, types and `trackCount` (`tests/lib/Coral.Services.Tests`).

Web (Playwright, `e2e/artist.spec.ts`, phone and desktop):
- The page opens in the list view: every release with its tracks. A click on a track plays it with the album as
  context. A tap on the release's row (cover, title or line) opens the album; its Play does not.
- The bar and the current head stay in view while scrolling.
- Phone, 300 releases, All in the grid: the Discography heading is not drawn, and the pills never overlap a heading,
  at rest or stuck (the user saw them overlap in an older render with this title).
- 300 releases: the page opens fast, only near blocks load, and scrolling to the end works. With an EP block
  stuck, the top bar is solid and no track shows behind it.
- Grid: a click or tap on a cover opens the album page (done). Right-click and ··· open its menu.
- Back from the album shows the same view, type, sort and scroll position (done).
- Phone: the header (name, count line, buttons) starts at the left edge.
- See all picks the type. The view choice is remembered after a reload.
- `/artists/:id/discography` lands on the artist page.
- Keyboard: Tab to a cover and Enter opens the album page.

Desktop (`tests/clients/Coral.Desktop.Tests`):
- `ArtistPageViewModel`: groups, list and grid sections, the two-row cap and See all, the pills, sort, a cover
  opening the album, the remembered view, a refresh keeping the scroll offset, paged loading.
- Back and forward keep the view, type, sort and scroll offset (headless window; done in `ArtistPageTests`).
- The name line: checked in the desktop renders (the y in "Hybrid Minds" shows).
- With 2+ types, scrolled past the pills: the pill bar shows under the top bar, a pick changes the type, and the small
  bar sits under the pill bar (headless window).
- With the small bar showing, a press on the scroll bar's thumb at the height of the bar drags the page (headless
  window).
- Done: `ArtistPageTests` (counts, names and links, the small bar, the hover in a scrolled list).
- The menus and the player bar title open the artist page.
- View tests with fake data, list and grid, dark and light; `LibraryUpdateTests` updated.
- `dotnet test`, `bun run e2e`, `bunx eslint .`.

## Open questions

1. Your most played before the discography (as drawn) or after it? Default: before, as drawn.
2. In the grid on big screens, two rows per type and See all (as drawn), or every cover? Default: as drawn.
3. The artist menu's "Discography" item goes (as planned), or becomes something else? Default: it goes.
