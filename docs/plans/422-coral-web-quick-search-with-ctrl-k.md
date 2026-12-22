# 422: Coral.Web: quick search with Ctrl+K

## Goal

A quick search for the big screen, as Spotlight on macOS. Ctrl+K (⌘K on macOS) opens a panel over the page. You
type, move with the arrow keys, pick with Enter, and the panel closes. The page, its scroll, the Search page's text
and the music stay as they were. This task designs it for web and desktop and builds it for web. Desktop follows in
its own task. Coral.Desktop, Coral.iOS and the server don't change.

## Design (for approval)

Built in code on this branch (`src/ui/QuickSearch.tsx`, the "Quick search" block in `src/index.css`) and shown
with real music from the coral service. The design stage draws the panel from an atom only: no keys, no fetch.

**Shots on the task** (real music from the coral service, drawn with `/job/work/design/shoot.sh`):
- Web, each in dark and light, at 1440×900 and 834×1000: just opened, results (top result selected), one row
  selected (an album, "Open"), no results, loading, error, and long names. That is 7 states × 2 themes × 2 widths
  = 28 shots.
- Long names use real long names from the coral library: the search "mix" ("We Are 21 Continuous Mix (Continuous
  Mix 1)", "Fu-Gee-La (Refugee Camp Global Mix)") and the list scrolled to a real playlist with a long name.
- Sidebar hint: before (main) and after, dark, 1440.
- Desktop: Coral.Desktop doesn't change in this task, so its states are drawn with the same web panel and the
  desktop rules. Results, a selected row, no results, loading, error and long names look the same as on web, so the
  web shots cover them. Only the empty panel differs. It shows "Recent searches" rows built from real library items
  (an artist, an album, a track), in dark and light at 1440. This is a throwaway patch that is never committed:
  `/job/work/design/recent.js` draws it. The desktop task makes the real Avalonia render.

- **Panel:** a native modal `<dialog>`, 640 wide (at most the window less 64), 120 from the window top, centred on
  the window. The menu surface (`--menu-bg`, blur 30 saturate 1.6, the menu hairline), r16, shadow level 4, over
  the dialog scrim. The same panel at 1440 and 834.
- **Field row:** 56 tall, padding 0 16, gap 12. A 22px magnifier in the secondary colour, the field 22/28 400 in
  the text colour, placeholder "Search". No clear button: Esc closes.
- **List:** under a hairline, padding 0 8 8, at most 560 tall (less on short windows), then it scrolls. Groups in
  this order, each under a 13/18 600 secondary header (padding 12 12 4): Top result (1), Tracks (4), Albums (3),
  Artists (3), Playlists (3). The top result is left out of its own group.
- **Rows:** 52 tall, padding 0 12, gap 16, r8. A 40px tile (cover r4 with the art inner edge; artist: a round
  Tile-fill tile with a 22px person glyph; playlist: its 40px mosaic). Title 15/20, one line with "…". Second line
  13/18 secondary, one line with "…":
  - Top result: "Track · Artist", "Album · Artist", "Artist".
  - Tracks: "Artist · Album". Albums: "Artist · Year" (the album card's line). Artists: "Artist".
    Playlists: "N tracks".
- **Selected row:** the menu highlight (`--pill`) and, at the right end, what Enter does: "Play" on a track,
  "Open" on the rest. The first row is selected when results come.
- **Last row:** after a hairline (margin 8 12), a 40px Tile-fill tile with a 20px magnifier and "Show all results".
  It opens the Search page with the typed text.
- **Just opened:** the field row alone. Recommendation: web shows nothing more, since it has no recent searches.
  Desktop shows its recent searches under the field (the "Recent searches" rows, ten at most), so the panel and the
  Search page share one list there.
- **Loading:** after 300 ms with no answer for the current text, the 22px spinner at the field row's right end.
  The rows for the older text stay until the new answer comes.
- **No results:** under the hairline, centred, padding 32 24, gap 8: "No results for “term”" 17/22 600 and
  "Check the spelling, or try an artist, album or track name." 15/22 secondary.
- **Error:** the same block with the server's message (or "Couldn’t reach the server.") 15/22 secondary and a
  small glass "Try again" pill.
- **Sidebar hint:** the sidebar's Search field shows "Ctrl K" (macOS "⌘K") at its right end, 13/18 secondary, in
  the app font. It hides while the field has focus or text. The rail (834) and narrow widths show no hint.
- **Phone width (<768):** nothing changes. The keys do nothing there.

## Behaviour (after approval)

- **Keys:** a `keydown` listener on `window` in the capture phase: Ctrl+K (macOS: ⌘K, `metaKey`), no Alt or Shift,
  `preventDefault()` so the browser's own Ctrl+K never runs. It works while a text field has focus. The same keys
  close the panel. It opens only inside the signed-in shell (the component mounts in `Shell`), only at 768 and
  wider, and not while another `dialog[open]` or a menu (MenuHost) is open.
- **Open:** remember `document.activeElement`, show the modal dialog, focus the field. The text starts empty each
  time. The panel keeps its own text: `searchTextAtom`, the URL and the Search page don't change.
- **Search:** debounce 150 ms, then `GET /api/search?query=…&type=All&limit=24` through `useQuery` (with `keepPreviousData`, so the older rows stay) and its own
  key (`keys.quickSearch(q)`), so an answer only shows for the text it was asked for. A late answer for older text
  lands in the cache under its own key and never replaces newer rows. Playlists come from `usePlaylists()` (the
  sidebar's list), filtered by name with a case-insensitive "contains".
- **Keyboard:** Up and Down move the selection (they stop at the ends) and keep the row in view. Enter picks.
  Esc closes (the dialog's `cancel`). Tab stays inside: the field is the only tab stop (rows use
  `aria-activedescendant`); in the error state Try again is the second one. Space types a space.
- **Enter waits for the current text** (the user's addition): the rows of the older text stay until the new answer
  comes, so Enter never picks from them. When the answer for the current text isn't there yet, the Enter is
  remembered and the first row is picked when the answer arrives. Typing again, moving the selection or closing the
  panel cancels it. With no results or an error, nothing is picked. The Enter that ends an input method's
  composition (`isComposing`) is ignored. This rule is written in "Quick search", since Desktop follows it.
- **Mouse:** moving over a row selects it; a click picks it. A click on the scrim closes.
- **Pick:** a track plays alone: `engine.playTracks([t], 0, { kind: 'search', id: q })`, and the page stays. An
  album, artist or playlist navigates to its page. "Show all results" navigates to `/search?q=…`. The panel closes.
  The same rule as the Top result (task 416).
- **Close:** the dialog closes and focus goes back to the remembered element (when it is still in the page).
  Nothing else changes: no navigation, no scroll, the music goes on.
- **Screen readers:** the dialog is named "Quick search". The field is a `combobox` with `aria-expanded`,
  `aria-controls` and `aria-activedescendant`. The list is a `listbox` named "Results" with one `group` per header
  and `option` rows with `aria-selected`. No results and errors are a `status` and an `alert`.
- **Commands:** none (no Shuffle or Settings). Quick search only.

## Copy

New lines (— → after):
- — → "Search" (field placeholder; the panel's accessible name "Quick search")
- — → "Top result", "Tracks", "Albums", "Artists", "Playlists" (group headers)
- — → "Track · <artist>", "Album · <artist>", "Artist", "N tracks" / "1 track" (second lines)
- — → "Play", "Open" (the selected row's action)
- — → "Show all results"
- — → "No results for “term”", "Check the spelling, or try an artist, album or track name." (as on the Search page)
- — → "Couldn’t reach the server.", "Try again" (as on pages)
- — → "Ctrl K" / "⌘K" (sidebar hint)
- — → "Results" (listbox name), "Searching" (spinner name)

## Files

- `src/clients/Coral.Web/src/ui/QuickSearch.tsx` (new): the panel, then the keys, search and picking.
- `src/clients/Coral.Web/src/state/quickSearch.ts` (new): the open atom, the row types and the key label, so the
  component files only export components.
- `src/clients/Coral.Web/src/index.css`: the "Quick search" block and the sidebar hint.
- `src/clients/Coral.Web/src/ui/SearchField.tsx`: the `hint` prop and the key label.
- `src/clients/Coral.Web/src/ui/Shell.tsx`: the sidebar field gets `hint`.
- `src/clients/Coral.Web/src/App.tsx`: mounts `<QuickSearch />` in the shell.
- `src/clients/Coral.Web/src/api/queries.ts`: `keys.quickSearch(q)` under `library` (so a scan refreshes it).
- `src/clients/Coral.Web/e2e/quick-search.spec.ts` (new) and `e2e/mock-api.ts` (a second playlist if needed, a
  way to hold one search answer for the late-answer test).
- `docs/design/web/README.md`: a new "Quick search" section under Components, for web and desktop, with the
  approved rules above. Desktop's part: the same panel, the menu surface as its other menus, its recent searches
  in the empty panel, and the keys Ctrl+K / ⌘K.

## Tests

`e2e/quick-search.spec.ts` (mocked API; desktop size only where the phone has no keys, the phone checks that the
keys do nothing):
1. Ctrl+K (⌘K on macOS runners via `ControlOrMeta+k`) opens it from a page; Ctrl+K and Esc close it. The page's URL
   and scroll stay.
2. Opens while the sidebar's Search field has focus, and the field's text and URL don't change.
3. Keyboard only: type, Down to a track, Enter: it plays (the player bar shows its title), the URL stays.
4. Keyboard only: pick an album, an artist and a playlist: each opens its page.
5. "Show all results": `/search?q=…`.
6. Fast typing with a late answer: the route holds the answer for the first text until the second has shown; the
   rows stay those of the last text.
7. No results: the message shows and there is no "Show all results".
8. Focus goes back to the element that had it (a card link, the sidebar field).
9. It doesn't open over a dialog (New playlist open) and Space types a space.
10. Enter before the answer: hold the answer for the new text, type, press Enter, release it, and the new top result
    is picked. Typing again cancels a waiting Enter.
11. An error shows Try again and Tab stays inside; the mouse selects and picks a row.

Run: `bun run e2e` in `src/clients/Coral.Web` (both sizes), and `CORAL_E2E=coral bun run e2e -g quick` against
the coral service. `bunx eslint .` for lint. Screenshots with real music (the coral service) go on the task.

## Open questions

- Assumed: the keys do nothing below 768, since phones have no keyboard and the panel is not drawn for that width.
- Assumed: the text starts empty on each open (Spotlight keeps the last text; Coral does not, so it stays simple).
- For approval: the empty panel (field only on web; recent searches on desktop) and the sidebar hint.
