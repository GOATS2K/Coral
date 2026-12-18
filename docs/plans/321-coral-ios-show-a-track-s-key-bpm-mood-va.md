# 321 Coral.iOS: show a track's key, BPM, mood, valence and energy, with the key notation setting

## Goal

Coral.Web shows a track's analysis (#194 key and notation, #195 BPM, #196 valence and energy). Coral.iOS shows none
of it. Bring the same data, copy and settings to the iPhone app, in a form that fits a phone and Apple's HIG.

The data is already in every track the app loads: `key` (`camelot`, `name`, `source`), `mood` (`aggressive`,
`relaxed`, `happy`), `bpm`, `bpmSource`, `valence` and `energy` on `SimpleTrackDto` and `TrackDto`. No extra request
per track.

## Where key and BPM go on a phone

The user's choice after the first design: iOS shows the analysis only in Track details, opened from a "Track details"
menu item. No key or BPM pill on Now playing.

1. **Track details sheet** (all the data). A "Track details" item in every track menu and in Now playing's More
   options opens it.
2. **Left out:** every track row (album, playlist, search, Tracks, Favourites, Queue, Up next, More like this), the
   mini player and Now playing's panel show no key, BPM or mood.
3. **Settings:** only "Key notation". Web's "Show key" and "Show BPM" switches turn on row columns, and iOS has
   nothing for them to turn on, so iOS leaves them out.

## User's changes after the first design

1. No key / BPM pill on Now playing. Only the Track details menu item.
2. So the Show key and Show BPM switches are gone, and the Settings row is "Key notation" (was "Key and BPM").

## Design (built in code on this branch, screenshots on the task)

Rendered from `TrackDetailsDesign` (`Coral/UI/TrackDetails.swift`, DEBUG only) with fake data on the simulator, dark
and light. `-design-track-details <n>` shows case n full screen. The Settings and Now playing "before" shots are the
same replicas without the change.

### Settings › App › Key notation

- A new row in the App card after Playback: the `pianokeys` tile, "Key notation", the notation as the value
  ("Camelot"), chevron.
- The page (large title "Key notation", back "Settings"): a checklist card. "Camelot" with "8A", "Traditional" with
  "A minor", the check on the chosen one. Footer: "Track details shows this one first." Default Camelot, as on web.

### Track details sheet

- A sheet with the grabber, `.large`, the sheet card colour. Header: "Track details" centred (`SheetTitle`), a close X
  on the right (30pt circle in the settings tile fill, 44pt target, VoiceOver "Close").
- The 48pt cover (radius 8), the title (headline) and the artists (subheadline, value colour).
- A settings card: "Key" with "8A · A minor" (the chosen notation first), "BPM" with "174". Monospaced digits.
- "Mood" section: a card with Aggressive, Relaxed, Happy, then Valence and Energy. Each row has a 96 × 6pt meter (the
  track token, the accent for the value) and the percent ("42%"). Valence and energy show their place on the 1 to 9
  scale, as web does. VoiceOver reads "Aggressive, 42 percent".
- States:
  - No key: "Key" reads "Unknown". No BPM: "BPM" reads "Unknown".
  - Estimated key or BPM: "≈ 8A · A minor", "≈ 174", and the card's footer "≈ Estimated by Coral.".
  - No mood: "Not analysed yet." under the Mood label. Valence and energy without moods (or the reverse) show only
    the rows that exist.

### Menus

- Track menu (`TrackMenuItems`, every row's ··· and long press): "Track details" (`pianokeys`) in its own group before
  "Don’t recommend this track", as on web. It closes Now playing's sheet first when needed.
- Now playing More options: "Track details" (`pianokeys`) in its own group after Download, before Go to album.
  The screenshots "Now playing: key and BPM badge" show it. The other Now playing shots show the panel unchanged.
- The track menu is a system `Menu`, so it is not in the screenshots. Its item is a plain label and SF Symbol.

### Copy (before → after)

- — → "Key notation" (Settings row and page title)
- — → "Camelot" / "8A", "Traditional" / "A minor" (checklist rows and examples)
- — → "Track details shows this one first." (footer)
- — → "Track details" (menu item, More options row, sheet title)
- — → "Key", "BPM", "Mood", "Aggressive", "Relaxed", "Happy", "Valence", "Energy" (sheet labels)
- — → "Unknown" (no key, no BPM)
- — → "≈ Estimated by Coral." (sheet footer)
- — → "Not analysed yet." (no mood)
- — → "Close" (the X's VoiceOver label)

Every line except the footer is web's. Key names come from the server.

## Settings storage

Like Appearance, Playback and Downloads: an `AppModel` property saved to `UserDefaults` in `didSet`, key
`keyNotation` ("camelot" or "traditional", default "camelot"). It stays on this iPhone. On web it stays per browser too;
the user wants it to follow the user to other devices in a later task (a per-user server setting). The values match
web's, so that task can move it as it is.

`AppModel` is `@Observable`, and the sheet and the page read `app.keyNotation`. A change redraws every key on screen
at once (Track details is the only place that shows one).

## What changes (files)

- `Coral/API/Generated/*`: regenerated from `openapi.json` (adds `bpm`, `bpmSource`, `valence`, `energy`,
  `BpmSource`, and #317's `seed` query). Done on this branch.
- `Coral/API/Models.swift`: `Track(TrackDto)` passes the four new fields (search results). Done.
- `Coral/UI/TrackDetails.swift` (new): `KeyNotation`, the `Track` helpers (`keyDetail`, `bpmDetail`, `moodScores`,
  `scalePercent`), `TrackDetailsSheet`, `KeyNotationPage`, and the DEBUG design cases and #Previews. Design done;
  after approval the page and sheet read `AppModel`.
- `Coral/App/AppModel.swift`: `keyNotation`; `trackDetails: Track?` to present the sheet over
  everything (like `addToPlaylist`).
- `Coral/App/CoralApp.swift`: the DEBUG design launch argument (done); the `.sheet(item: $app.trackDetails)` where
  `addToPlaylist`'s sheet is.
- `Coral/UI/SettingsView.swift`: the Key notation row in the App card.
- `Coral/UI/LibraryPages.swift`: "Track details" in `TrackMenuItems`.
- `Coral/UI/NowPlayingView.swift`: the Track details row in `MoreOptionsMenu`.
- `docs/design/ios/README.md`: Track menu and More options (the new item), Settings (Key notation), Sheets (Track
  details).

Not changed: the server, web and Desktop.

## Tests

- Unit tests (`CoralTests/TrackAnalysisTests.swift`, new):
  - Notation: `keyDetail` in Camelot and Traditional, tag and estimated ("≈"); `bpmDetail` rounding (172.4 → 172),
    estimated ("≈ 172"), a zero BPM is unknown.
  - A track without analysis: "Unknown" twice, `moodScores` empty; valence without mood gives one row.
  - `scalePercent`: 1 → 0, 5 → 50, 9 → 100, out of range clamps.
  - Settings: `KeyNotation` defaults to Camelot and reads a stored value; an unknown stored value falls back.
- Previews: the design cases above stay as #Previews for every new state.
- Build and run the unit tests with `kiruna-xcodebuild test`. A UI smoke test is not planned (open question 2).
- Real data: after the build, screenshots on the `coral` service (`scripts/test-server.sh`, 31 albums of real music
  with covers). Hospital: We Are 21, 99.9% and Drum & Bass Sessions have tag keys and BPMs; no track there has mood,
  valence or energy yet, so those shots show "Not analysed yet.". Moods stay on the fake-data previews.

## Open questions

1. The sheet opens at full height (`.large`, as the app's other sheets). A medium detent would show Key and BPM and
   cut the mood list. Keep large?
2. Add a UI test that opens Track details from a track menu on the real server? It needs a track with a key on the
   test library; CI's tone albums have none. Default: no UI test. The unit tests and previews cover the states.
3. "Analyse again" for admins (#314) is not in this task. It needs its own iOS menu item and toast.

## Build notes

- `scripts/generate-client.sh` fails in the agent sandbox: SwiftPM can't write `.git/config` in the clones under the
  repo. Ran the generator from a copy of `openapi/` in the task's work folder, with `GIT_TEMPLATE_DIR` set to an empty
  folder, and copied the output into `Coral/API/Generated`.
