# 464: The artist page shows the whole discography with its tracks

Apps: Coral.Web and Coral.Desktop, and one server addition for speed (below).

**Status:** the user finishes the design with the coordinating agent, in a local copy of this branch. The design
below is the state before that. No more design changes or screenshots here. When the finished code arrives (a branch
to take over), this plan is updated from it, and then the build starts.

## Goal

- The artist page shows the whole discography, by type: Albums, EPs, Singles, Featured in, Remixer in, Appears in.
  The Discography page goes. Old links open the artist page.
- Like Spotify's discography, every release is open by default: its cover, title, year and Play, then all its tracks.
  A click on a track plays it. The title leads to the album page.
- It stays easy to browse with 3 releases and with 300 (3,000 tracks), scrolls smoothly and opens quickly.
- Mouse, keyboard and touch.
- The place on the page never moves when something opens or closes, or when coming back from an album.

## Design (decided by the user: the page opens with the list view)

Order: header, Your most played (as now), then **Discography** (h2; not on phones, where the bar takes its place and
the pills never overlap it), then the bar, then the types.

**The bar:** the type pills (All, then one per type the artist has; none under 2 types), then at the right the sort
(Newest, Oldest, Title) and the grid/list switch. It sticks under the top bar while the page scrolls, so the pills and
the sort stay in reach. See-through at rest over the wash; the ground colour and a bottom hairline once stuck. On
phones the pills scroll sideways. The switch shows on phones too, since both views exist there. The chosen view is
remembered (web: in this browser; desktop: with the other display settings).

**Type headings:** in All, each type has a 17/22 600 heading, 32 apart. A picked type shows only its releases, without
a heading. Own releases sit under their type's heading, so their line starts with the year, never "Album". Releases by
other artists start with their artists ("Charli Brix · 2023 · 11 tracks · 50 min"), compilations with "Compilation".

**List view (the default, everywhere):**
- Each release is a block: a head with the cover (96px; phones 56), the title (22/28 700; phones 17/22 600), the line
  ("2017 · 15 tracks · 1 h 5 min", 13/18 secondary), and a 48px glass Play circle (phones 40). The cover, title and
  line are one link to the album page (asked by the user): a tap anywhere on the row but Play opens the album, as a
  cover in the grid does on main. Hover underlines the title; a press dims the row. Then a hairline and the numbered 52px track rows with disc headers, as on the album page. Phones keep each row's ···.
- The head sticks under the bar while its tracks scroll, so it is always clear which release this is. The next head
  pushes it away.
- Once the bar is stuck, the top bar above it takes the ground colour too, so no track shows through between them.
- A release with no cover shows the no-cover tile in the head, with its note centred.
- One Play stands out: the header's accent Play. Each release's Play is a glass circle.
- A click on a track plays it, with the album as the context. Right-click, Shift+F10 and the Menu key open its menu.

**Grid view (the compact one):**
- Covers. Own releases show the year under the title.
- Big screens: in All, a type with more than two rows shows two rows and **See all**, which picks its pill. A click on a
  cover opens it in a 400px column beside the covers (the old option B): the 72px cover, title, line, ×, Play,
  Shuffle, Go to album and the tracks. Nothing below moves. The column stays in view while the page scrolls. The covers
  have two columns fewer while it is open. The open cover keeps the 2px ring around its art.
- Phones: in All, one row of large covers (150px) per type that scrolls sideways, as today, ten at most, then See all.
  See all opens that type's covers as a two-column grid on the same page (it picks the pill, and the bar stays in
  reach). A tap on a cover slides the release up from below as a sheet: grabber, 220px cover, title, line, Play and
  Shuffle as two equal pills, then the tracks. The sheet has no "Go to album": a tap anywhere on its top (cover, title
  and line, one link) opens the album page (decided by the user). A swipe down, the back button or a tap on the scrim
  closes it. The page behind does not move. The sheet covers the tab bar and mini player, and its Play takes the
  release's cover accent.

The first option A (the tracklist under the card's row) is dropped. After that, the screenshots of the list view still
carried the label "A" (one stayed tagged until the last design run), so the user's later "A" is this list view:
"the render for A is broken" (300 releases, an EP open) and "option A is the one I want" both mean it. This list view,
with the grid as the compact view, is what gets built.

The broken render (300 releases, the EPs pill picked, scrolled into "Mountains (Remixed)") had two faults, fixed in the
design code (commit 01659a33): tracks showed through the see-through top bar once the Discography bar stuck, and the
no-cover note sat off centre. The fixes are the two lines above about the top bar and the no-cover tile. The shot was
taken again with the same title, and the e2e test for 300 releases checks the solid top bar while the bar is stuck.

Screenshots (kiruna task): the artist with 4 releases is Hybrid Minds from the test library. No test artist has more
than 4 releases, so the 300 releases are the library's 34 real albums repeated under Grimm (a route in the browser, a
wrapped API in the desktop render). The desktop renders show the views at rest: the sticky bar and heads are drawn by
the web shots and are built on desktop after approval.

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

- **Opening and closing** a release in the grid moves nothing: the column and the sheet sit beside or over the page.
  Closing puts focus back on the cover.
- **Sort, pills, See all, view switch:** the bar stays at the same place on screen. The page scrolls so the bar's top
  stays where it was.
- **Back from an album, forward again:**
  - Web: the view, the pill, the open release, the page's scroll position and the sheet's or column's own scroll
    position live in the history entry (`location.state`). After the artist loads, the page puts them back: the same
    sheet over the same place on the page, at the same place in its tracks. `Page` resets the scroll to 0 on a new
    title, so it gets a `restoreScroll` option.
  - Desktop: back shows the same `ArtistPageViewModel`, so the view, pill and open release stay. The page keeps the
    scroller's offset and the column's offset and puts them back.
- A library refresh keeps the open release and the scroll position when the release still exists.

## Keyboard and touch

- Tab reaches the bar, then each release's row link and Play, then its rows. Up and Down move between rows.
- Grid: a cover is a tab stop. Enter opens its tracks and moves focus to Play. Esc closes and puts focus back on the
  cover. Ctrl+Enter or Ctrl/⌘-click opens the album page (web: the cover stays a link, so middle-click works too).
- The sheet is a modal dialog named after the release, with focus kept inside while it is open. Its top is one link
  named "<release>, <line>".
- Touch: a tap on a release's row in the list opens the album; in the grid a tap opens, swipe down on the sheet closes, a tap on the sheet's top opens the album. No hover buttons on touch.

## What changes

Server (`src/server`, `src/lib`):
- `Coral.Api` ArtistsController: the discography endpoint. `Coral.Services` LibraryService: the query (releases in
  order, tracks by sortIndex). `Coral.Dto`: `trackCount` on `SimpleAlbumDto`, the page DTO. Tests in
  `tests/lib/Coral.Services.Tests`.

Web (`src/clients/Coral.Web`):
- `src/pages/Artist.tsx`: the bar, the list and grid views, the sheet, history state, scroll restore.
- `src/ui/ReleaseTracks.tsx` (new): a release as a block, the side column or the sheet.
- `src/lib/discography.ts` (new): release groups and sorts, moved from `pages/Library.tsx`.
- `src/lib/stuck.ts` (new): tells a sticky bar when it is stuck.
- `src/ui/Cards.tsx`: `AlbumCard` gets `onOpen` and `open`.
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
- `ViewModels/Pages.cs` (`ArtistPageViewModel`): pills, sections, sort, list or grid (remembered), the open release,
  scroll offsets, paged loading.
- `ViewModels/ArtistDiscography.cs` (new): `ArtistReleaseSection`, `ReleaseTracksViewModel`.
- `Views/ArtistView.axaml`, `Views/ReleaseTracksView.axaml` (new), `Views/TrackNumberRow.axaml` (new: the album
  page's numbered row, which `AlbumView` then uses too).
- The sticky bar and heads: the bar shows in a layer over the page's scroller once its place scrolls under the top
  bar, and the current release's head the same way, from the scroller's offset. The layer builds on #469's `Scroller`
  in `MainWindow.axaml` (its scroll bar starts below the top bar and takes clicks along its whole width): the layer
  ends where the scroll bar's column starts (right margin = the scroll bar's width), and only the bar and the head
  take clicks (the layer itself has `IsHitTestVisible` off where it is empty). If #469 is not merged first, this branch
  merges main once it is and uses its margin.
- `Views/CardTile.axaml`, `Views/Styles.axaml`, `ViewModels/Rows.cs`: the open cover's ring.
- `ViewModels/ShellViewModel.cs`: `AlbumCard` takes an open action. `OpenDiscography` goes; its callers open the artist.
- `ViewModels/LibraryPages.cs`, `Views/DiscographyView.axaml(.cs)`: the Discography page goes. `Groups` and `Newest`
  move to a small static class.
- `ViewModels/Menus.cs`: the artist menu loses "Discography". `Views/MainWindow.axaml`: its DataTemplate goes.
- The player bar title: a Discography context opens the artist page.
- `Api/CoralApi.cs`: the discography call; `Models.g.cs` regenerated.

Docs: `docs/design/web/README.md`: Cards, Artist page, Discography (folded into the artist page), Menus (Artist),
Sort menus, Wash heights, and the phone sheet.

`tests/clients/Coral.Desktop.Tests/ArtistDiscographyViewTests.cs` draws the design renders; it becomes a view test with
fake data.

## Copy (before → after)

- Artist page section "Releases" → "Discography"
- Artist page section "Appears on" → — (its releases go under "Featured in", "Remixer in" and "Appears in")
- Artist page link "See discography" → "See all" (grid view, one per type)
- Card subtitle under own types "Album · 2017" → "2017"
- — → release line "2017 · 15 tracks · 1 h 5 min" (other artists: "Charli Brix · 2023 · 11 tracks · 50 min")
- — → "Play <release>" (the glass circle's name), "Pause <release>"
- — → "Go to album" (the column only; the sheet's top is the link)
- — → "Close" (the column's ×, its name and tooltip)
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
- Grid: a click opens the column (desktop) or the sheet (phone). A tap on the sheet's top opens the album page. The sheet closes with the scrim, Esc, back and a swipe
  down, and the page's scroll position stays.
- Back from the album shows the same view, pill, open release, sheet position and page position.
- See all picks the type. The view choice is remembered after a reload.
- `/artists/:id/discography` lands on the artist page.
- Keyboard: Tab to a cover, Enter opens and focuses Play, Esc closes and focuses the cover.

Desktop (`tests/clients/Coral.Desktop.Tests`):
- `ArtistPageViewModel`: groups, list and grid sections, the two-row cap and See all, the pills, sort, opening and
  closing, the remembered view, a refresh keeping the open release, paged loading.
- Back and forward keep the view, pill, open release and scroll offsets (headless window).
- With the bar and a head stuck, a press on the scroll bar's thumb at the height of the bar drags the page (headless
  window), so the layer never blocks the scroll bar.
- The menus and the player bar title open the artist page.
- View tests with fake data, list and grid, dark and light; `LibraryUpdateTests` updated.
- `dotnet test`, `bun run e2e`, `bunx eslint .`.

## Open questions

1. Your most played before the discography (as drawn) or after it? Default: before, as drawn.
2. In the grid on big screens, two rows per type and See all (as drawn), or every cover? Default: as drawn.
3. The artist menu's "Discography" item goes (as planned), or becomes something else? Default: it goes.
