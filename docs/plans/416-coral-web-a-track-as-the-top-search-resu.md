# 416 Coral.Web: a track as the top search result plays

## Goal

When the Top result in Search is a track, a click plays that track, as on iOS
(`open(_ top:)` in `src/clients/Coral.iOS/Coral/UI/SearchView.swift` calls
`player.play(tracks: [t], from: "Search")`). Today web opens the track's album.
Artists and albums still open their page.

## What changes

`src/clients/Coral.Web/src/pages/Search.tsx`, `TopResult`:
- The track case becomes a `<button type="button" className="top-result">` in place of the `Link` to the album.
- `onClick` calls `engine.playTracks([t], 0, { kind: 'search', id: q })`: that one track, the same `search`
  context as the track rows. `TopResult` gets `q` as a prop. No navigation, so the URL stays on Search.
- `aria-label="Top result: <title>, Track"` (the label iOS uses). The inner cover keeps its alt but is hidden
  from the button's name by the label.
- A native button, so Enter and Space work with no extra code.
- Artist and album cases stay `Link`s, unchanged.
- No Play button is added. The comment "Top result has no Play button (iOS rule)" stays.

`src/clients/Coral.Web/src/index.css`, `.top-result`:
- A `button` resets font, colour, border, background and padding already (line 81). The card needs
  `width: 100%` and `text-align: left` so the button fills the column and lays out like the link.
  Only if the screenshots show a difference; the goal is a pixel-equal card.

`docs/design/web/README.md`, "Search": add one line under the Top result card line:
- — → "Top result: a track plays. An artist or album opens its page." (web and desktop)

`docs/design/web/README.md`, "Recent searches" (the "What adds" bullet), so the two rules agree:
- "A track Top result opens its album, so the album is added." → "Playing a track Top result adds the track."
  Task 417 (desktop) is not to edit the rule, so this task fixes it. Only the doc changes here; desktop code is 417's.

Copy: the only new user-facing text is the accessible label "Top result: <title>, Track" (taken from iOS).

## Files

- `src/clients/Coral.Web/src/pages/Search.tsx`
- `src/clients/Coral.Web/src/index.css` (only if needed for the button to look the same)
- `src/clients/Coral.Web/e2e/search.spec.ts`
- `docs/design/web/README.md`

## Testing

New e2e test in `e2e/search.spec.ts` (runs at phone 390x844 and desktop 1280x800), on the mock library:
- Artist: search "tidal" → the Top result link opens `/artists/<id>`.
- Album: search "salt" → the Top result link opens `/albums/<id>`.
- Track: search "low tide 2" (no album or artist matches, so the mock's top result is the track) → the
  button named "Top result: Low Tide 2, Track" is there. Click it: the player shows Pause and the track
  title, and the URL is still `/search?q=…`. Also focus it and press Enter, and Space, to check the keys.
- Run `bun run e2e` (all tests) and `bunx eslint .`.

Screenshots: Top result card for a track before (main) and after, at desktop and phone size, against the
coral service with `bun dev` and `playwright-cli`. Compare the two by eye and with a pixel diff.

## Open questions

- With `CORAL_E2E=coral` the terms differ. I will look up a real artist, album and track term on the coral
  service; if no term gives a track Top result, the track part is skipped in real mode.
- Web has no recent searches, so nothing is remembered on play.
