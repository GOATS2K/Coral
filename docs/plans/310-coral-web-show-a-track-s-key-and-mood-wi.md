# 310 Coral.Web: show a track's key and mood, with a setting for the key notation

## Goal

#289 added `key` (`camelot`, `name`, `source`: `Tag` or `Estimated`) and `mood` (`aggressive`, `relaxed`,
`happy`, 0 to 1) to `TrackDto` and `SimpleTrackDto`. Coral.Web shows:
- the key and BPM as columns on wide track rows, each turned on in Settings (both off by default),
- key, BPM and mood in a Track details dialog from every track's ··· menu,
- the key in the notation the user picks in Settings.

Every track list already loads these DTOs, so there is no extra request per track.

## User's changes after the first design

1. Users can hide keys completely in Settings.
2. BPM shows on the same row as the key, and can be turned off in Settings.
3. A track's ··· menu has an item that opens a dialog with key, BPM and the mood scores.
4. Key and BPM on rows are off by default.

## Missing from the API: BPM

The DTOs have no BPM. #289 stores it on the track (`Track.Bpm`, `double?`, from the `BPM` / `TBPM` tag; it is not
estimated). This task adds one nullable field to both DTOs, in the same style as `Key` and `Mood`:
- `src/lib/Coral.Dto/Models/TrackDto.cs` and `SimpleTrackDto.cs`: `public double? Bpm { get; init; }`.
- `Mapping/DtoMapper.cs` and the projections that fill `Key` and `Mood`: map `Track.Bpm`, in the same query.
- Rebuild `openapi.json` (`dotnet build src/server/Coral.Api -p:SkipEssentiaBuild=true -p:SkipFrontendBuild=true`),
  then `bun generate-client`. Desktop's `Models.g.cs` and iOS's generated client get the field in their own tasks.
- `tests/lib/Coral.Dto.Tests` `TrackKeyAndMoodTests`: a track with and without BPM, through both DTOs.
- Only an added nullable field, so older clients keep working. Until then the design reads `bpm` through a small
  cast in `trackBpm` (`src/lib/musicalKey.ts`), which goes away with the regenerated client.

## Design (built in code on this branch, screenshots on the task; approved by the user)

The user approved every screen below, with the X close button on Track details. The build wires this UI code as it is.

### Settings: a "Key and BPM" group

After App, before About, a card with three rows and no icons:
- "Show key": a switch. Off by default.
- "Key notation": the value and ⌄. A menu as Streaming quality's, at every width:
  - "Camelot" with the example "8A" on the right
  - "Traditional" with the example "A minor" on the right
- "Show BPM": a switch. Off by default.

The notation also sets the order in Track details, so its row stays active when Show key is off.

**Default notation: Camelot.** It is short, so it fits the column. The people who turn keys on are mostly DJs, and DJ
tools (Serato, Mixed In Key, rekordbox) mix by the Camelot wheel. Anyone who prefers note names switches once.

**Storage:** like Appearance and Streaming quality, `atomWithStorage` in `src/state/atoms.ts`:
`coral.showKey` (false), `coral.keyNotation` ('camelot'), `coral.showBpm` (false). In this browser's localStorage,
so they stay on this browser for now. The user wants them to follow the user to other devices, in a
later task (it needs a server setting, which doesn't exist yet). Keep the three keys and values as they are, so that
task can move them to the server as they are. Every row reads the same atoms, so a change redraws every row
on screen at once.

### Track rows: Key and BPM columns (wide screens)

- Shown at 768 and up, each only when its switch is on. Between the title and the duration: the key (13px secondary,
  tabular, left aligned, 48 wide for Camelot, 80 for Traditional), then BPM ("174 BPM", right aligned, 64 wide).
- Every list that uses `TrackRow` gets them: album, playlist, search, favourites, tracks, recently played, artist,
  Queue, More like this. The Up next panel (360 wide) leaves them out. No column header, as track lists have none.
- Hovering the key for 500 ms shows the app's tooltip (`HoverTip`, the player title tooltip's look and timing):
  "Key 8A" or "Estimated key 8A".
- **Screen readers:** the row's label is the title, so the shown values go into the row's description, before the
  menu hint: "Key 8A. 174 BPM. Actions: Shift+F10". The visible cells are `aria-hidden`.
- **Narrow (<768):** the rows leave both out. They are already full with title, artist, duration and ···. Phone users
  see key, BPM and mood in Track details.

### Track details dialog

- A "Track details" item (piano keys icon) in the ··· / right-click menu of every track row (`trackMenu`), Queue
  rows (`queueMenu`) and the player bar's ··· (`playerMenu`). On rows it sits in its own group before
  "Don’t recommend this track".
- The shared 420 dialog, titled "Track details", with no buttons at the bottom. A 32px close circle (the glass
  pill circle, the `Close` glyph 16px in the text colour, `aria-label` "Close") sits at the top right, centred on
  the title's line. Esc, the X and a click outside close it. Focus starts on the X.
  - The X shows the app's keyboard focus ring (`:focus-visible`, 2px accent, offset 2; the design rules' "Focus")
    only when the dialog was opened from the keyboard (Shift+F10, then Track details). Opened with a mouse or a tap,
    focus is still on the X and there is no ring. The ring stays for keyboard users.
  - The task's Track details screenshots were taken again, opened with the mouse (wide) and a tap (phone), so they
    show no ring.
  `Dialog` gets an `onClose` option: it shows the X and drops the button row. Below 768 it follows the narrow
  dialog layout. The design on this branch draws the X, and its screenshots (wide and narrow, light and dark) are on
  the task and approved.
- Content:
  - A 48px cover (r6), the title 15/600 and the artists 13 secondary.
  - A grouped list (the Pill fill, r12, 44px rows, hairlines): "Key" with "8A · A minor" (the chosen notation
    first), "BPM" with "174". Values 15px secondary, tabular.
  - "Mood" (13/600 secondary label), then the same list: "Aggressive", "Relaxed", "Happy", each with a 120px meter
    (6 tall, the Track fill, the Accent fill for the value) and the score as a percent ("42%"), 40 wide.
- The dialog shows the values whether or not the row switches are on.

### States

- **No key:** the row's key cell is empty (the column keeps its width). Track details: "Key: Unknown".
- **No BPM:** the same. Track details: "BPM: Unknown".
- **Estimated key:** "≈ 8A" / "≈ A minor" on rows; tooltip and screen readers "Estimated key 8A". Track details
  shows "≈ 8A · A minor" and the note "≈ Estimated by Coral." under the list.
- **No mood:** Track details shows "Not analysed yet." under the Mood label. Mood never shows on rows.

### Copy (before → after)

- — → "Key and BPM" (Settings group)
- — → "Show key" (switch)
- — → "Key notation" (Settings row and menu label)
- — → "Camelot", "8A" (menu item and example)
- — → "Traditional", "A minor" (menu item and example)
- — → "Show BPM" (switch)
- — → "174 BPM" (row cell and screen reader description)
- — → "Key 8A" (tooltip and screen reader description; the key in the chosen notation)
- — → "Estimated key 8A" (the same, for an estimated key)
- — → "Track details" (menu item and dialog title)
- — → "Key", "BPM", "Mood", "Aggressive", "Relaxed", "Happy" (dialog labels)
- — → "Unknown" (no key or no BPM)
- — → "≈ Estimated by Coral." (dialog note)
- — → "Not analysed yet." (no mood)
- — → "Close" (the X's accessible label)

The key names ("A minor", "Db major") come from the server (`MusicalKeyNames.cs`), so every app shows the same text.

## Files

Web (design done on this branch, wired after approval):
- `src/state/atoms.ts`: `KeyNotation`, `keyNotationAtom`, `showKeyAtom`, `showBpmAtom`.
- `src/state/dialog.ts`: `trackDetailsAtom`, `openTrackDetails`.
- `src/lib/musicalKey.ts`: `keyText(track, notation)` ("≈ " for an estimated key) and `trackBpm(track)`.
- `src/ui/Tip.tsx`: `HoverTip`, the title tooltip's 500 ms hover and `.tip` look. The player's `PlayingFromTitle`
  keeps its own copy, since it also shows at once on keyboard focus.
- `src/ui/TrackRow.tsx`: the `.k` and `.bpm` cells and the row's `aria-description`.
- `src/ui/TrackDetails.tsx`: the dialog, mounted in `src/App.tsx` next to `PlaylistDialogs`.
- `src/ui/Dialog.tsx`: `onClose` (the X in a `.dlg-head` row with the title, no button row).
- `src/lib/menus.tsx`: the "Track details" item in `trackMenu`, `queueMenu` and `playerMenu`.
- `src/ui/icons.tsx`: `PianoKeys`.
- `src/pages/Settings.tsx`: the Key and BPM group, `Toggle` row.
- `src/index.css`: `.tr .k`, `.tr .bpm`, `.td-*`.
- `src/api/schema.d.ts`: regenerated with `bpm`.
- `docs/design/web/README.md`: Track rows (the Key and BPM columns and states), Settings (Key and BPM group),
  Track details dialog.

Server: the BPM field above.

Tests: `e2e/mock-api.ts`, `e2e/key-bpm.spec.ts`, `tests/lib/Coral.Dto.Tests`.

## Tests (after approval)

- `mock-api.ts`: the fake album's tracks get a tag key with BPM and mood, an estimated key with no mood, and one
  with no key, BPM or mood.
- `e2e/key-bpm.spec.ts`, on phone and desktop:
  - Default: no key or BPM cell on any row, and both switches are off.
  - Desktop: turn on Show key and Show BPM. The album shows "8A", "≈ …", "… BPM" and empty cells. Choose Key
    notation › Traditional: the same rows show "A minor". Reload: the switches and Traditional are kept.
  - Turn Show key off: no key cell. Turn Show BPM off: no BPM cell.
  - Phone: the cells stay hidden with both on.
  - Track details from a row's menu: shows key in both notations, BPM and the three percents. For the bare track:
    "Unknown" twice and "Not analysed yet.". The X (and Esc) closes it. Focus is on the X when it opens. Opened with a click, the X has no
    focus ring (it doesn't match `:focus-visible`).
  - A track with no key: the row still shows its title and duration.
  - The rows' `aria-description` has "Key 8A", "Estimated key …" and "… BPM" only while each switch is on.
- `dotnet test tests/lib/Coral.Dto.Tests`, `bunx eslint .` and `bun run e2e`.

## For Coral.Desktop and Coral.iOS (their own tasks)

- The same Settings group, names, defaults (both off, Camelot) and examples, stored per device until the later
  server setting.
- Desktop: the same Key and BPM columns on track rows, the same widths, states and tooltip.
- Both: the "Track details" menu item and dialog (iOS: a sheet with the same rows and a close X).
- iOS rows are narrow, so no columns there.
- "≈" for an estimated key, "Estimated key 8A" for screen readers.

## Later (out of scope)

- Settings that follow the user to other devices: the three Key and BPM settings move to a per-user server
  setting, on web, Desktop and iOS. The user wants this, in its own task.

Design screenshots used a throwaway proxy in front of the coral service that adds fake keys, BPM and mood, since its
tracks have none yet.

## Build notes

- Built as planned. `Bpm` is on both DTOs (`openapi.json` and `schema.d.ts` regenerated); `trackBpm` reads `track.bpm`.
- `e2e/key-bpm.spec.ts` opens menus with a retry: on the phone size, Playwright's scroll into view can reach
  `MenuHost` after the menu opened, and a scroll closes an open menu. Streaming quality's menu behaves the same; this
  task does not change `MenuHost`.
- `docs/design/web/README.md`: the Key and BPM columns (Track rows), the Key and BPM card (Settings) and Track details
  (Dialogs).
