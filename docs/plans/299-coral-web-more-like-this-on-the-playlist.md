# 299: Coral.Web: More like this on the playlist page

## Goal

The web playlist page shows "More like this" under its tracks, as Coral.Desktop does since #98 and as the design
README describes under "Playlist page" > "More like this". It reads `GET /api/playlists/{playlistId}/recommendations`
(already in `src/api/schema.d.ts`; no server change).

#298 (React Query) is not merged, so the data uses `useLoad`, and the change stays small.

#303 is merged into this branch. Its add path is the one this task uses: `playlistChanged()` bumps
`playlistsVersionAtom`, the open playlist page loads itself again (the old one stays until the answer comes), the
sidebar refreshes, and Add to playlist shows "Added to <name>" with Undo.

## Design step (before the build)

The section is drawn in code with the real styles (`.recs`, `.rec-add`, TrackRow's `trail` and `clickToPlay`) and
real music from the coral service, and committed with this plan. In that commit + only turns the row to ✓; nothing
else is wired. Screenshots, each with its before shot from main where the screen exists there:

1. Playlist page at 1280, dark and light, first row added (✓).
2. The same at 834, dark and light.
3. The same at 390 (phone), dark and light, rows keep their ···.
4. The empty line at 1280 (dark and light), 834 and 390.

The click table below is the board for the click behaviour. The screenshots stay on the kiruna task and never go in
the repo. **Approval point:** the user approves these screenshots and the click behaviour. Only then are adding,
the hidden filter, the scroll keep, the README and the tests built.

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
- **+:** the row turns ✓ at once. It goes through #303's add path: `menus.tsx`'s `addToPlaylist` is split so the
  page can call it with the track (exported as `addTracksToPlaylist(playlistId, name, tracks, onUndo?)`). That POSTs,
  calls `playlistChanged()` (the page and the sidebar load again, the new row shows at the end of the track list) and
  shows #303's toast "Added to <name>" with Undo. Undo takes the entry out, and `onUndo` turns the row back to +.
  On a failure the row turns back to + and the error is logged, as #303's menu add does. A second click on ✓ does
  nothing. The page no longer calls reload or `refreshPlaylists` itself.
- **No scroll jump:** #303 keeps the old playlist on screen during its reload, so the page does not blank. The new
  row still pushes the section down by 52px when the answer comes. Before that render the page keeps the clicked +
  circle's top; after it (`useLayoutEffect`), it moves the scroll pane by the difference. Chrome's scroll anchoring
  may do this already; Safari has none, so the code does it either way.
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
- "Added to <name>" with Undo: #303's toast, unchanged, now also after +.
- README "**More like this** (desktop):" → "**More like this**:"
- README "**More like this** (desktop): … Hidden for an empty playlist and offline." → "**More like this**: … Hidden for
  an empty playlist and offline. It shows when its list arrives. The playlist never waits for it."
- README "Click plays the track." → "A click plays the track."
- README — → "Other track rows on the web play on a double-click or a click on the cover."
- README — → "Keyboard: Enter plays the row. Shift+F10 or the Menu key opens the track menu. Tab reaches the + circle."
- README — → "Below 768px, rows keep their ··· after the + circle."
- README — → "Adding puts the track at the end of the list above. The + circle stays where it is on screen. On the web
  the toast reads "Added to <name>" with Undo. Undo turns ✓ back to +."
- README — → "Refresh loads a new list. ✓ rows go and the list is back to 10 rows."
- README — → "A track hidden from recommendations leaves the list at once."

## Files

- `src/clients/Coral.Web/src/pages/Library.tsx`: `PlaylistMoreLikeThis` under the playlist's `TrackList`
  (load, refresh, Show more, add, hidden filter, scroll keep).
- `src/clients/Coral.Web/src/ui/TrackRow.tsx`: `trail` (content after the duration) and `clickToPlay`.
- `src/clients/Coral.Web/src/ui/icons.tsx`: `Refresh` (the Desktop glyph).
- `src/clients/Coral.Web/src/index.css`: `.recs` and `.rec-add` styles.
- `src/clients/Coral.Web/src/lib/menus.tsx`: `addTracksToPlaylist` split out of #303's `addToPlaylist`, with `onUndo`.
- `src/clients/Coral.Web/e2e/mock-api.ts`: recommendations for #303's mocked "Night Drive" playlist (today it answers
  `[]`), with a way to answer empty or slow per test.
- `src/clients/Coral.Web/e2e/playlist-more-like-this.spec.ts`: the new test.
- `docs/design/web/README.md`: the section covers the web too.

## Tests

Playwright, mocked API, phone and desktop sizes, no sleeps (`expect` that retries):
1. Rows show: 10 rows, the heading and the refresh button.
2. + adds: the button turns to "<title> added", the toast "Added to Night Drive" shows, the track shows in the list
   above, and the + circle stays where it was on screen (±1px). Undo takes the entry out and the row is + again.
3. Refresh asks again: a second GET, and the ✓ row is + again.
4. Show more: 20 rows, then up to 50, then no pill.
5. Empty answer: "Coral hasn’t analysed these tracks yet."
6. Empty playlist: no "More like this" heading, and no recommendations request.
7. A slow recommendations answer (held route): the playlist tracks show before it.

Then #303's `e2e/playlist.spec.ts` and `toast.spec.ts` must still pass (they pass after the merge with the drawn
section: 10 passed, 2 skipped), `bunx eslint .`, and screenshots against the coral service.

## If #298 (React Query, PR #187) merges first

#298 is not on main when this is built, so the list uses `useLoad`. If #187 merges before this task, rebase onto main
and move it to #298's queries:
- Load the list with `useServer` under `['playlist-recommendations', id]`. That key does not start with
  `['playlist', id]`, so #303's add, which invalidates `['playlist', id]`, never matches it by prefix. The ✓ rows
  stay until refresh. Refresh refetches that key only.
- Read the hidden tracks from the `['excluded-tracks']` query in place of `excludedTrackIdsAtom`.
- Check the scroll keep against the playlist query's refetch: the anchor is taken at the click and applied when the
  track count changes, so it does not depend on who refetches.
- Test: after +, the recommendations request count stays the same (the + test checks this today) and the ✓ stays.

## Open questions

- One click plays only in this list. Should Up next's More like this move to one click too? This plan leaves it.
- Playing a suggestion sends no "Playing from" context. Desktop names the playlist (hub Other). Is that fine?
