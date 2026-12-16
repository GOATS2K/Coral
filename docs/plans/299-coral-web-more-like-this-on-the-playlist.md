# 299: Coral.Web: More like this on the playlist page

## Goal

The web playlist page shows "More like this" under its tracks, as Coral.Desktop does since #98 and as the design
README describes under "Playlist page" > "More like this". It reads `GET /api/playlists/{playlistId}/recommendations`
(already in `src/api/schema.d.ts`; no server change).

#298 (React Query) is not merged, so the data uses `useLoad`, and the change stays small.

## What the user sees

- Under the track list, 48 above (the list's own margin): "More like this" (22/700) with a 36px glass refresh
  circle on the right ("New recommendations", 18px glyph). The header row centres its items.
- Rows: the playlist's 52px rows (40px cover, title, artists, duration), then a 32px glass + circle (16px glyph,
  "Add <title> to this playlist"). Once added it is an accent circle with ✓ ("<title> added"): `--accent-ink`
  dark, white light. It stays ✓ until refresh.
- 10 rows, then the Show more pill (+10, up to 50).
- No suggestions: "Coral hasn’t analysed these tracks yet." (15 secondary).
- Hidden for an empty playlist (the empty page has no section), while offline, while it loads, and when the request
  fails. The playlist never waits for it.
- Phone (below 768): rows keep their ··· after the + circle. Wide screens use right-click, Shift+F10 or the Menu key.

### Click behaviour

| List | Click | Double-click | Cover | Enter | What plays |
|---|---|---|---|---|---|
| Playlist rows (today) | nothing | plays | plays | plays | the playlist from that row |
| Up next › More like this (today) | nothing | plays | plays | plays | the track as an interlude, the queue carries on |
| Playlist › More like this (new) | plays | plays (from the first click) | plays | plays | that one track as a new queue, as Desktop and iOS |

The new list follows the README ("Click plays the track"): one click on the row plays it. A click on the + circle,
the ··· or an artist link does only that. It plays with no context (`playTracks([t], 0, null)`), so "Playing from"
shows the album. Desktop sends hub context Other named after the playlist; the web has no "other" kind, and adding
one changes the hub mapping, so this stays out.

## How it behaves (as Coral.Desktop)

- **Load:** once per visit of a playlist with tracks. Its own `useLoad`, keyed on the playlist id. Adding a track
  reloads the playlist only, so the list and its ✓ rows stay.
- **Refresh:** asks again. ✓ rows go and the list is back to 10. The old rows stay on screen until the answer comes
  (useLoad keeps data during a reload).
- **+:** the row turns ✓ at once. `POST /api/playlists/{id}/tracks` with the track, then the playlist reloads (the new
  row shows at the end of the track list) and the sidebar playlists refresh (`refreshPlaylists`). On a failure the
  row turns back to + and a toast shows. A second click on ✓ does nothing.
- **No scroll jump:** the new row above pushes the section down by 52px. Before the playlist re-renders, the page
  keeps the clicked + circle's top; after it (`useLayoutEffect`), it moves the scroll pane by the difference.
  Chrome's scroll anchoring may already do this; Safari has none, so the code does it either way and turns anchoring
  off for the pane while it does.
- **Hidden from recommendations:** the list leaves out every id in `excludedTrackIdsAtom`, so a track hidden from
  its ··· menu leaves at once (and comes back on Undo).
- **Playing row:** a suggestion that is playing shows the bars on its cover, as other rows do.

## Keyboard and screen reader

- The section is a `<section>` labelled by its h2. Rows are `role="listitem"` in a `role="list"`, labelled by the
  title, with "Actions: Shift+F10" (as TrackRow does today).
- Refresh: `aria-label` and tooltip "New recommendations".
- +: `aria-label` and tooltip "Add <title> to this playlist", then "<title> added". Focus stays on the button.
- Enter on a row plays it. Tab reaches the + circle in each row.

## Copy (before → after)

- — → "More like this" (section heading, as Desktop)
- — → "New recommendations" (refresh label)
- — → "Add <title> to this playlist" (+ label)
- — → "<title> added" (✓ label)
- — → "Show more"
- — → "Coral hasn’t analysed these tracks yet."
- — → "Can’t add to playlist. Try again." (toast when + fails)
- README "**More like this** (desktop):" → "**More like this**:" and "Click plays the track." → "A click plays the
  track (on the web too, where other rows play on a double-click)."

## Files

- `src/clients/Coral.Web/src/pages/Library.tsx`: `PlaylistMoreLikeThis` under the playlist's `TrackList`
  (load, refresh, Show more, add, hidden filter, scroll keep).
- `src/clients/Coral.Web/src/ui/TrackRow.tsx`: `trail` (content after the duration) and `clickToPlay`.
- `src/clients/Coral.Web/src/ui/icons.tsx`: `Refresh` (the Desktop glyph).
- `src/clients/Coral.Web/src/index.css`: `.recs` and `.rec-add` styles.
- `src/clients/Coral.Web/src/lib/menus.tsx`: export `refreshPlaylists` if it is not exported yet.
- `src/clients/Coral.Web/e2e/mock-api.ts`: a playlist, its recommendations, and the add route.
- `src/clients/Coral.Web/e2e/playlist-more-like-this.spec.ts`: the new test.
- `docs/design/web/README.md`: the section covers the web too.

## Tests

Playwright, mocked API, phone and desktop sizes, no sleeps (`expect` that retries):
1. Rows show: 10 rows, the heading and the refresh button.
2. + adds: the POST is sent with the track id, the button turns to "<title> added", the track shows in the list
   above, and the pane's scrollTop is the same as before (±1px) at desktop size.
3. Refresh asks again: a second GET, and the ✓ row is + again.
4. Show more: 20 rows, then up to 50, then no pill.
5. Empty answer: "Coral hasn’t analysed these tracks yet."
6. Empty playlist: no "More like this" heading, and no recommendations request.
7. A slow recommendations answer (held route): the playlist tracks show before it.

Then `bunx eslint .` and screenshots against the coral service.

## Open questions

- One click plays only in this list. Should Up next's More like this move to one click too? This plan leaves it.
- Playing a suggestion sends no "Playing from" context. Desktop names the playlist (hub Other). Is that fine?
