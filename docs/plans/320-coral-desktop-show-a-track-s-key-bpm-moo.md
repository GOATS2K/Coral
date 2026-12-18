# 320 Coral.Desktop: show a track's key, BPM, mood, valence and energy, with the key notation setting

## Goal

Coral.Web shows a track's analysis (PR #194 / task 310: key and the notation setting, PR #195 / 314: BPM, PR #196 /
316: valence and energy). Coral.Desktop shows none of it. Bring the same data, copy and settings to Desktop:
- Settings › Key and BPM: "Show key" and "Show BPM" switches (off by default) and "Key notation" (Camelot by default).
- The Key and BPM columns on track rows.
- A Track details dialog from the track menus: key in both notations, BPM, and the mood scores with valence and energy.

Every track list already loads `SimpleTrackDto`, which carries `key`, `bpm`, `bpmSource`, `mood`, `valence` and
`energy`. So there is no extra request per track. Track details reads the track the list already has.

## Missing from the desktop models

The task said the generated models already have the fields. They have `Key` and `Mood` only. `Bpm`, `BpmSource`,
`Valence` and `Energy` are missing from `SimpleTrackDto` and `TrackDto`, and the `BpmSource` enum is missing. They are
added by hand to `Api/Models.g.cs` in the generator's place and format (running `generate-models.py` adds hundreds of
stale lines, see the known gap desktop-models-stale). The generator maps every OpenAPI `number` to `double`, so
`Valence` and `Energy` are `double?`.

## Design (built in code on this branch; screenshots on the task)

Desktop follows `docs/design/web/README.md` (it covers Desktop) and the same values as the web: Settings › Key and
BPM, Track rows › Key and BPM columns, Dialogs › Track details. What only Desktop does:

### Settings: "Key and BPM" group

After App, before About. A card with no icons, the Settings card and row styles:
- "Show key": a switch row. The whole 52px row is the click target and has the row hover.
- "Key notation": the value ("Camelot" / "Traditional") and ⌄. The app menu with the checkmark column, as Streaming
  quality: "Camelot" with "8A" on the right, "Traditional" with "A minor".
- "Show BPM": a switch row.

The switch is sized for a mouse, as desktop control sizes come from the platform: 40×24, r12, the Slider track fill
off and the brand coral on (the web's `--coral`), a 20px white knob. Keyboard focus shows a 2px ring, 2 out. It is a
styled `ToggleButton` (`ToggleButton.set` in `Views/Styles.axaml`), since Avalonia's `ToggleSwitch` template needs
parts this look does not have. Space toggles it, and screen readers hear a toggle named "Show key".

### Track rows: Key and BPM columns

- Album rows (numbered) and every row with a cover (`TrackCoverRow`: playlist, search, favourites, tracks, artist,
  Queue). The Up next panel and More like this in it leave them out, as on the web.
- Between the title and the duration, 13/18 secondary, tabular (the wash secondary on a wash), gap 16. Key: left
  aligned, 48 wide for Camelot, 80 for Traditional. BPM: "174 BPM", right aligned, 80 wide.
- Estimated: "≈ 8A", "≈ 174 BPM". No key or no BPM: an empty cell, so the columns line up. No column header.
- Hovering the key for 500 ms shows the app's tooltip: "Key 8A" or "Estimated key 8A".
- Desktop windows are never narrower than 1024, so the columns show whenever their switch is on.
- While both switches are off the rows keep no space for them, so they look as they do today.

### Track details

- "Track details" (piano keys glyph, the web's `PianoKeys`) in the track menu of every row (in the group with
  Analyse again and Don't recommend, first), Queue rows (the same menu), and the player bar's ··· (after the
  favourite item), as on the web.
- The 420 dialog at top 120 (the rule for desktop), titled "Track details", a 32px close circle, no button row. Esc,
  × or a click on the scrim closes it. Focus starts on ×.
- Head: 48px cover r6, title 15/600, artists 13 secondary.
- A list in the Pill fill, r12, 44px rows with hairlines: "Key" with "8A · A minor" (the chosen notation first),
  "BPM" with "174". Missing: "Unknown". Estimated: "≈ 8A · A minor", "≈ 174", and "≈ Estimated by Coral." under the
  list.
- "Mood", then Aggressive, Relaxed, Happy, Valence, Energy, each a 120×6 meter (the Slider track, the playing cover's
  accent fill) and the percent, 40 wide. Valence and energy show their place on the 1 to 9 scale, (v − 1) / 8,
  clamped. A row shows only when its value is known. None known: "Not analysed yet."

### States drawn

Tag key and BPM; estimated key and BPM; no key; no BPM; nothing analysed; Camelot and Traditional; the switches off
and on; the notation menu; the track menu; Track details full, estimated (no valence or energy) and not analysed.
Dark and light.

### Copy (before → after)

The same lines as the web; nothing new.
- — → "Key and BPM" (Settings group)
- — → "Show key", "Show BPM" (switch rows)
- — → "Key notation" (row), "Camelot" / "8A", "Traditional" / "A minor" (menu)
- — → "174 BPM", "≈ 174 BPM" (BPM cell)
- — → "8A", "≈ 8A", "A minor" (key cell)
- — → "Key 8A", "Estimated key 8A" (key tooltip and row description)
- — → "Estimated 174 BPM" (row description)
- — → "Track details" (menu item and dialog title)
- — → "Key", "BPM", "Mood", "Aggressive", "Relaxed", "Happy", "Valence", "Energy" (dialog labels)
- — → "Unknown", "≈ Estimated by Coral.", "Not analysed yet." (dialog)
- — → "Close" (the × tooltip and name)
- Design README, Analyse again: "On the web it follows Track details in that item's group, on track and Queue rows.
  Desktop has no Track details, so it opens the recommend group." → "It follows Track details in that item's group,
  on track and Queue rows."

## Settings storage, and other devices

Desktop keeps its display settings (appearance, streaming quality, sorts, Downloaded only) in `prefs.json` through
`PreferencesStore`. The three new settings go there too, as `ShowKey` (false), `ShowBpm` (false) and `KeyNotation`
(Camelot) on the `Preferences` record. They stay on this computer, as the web keeps them in each browser.

Should they follow the user to other devices? Yes, the user said so on task 310, in a later task: it needs a server
setting, which does not exist yet. This task keeps them per device, like the web, with the same names and values, so
that task can move both apps to the server at once.

## How it works

- `ShellViewModel.TrackInfo` (`TrackColumns`, an `ObservableObject`): `ShowKey`, `ShowBpm`, `Notation`, and `KeyWidth`
  / `Any` from them. One object for the whole window. Every row binds to it (`$parent[Window]...TrackInfo`), so a
  change redraws every row on screen at once. No per-row subscriptions, so rows never leak.
- On sign-in the shell fills `TrackInfo` from `Prefs`. A change saves `Prefs with { ... }` through `SavePrefs`, as
  Appearance does. All on the UI thread, no locks.
- `MusicalKey` (static): `KeyText`, `KeyLabel`, `Bpm`, `BpmText`, `BpmLabel`, `ScalePercent`. The same rules as the
  web's `src/lib/musicalKey.ts`.
- `Views/TrackCells.axaml`: the two cells, used by `TrackCoverRow` and the album page's row. The key text and tooltip
  are a `MultiBinding` of the track and the notation (`Converters.KeyText`, `KeyLabel`).
- Screen readers: the row's `AutomationProperties.HelpText` (today the `Button.tr` style's "Actions: Shift+F10")
  becomes "Key 8A. 174 BPM. Actions: Shift+F10" with the shown values, a `MultiBinding` in the row.
- `TrackDetailsDialog` (view model) built from the track, its album cover and the notation; `ShowTrackDetails(t)` on
  the shell sets it as the modal. Template in `Views/ModalLayer.axaml`.

## Files

- `src/clients/Coral.Desktop/Api/Models.g.cs`: `BpmSource`, and `Bpm`, `BpmSource`, `Valence`, `Energy` on both DTOs.
- `ViewModels/TrackAnalysis.cs` (new): `KeyNotation`, `NotationOption`, `TrackColumns`, `MusicalKey`, `DetailRow`,
  `MoodRow`, `TrackDetailsDialog`.
- `ViewModels/ShellViewModel.cs`: `TrackInfo`, loaded from and saved to `Prefs`.
- `Services/PreferencesStore.cs`: `ShowKey`, `ShowBpm`, `KeyNotation` on `Preferences`.
- `ViewModels/Settings.cs`: `NotationMenu()`.
- `ViewModels/Menus.cs`: "Track details" in `TrackMenu` and `PlayerBarMenu`, `ShowTrackDetails`.
- `Views/TrackCells.axaml(.cs)` (new), `Views/TrackCoverRow.axaml`, `Views/AlbumView.axaml`: the cells, the row
  description.
- `Views/SettingsView.axaml(.cs)`: the group and the notation menu.
- `Views/ModalLayer.axaml`: the Track details template.
- `Views/Styles.axaml`: `ToggleButton.set`, `Border.tdList`, `Border.tdRow`, `TextBlock.tdValue`.
- `Views/Controls/Converters.cs`: `KeyText`, `KeyLabel`, `BpmText`.
- `Theme/Icons.cs`: `PianoKeys`.
- `docs/design/web/README.md`: Desktop lines for the switch, the Settings storage (prefs.json) and Analyse again's
  place.

## Tests

`tests/clients/Coral.Desktop.Tests`:
- View-model tests (`TrackAnalysisTests`):
  - Notation switch: with two rows on screen, setting `TrackInfo.Notation` to Traditional changes both rows' key text
    ("8A" → "A minor", "≈ 3B" → "≈ Db major") and `KeyWidth` (48 → 80); picking it in `NotationMenu()` does the same,
    ticks it, and saves it to `prefs.json`; a new shell on the same store starts with it.
  - The switches: off by default; on, saved and loaded.
  - A track without analysis: empty key and BPM cells, no tooltip, no row description values; Track details reads
    "Unknown" for Key and BPM, has no estimate note and no mood rows (`HasMood` false).
  - Estimated values: "≈ 8A", "Estimated key 8A", "≈ 174 BPM", "Estimated 174 BPM"; Track details "≈ 8A · A minor"
    and the note.
  - Mood: percentages (0.18 → 18%), valence and energy on the 1 to 9 scale (5.8 → 60%, below 1 → 0%, above 9 →
    100%), a row only when known.
  - BPM rounding (173.6 → 174) and a zero BPM as unknown.
  - Menus: Track details in the row menu (before Analyse again) and the player bar menu; picking it opens the dialog
    with no API call.
  - Decoding: `TrackKeyAndMoodDecodeTests` gets `bpm`, `bpmSource`, `valence` and `energy`, and an older server
    without them.
- View renders (`TrackAnalysisViewTests`, on this branch now): Settings off and on, the notation menu, album rows
  in both notations, playlist rows, the key tooltip, the track menu, Track details full, estimated and not analysed,
  dark and light, saved with `CORAL_VIEW_OUT`. Asserts are added for the drawn texts and widths.
- A real-music check (`RealServerKeyBpmViewTests`) with `RealServer.SignIn()` on the coral service: the first Home
  album with analysed tracks, both columns on, then Track details. It returns at once without the service.
- Existing menu tests (`MenuTests`, `HiddenTracksTests`, `PlayerBarTests`) pin the menus, so they now list Track
  details.

## As built

- The settings are saved as `showKey`, `showBpm` and `keyNotation` (a number, as `appearance`) in `prefs.json`.
  An older `prefs.json` without them loads the defaults. The shell saves when `TrackInfo` changes.
- `KeyNotation` lives in `Services/PreferencesStore.cs` next to `Appearance`, since `Preferences` stores it.
- Track details takes the notation when it opens. Queue rows use the track menu, so they have it too.
- The 40×24 switch was approved with the designs. Syncing the settings across devices stays a later task for both
  apps (see above).

## Test results

- `dotnet test tests/clients/Coral.Desktop.Tests`: 479 passed, with the
  `TrackAnalysisTests` (16) and the `TrackAnalysisViewTests` renders with asserts pass.
- `RealServerKeyBpmViewTests` on the coral service: "All Eyez On Me" shows estimated keys and BPMs on every row,
  and Track details shows key, BPM, the three moods, valence and energy.
