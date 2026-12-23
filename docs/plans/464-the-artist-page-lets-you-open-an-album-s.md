# 464: The artist page opens a release's tracklist and shows the whole discography

Apps: Coral.Web and Coral.Desktop. No server change: `GET /api/artists/{id}` already has every release by type, and
`GET /api/albums/{id}` has the tracks.

## Goal

- Click a release on the artist page and its tracklist opens on the page. Play a track, or the release, from there.
  "Go to album" still opens the album page.
- The artist page shows the whole discography, by type: Albums, EPs, Singles, Featured in, Remixer in, Appears in.
  The Discography page goes. Old links open the artist page.
- It stays easy to browse with 3 releases and with 300.
- Mouse, keyboard and touch.
- The place on the page never moves when a tracklist opens or closes, or when coming back from an album.

## Design (needs approval)

Shared by both options:

- Order: header, Your most played (as now), then **Discography** (h2).
- Under it the type pills from the old Discography page: All, then one per type the artist has. No pills under 2 types.
- **All** lists each type under a 17/22 600 heading, 32 apart. A type with more than two card rows shows two rows and
  a **See all** link on the heading's baseline. See all picks that type's pill. A picked type shows all its releases,
  without a heading.
- Sort (Newest, Oldest, Title) and the grid/list switch move from the Discography page to the artist page's top bar.
- The open release's card keeps the 2px ring around its art (the focus ring's look).
- The tracklist: the title 22/28 700, the details line ("Album · 2017 · 15 tracks · 1 h 5 min", 13/18 secondary), a ×
  ("Close"), then Play, Shuffle and Go to album pills, then the numbered 52px track rows with disc headers, as on the
  album page. Right-click and Shift+F10 open the track menu. A double-click (web) or a click (desktop) plays from that
  track, with the album as the context.
- **Narrow (<768) and the list view:** 64px release rows (48px art, title, "Album · 2017", a chevron), four per type in
  All, then See all. A tap opens the tracklist under the row. The pills scroll sideways. Track rows keep their ···.

**Option A, under the row:** the tracklist opens in a panel under the card's row, across the content width, with a
24×12 notch under the card. The cards below move down. Tracks in two columns from 1024 wide. Card fill, r12, padding
24 24 16.

**Option B, beside the cards:** the cards make room for a 400px column on the right, which holds the tracklist with a
72px cover. Nothing below moves. The column stays in view while the page scrolls (web: sticky under the top bar;
desktop: a layer beside the page's scroller). The card grid has two columns fewer while it is open. With Up next open
the cards get narrow (two columns at 1440).

Screenshots (kiruna task): the artist with 4 releases is Hybrid Minds from the test library. The 300 releases are the
library's 34 real albums repeated under Grimm (a route in the browser, a wrapped API in the desktop render), because no
test artist has more than 4.

## Keeping the place

- **Opening:** the clicked card stays where it is on screen. In A, opening a card while another tracklist is open above
  it would move the page up by the old panel's height: measure the card's top before and after and scroll by the
  difference. B moves nothing.
- **Closing** (×, Esc, or the card again): focus goes back to the card. If the card is above the window, scroll so it
  shows under the top bar.
- **Sort, pills, See all:** the pill row stays at the same place on screen.
- **Back from an album, forward again:**
  - Web: the open release, the pill and the scroll position live in the history entry (`location.state`, as the
    Discography filter does now). The page restores them after the artist loads. `Page` resets the scroll to 0 on a new
    title, so it gets a `restoreScroll` option.
  - Desktop: back already shows the same `ArtistPageViewModel`, so the open release and pill stay. The page keeps the
    scroller's offset and puts it back when it shows again.
- A library refresh (desktop's in-place updates, the web's refetch) keeps the open release when it still exists.

## Keyboard and touch

- A card or release row is a tab stop. Enter or Space opens its tracklist and moves focus to its Play. Esc in the
  tracklist closes it and puts focus back on the card. Ctrl+Enter or Ctrl/⌘-click opens the album page (web: the card
  stays a link, so middle-click and "open in new tab" work too).
- The card has `aria-expanded`. The tracklist is a region named after the release.
- Touch: a tap opens. There is no hover on touch, so cards show no hover buttons there (as now).

## What changes

Web (`src/clients/Coral.Web`):
- `src/pages/Artist.tsx`: the Discography section, the pills, sort and view in the top bar, the open release in
  history state, scroll restore.
- `src/ui/ReleaseTracks.tsx` (new): the tracklist (below / side / inline).
- `src/lib/discography.ts` (new): the release groups and sorts, moved from `pages/Library.tsx`.
- `src/ui/Cards.tsx`: `AlbumCard` gets `onOpen` and `open`.
- `src/pages/Library.tsx`: the `Discography` page goes. `src/App.tsx`: `/artists/:id/discography` redirects to
  `/artists/:id`.
- `src/pages/Album.tsx`: More by's "See discography" opens the artist page at its Discography heading.
- `src/lib/menus.tsx`: the artist menu loses "Discography".
- `src/lib/playingFrom.ts`: a `discography` context opens the artist page and reads "Playing from <artist>".
  `src/remote/context.ts` keeps reading the hub's `Discography` kind, so other clients stay compatible.
- `src/index.css`: the styles under "Artist page discography".
- `e2e/mock-api.ts`: an artist with releases of several types.

Desktop (`src/clients/Coral.Desktop`):
- `ViewModels/Pages.cs` (`ArtistPageViewModel`): pills, sections, sort and view switch, open release, scroll offset.
- `ViewModels/ArtistDiscography.cs` (new): `ArtistReleaseSection`, `ReleaseTracksViewModel`.
- `Views/ArtistView.axaml`, `Views/ReleaseTracksView.axaml` (new), `Views/TrackNumberRow.axaml` (new: the album
  page's numbered row, which `AlbumView` then uses too).
- `Views/CardTile.axaml`, `Views/Styles.axaml`, `ViewModels/Rows.cs`: the open card's ring.
- `ViewModels/ShellViewModel.cs`: `AlbumCard` takes an open action. `OpenDiscography` goes; its callers open the artist.
- `ViewModels/LibraryPages.cs`, `Views/DiscographyView.axaml(.cs)`: the Discography page goes. `Groups` and `Newest`
  move to a small static class.
- `ViewModels/Menus.cs`: the artist menu loses "Discography". `Views/MainWindow.axaml`: its DataTemplate goes.
- The player bar title: a Discography context opens the artist page.

Docs: `docs/design/web/README.md`: Cards (See all), Artist page, Discography (folded into the artist page), Menus
(Artist), Sort menus, Wash heights.

The design code on this branch has a switch for the review: web reads `localStorage['coral.design.artist']`
(`b` draws B), desktop `ArtistPageViewModel.Design`. The chosen option stays and the switch goes.
`tests/clients/Coral.Desktop.Tests/ArtistDiscographyViewTests.cs` draws the screenshots; it becomes a view test with
fake data.

## Copy (before → after)

- Artist page section "Releases" → "Discography"
- Artist page section "Appears on" → — (its releases go under "Featured in", "Remixer in" and "Appears in", the
  Discography page's headings)
- Artist page link "See discography" → "See all" (one per type)
- — → "Go to album" (pill in the tracklist)
- — → "Close" (the × in the tracklist, its name and tooltip)
- — → details line "Album · 2017 · 15 tracks · 1 h 5 min" (B: "Hybrid Minds · 2017 · 15 tracks · 1 h 5 min")
- Page title "Discography" → — (the page goes)
- Artist menu item "Discography" → — (removed)
- Player bar tooltip "Playing from Discography" → "Playing from <artist name>"
- Album page "See discography" (More by) → "See discography" (unchanged; opens the artist page at Discography)

## Tests

Web (Playwright, `e2e/artist.spec.ts`, phone and desktop):
- A click opens the tracklist under the row (A) or beside it (B). A track and Play play with the album as context.
  Go to album opens the album page.
- The clicked card's top stays put when it opens, and when a second card opens below an open one.
- Back from the album shows the same open release, pill and scroll position.
- `/artists/:id/discography` lands on the artist page.
- See all picks the type. A type with more than two rows shows two rows in All.
- Keyboard: Tab to a card, Enter opens and focuses Play, Esc closes and focuses the card.
- Phone: a tap on a release row opens its tracks, the pills scroll.

Desktop (`tests/clients/Coral.Desktop.Tests`):
- `ArtistPageViewModel`: groups, the two-row cap and See all, the pills, sort, opening and closing, where the tracklist
  sits in the rows, a refresh keeping the open release.
- Back and forward keep the open release and the scroll offset (headless window).
- The menus and the player bar title open the artist page.
- View tests with fake data for A or B, dark and light; `LibraryUpdateTests` updated.
- `dotnet test tests/clients/Coral.Desktop.Tests`, `bun run e2e`, `bunx eslint .`.

## Open questions

1. Option A (under the row) or option B (beside the cards)? Default without an answer: A. It works at every width and with Up next open.
2. Your most played before the discography (as drawn) or after it?
3. In All, two rows per type and See all (as drawn), or every release?
4. Keep the grid/list switch on the artist page? The list view is the narrow release rows. Default without an answer: keep the switch, as drawn.
5. The artist menu's "Discography" item goes (as planned), or becomes something else?
