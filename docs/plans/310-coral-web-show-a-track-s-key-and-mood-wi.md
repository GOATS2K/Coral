# 310 Coral.Web: show a track's key and mood, with a setting for the key notation

## Goal

#289 added `key` (`camelot`, `name`, `source`: `Tag` or `Estimated`) and `mood` (`aggressive`, `relaxed`,
`happy`, 0 to 1) to `TrackDto` and `SimpleTrackDto`. Coral.Web shows the key on track rows, in the notation the
user picks in Settings. Every track list already loads these DTOs, so there is no extra request per track.

## Design (built in code on this branch, screenshots on the task)

### Setting: Key notation

- Settings › App gets a third row, after Streaming quality: piano keys icon, "Key notation", the value and ⌄.
  It opens a menu as Streaming quality does, at every width:
  - "Camelot" with the example "8A" on the right
  - "Traditional" with the example "A minor" on the right
- **Recommended default: Camelot.** It is short, so it fits the column at every width. The people who look at a
  key are mostly DJs, and DJ tools (Serato, Mixed In Key, rekordbox) mix by the Camelot wheel. The neighbours of
  8A are 7A, 9A and 8B, which is easy to read in a list. Anyone who prefers note names switches once.
- Stored like Appearance and Streaming quality: `atomWithStorage('coral.keyNotation', 'camelot')` in
  `src/state/atoms.ts`, so in this browser's localStorage. **It does not follow the user to other devices.**
  Every row reads the one atom, so a change redraws every key on screen at once.

### Where the key shows

Two options:

- **A (recommended, built): a Key column in track rows on wide screens (768 and up).** Between the title and the
  duration, 13px secondary, tabular, left aligned, 48 wide for Camelot and 80 wide for Traditional. Every list
  that uses `TrackRow` gets it: album, playlist, search, favourites, tracks, recently played, artist, Queue,
  More like this. The Up next panel (360 wide) leaves it out. There is no column header, as track lists have
  none. Hovering the cell for 500 ms shows the app's tooltip (the player title tooltip's look and timing, `.tip`):
  "Key 8A" or "Estimated key 8A".
- **Screen readers:** the row's label is the title, so the key goes into the row's description, before the menu hint:
  "Key 8A. Actions: Shift+F10" or "Estimated key 8A. Actions: Shift+F10". The visible "≈ 8A" is `aria-hidden`.
  A row with no key keeps "Actions: Shift+F10".
- B: the key only in the track's ··· menu, as a detail line. Less clutter, but a user can't scan a list for
  keys, which is what a DJ does.

**Narrow (<768):** the rows leave the key out. They are already full with title, artist, duration and ···.

### States

- **No key:** an empty cell. The column keeps its width, so durations stay aligned.
- **Estimated key:** "≈ 8A" / "≈ A minor". The tooltip and screen readers say "Estimated key 8A".
- **No mood:** nothing shows, since mood shows nowhere (below).

### Mood

**Stays out for now.** Three scores per row is too much, and one score alone (for example "Happy 0.7") means
little to a reader. Mood is used inside recommendations (#289's gate). A later mood radio can bring a design for it.

### Copy (before → after)

- — → "Key notation" (Settings row and menu label)
- — → "Camelot", "8A" (menu item and example)
- — → "Traditional", "A minor" (menu item and example)
- — → "Key 8A" (tooltip and the row's screen reader description; the key in the chosen notation)
- — → "Estimated key 8A" (the same, for an estimated key)

The key names themselves ("A minor", "Db major") come from the server (`MusicalKeyNames.cs`), so every app shows
the same text.

## Files

- `src/state/atoms.ts`: `KeyNotation`, `keyNotationAtom`. (design: done)
- `src/lib/musicalKey.ts`: `keyText(track, notation)`, with "≈ " for an estimated key. (design: done)
- `src/ui/Tip.tsx`: `HoverTip`, the title tooltip's 500 ms hover and `.tip` look for any element. (design: done)
  The player's `PlayingFromTitle` keeps its own copy, since it also shows at once on keyboard focus.
- `src/ui/TrackRow.tsx`: the `.k` cell with `HoverTip`, and the key in the row's `aria-description`. (design: done)
- `src/index.css`: `.tr .k` widths, shown from 768, hidden in `.np`, wash colour. (design: done)
- `src/ui/icons.tsx`: `PianoKeys`. (design: done)
- `src/pages/Settings.tsx`: the Key notation row and menu. (design: done)
- `docs/design/web/README.md`: Track rows (the Key column and its states) and Settings › App (the row). After approval.
- `e2e/mock-api.ts` and `e2e/key.spec.ts`: tests. After approval.

## Tests (after approval)

- `mock-api.ts`: give the fake album's tracks a tag key, an estimated key and no key.
- `e2e/key.spec.ts`, on phone and desktop:
  - Desktop: the album shows "8A", "≈ …" and an empty cell. Choose Settings › Key notation › Traditional, go back:
    the same rows show "A minor". Reload: still Traditional.
  - Phone: the key cell is hidden. The setting opens its menu and is kept after a reload.
  - A track with no key: the row still shows its title and duration, and the key cell is empty.
  - The rows' `aria-description` reads "Key 8A. …", "Estimated key …. …", and only "Actions: Shift+F10" with no key.
- `bunx eslint .` and `bun run e2e`.

## For Coral.Desktop and Coral.iOS (their own tasks)

- The same setting name, values, examples and default (Camelot), stored per device.
- Desktop: the same Key column on track rows, the same widths and states. iOS: a narrow layout, so no key on rows.
  iOS could show it on Now playing or in the track menu: that needs its own design.
- "≈" for an estimated key, with "Estimated key 8A" in the tooltip and for screen readers. No mood.

## Open questions

1. Camelot as the default: OK, or Traditional?
2. Option A (column) or B (menu only)?
3. Should the key show anywhere on phones, for example under the title on Now playing? This plan leaves it out.
4. Should the setting follow the user to other devices? That needs a server setting, which doesn't exist yet. This
   plan keeps it per browser, like Appearance.

Design screenshots used a throwaway proxy in front of the coral service that adds fake keys, since its tracks have
none yet.
