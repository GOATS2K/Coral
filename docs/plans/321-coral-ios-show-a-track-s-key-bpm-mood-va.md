# 321 Coral.iOS: show a track's key, BPM, mood, valence and energy, with the key notation setting

## Goal

Coral.Web shows a track's analysis (#194 key and notation, #195 BPM, #196 valence and energy). Coral.iOS shows none
of it. Bring the same data, copy and settings to the iPhone app, in a form that fits a phone and Apple's HIG.

The data is already in every track the app loads: `key` (`camelot`, `name`, `source`), `mood` (`aggressive`,
`relaxed`, `happy`), `bpm`, `bpmSource`, `valence` and `energy` on `SimpleTrackDto` and `TrackDto`. No extra request
per track.

## Where key and BPM go on a phone (recommended)

A phone row has no room for columns. Rows are full with cover, title, artist, duration and ···.

1. **Track details sheet** (all the data). A "Track details" item in every track menu and in Now playing's More
   options opens it. It always shows key, BPM and mood, whatever the settings say.
2. **Now playing badge** (key and BPM only, opt in). With Show key or Show BPM on, a small capsule sits centred
   between the elapsed and remaining times: "8A · 174 BPM". It adds no height, like Apple Music's Lossless badge in
   the same place. A tap opens Track details.
3. **Left out of rows:** album, playlist, search, Tracks, Favourites, Queue, Up next and More like this rows show no
   key, BPM or mood. The mini player shows none either.

So Show key and Show BPM keep web's names and defaults (both off). On iOS they turn the Now playing badge on.

## Design (built in code on this branch, screenshots on the task)

Rendered from `TrackDetailsDesign` (`Coral/UI/TrackDetails.swift`, DEBUG only) with fake data on the simulator, dark
and light. `-design-track-details <n>` shows case n full screen. The Settings and Now playing "before" shots are the
same replicas without the change.

### Settings › App › Key and BPM

- A new row in the App card after Playback: the `pianokeys` tile, "Key and BPM", the notation as the value
  ("Camelot"), chevron.
- The page (large title "Key and BPM", back "Settings"):
  - Card: "Show key" and "Show BPM" switches (accent tint), both off by default. Footer: "Now playing shows them
    under the seek bar."
  - Section "Key notation": a checklist card. "Camelot" with "8A", "Traditional" with "A minor", the check on the
    chosen one. Footer: "Track details shows both." Default Camelot, as on web.
  - The notation also sets the order in Track details, so it stays active with Show key off.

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

### Now playing badge

- Between "1:30" and "-3:30", centred: a 22pt capsule (track token fill), footnote semibold, monospaced digits.
- Its text: the key (with Show key on and a key), then the BPM (with Show BPM on and a BPM), joined by " · ".
  "≈ " marks each estimated part: "≈ Db major · ≈ 172 BPM". With neither, no badge.
- VoiceOver: "Key 8A, 174 BPM" ("Estimated key 8A", "Estimated 174 BPM"), hint "Shows track details".
- It follows the playing track, also while another device plays (hub tracks are the same `Track`).

### Menus

- Track menu (`TrackMenuItems`, every row's ··· and long press): "Track details" (`pianokeys`) in its own group before
  "Don’t recommend this track", as on web. It closes Now playing's sheet first when needed.
- Now playing More options: a "Track details" row after "Add to playlist" / Download, before the Go to album group.
- System menus are not in the screenshots: the item is a plain label and SF Symbol.

### Copy (before → after)

- — → "Key and BPM" (Settings row and page title)
- — → "Show key", "Show BPM" (switches)
- — → "Now playing shows them under the seek bar." (footer)
- — → "Key notation" (section)
- — → "Camelot" / "8A", "Traditional" / "A minor" (checklist rows and examples)
- — → "Track details shows both." (footer)
- — → "Track details" (menu item, More options row, sheet title)
- — → "Key", "BPM", "Mood", "Aggressive", "Relaxed", "Happy", "Valence", "Energy" (sheet labels)
- — → "Unknown" (no key, no BPM)
- — → "≈ Estimated by Coral." (sheet footer)
- — → "Not analysed yet." (no mood)
- — → "Close" (the X's VoiceOver label)
- — → "8A · 174 BPM", "≈ A minor · ≈ 174 BPM" (badge)
- — → "Key 8A, 174 BPM", "Estimated key 8A, Estimated 174 BPM" (badge VoiceOver), "Shows track details" (hint)

Every line except the two footers and the hint is web's. Key names come from the server.

## Settings storage

Like Appearance, Playback and Downloads: `AppModel` properties saved to `UserDefaults` in `didSet`, keys `showKey`
(false), `showBpm` (false), `keyNotation` ("camelot"). They stay on this iPhone. On web they stay per browser too; the
user wants them to follow the user to other devices in a later task (a per-user server setting). The values match
web's, so that task can move them as they are.

`AppModel` is `@Observable`, and the badge, the sheet and the page read `app.keyNotation` / `showKey` / `showBpm`. A
change redraws every key on screen at once (the sheet and the badge are the only places that show one).

## What changes (files)

- `Coral/API/Generated/*`: regenerated from `openapi.json` (adds `bpm`, `bpmSource`, `valence`, `energy`,
  `BpmSource`, and #317's `seed` query). Done on this branch.
- `Coral/API/Models.swift`: `Track(TrackDto)` passes the four new fields (search results). Done.
- `Coral/UI/TrackDetails.swift` (new): `KeyNotation`, the `Track` helpers (`keyBpmBadge`, `keyBpmLabel`, `keyDetail`,
  `bpmDetail`, `moodScores`, `scalePercent`), `TrackDetailsSheet`, `KeyBpmPage`, `KeyBpmBadge`, and the DEBUG design
  cases and #Previews. Design done; after approval the page and sheet read `AppModel`.
- `Coral/App/AppModel.swift`: `showKey`, `showBpm`, `keyNotation`; `trackDetails: Track?` to present the sheet over
  everything (like `addToPlaylist`).
- `Coral/App/CoralApp.swift`: the DEBUG design launch argument (done); the `.sheet(item: $app.trackDetails)` where
  `addToPlaylist`'s sheet is.
- `Coral/UI/SettingsView.swift`: the Key and BPM row in the App card.
- `Coral/UI/LibraryPages.swift`: "Track details" in `TrackMenuItems`.
- `Coral/UI/NowPlayingView.swift`: the badge in `SeekBar`'s time row (overlay, centred) and the More options row.
- `docs/design/ios/README.md`: Track menu (the new item), Now playing (the badge), Settings (Key and BPM), Sheets
  (Track details).

Not changed: the server, web and Desktop.

## Tests

- Unit tests (`CoralTests/TrackAnalysisTests.swift`, new):
  - Notation: `keyBpmBadge` and `keyDetail` in Camelot and Traditional, tag and estimated ("≈"), Show key / Show BPM
    off, BPM rounding (172.4 → 172), a zero BPM is unknown.
  - A track without analysis: no badge, "Unknown" twice, `moodScores` empty; valence without mood gives one row.
  - `scalePercent`: 1 → 0, 5 → 50, 9 → 100, out of range clamps.
  - Settings: `KeyNotation` defaults to Camelot and reads a stored value; an unknown stored value falls back.
- Previews: the design cases above stay as #Previews for every new state.
- Build and run the unit tests with `kiruna-xcodebuild test`. A UI smoke test is not planned (open question 3).
- Real data: after the build, screenshots on the `coral` service (`scripts/test-server.sh`, 31 albums of real music
  with covers). Hospital: We Are 21, 99.9% and Drum & Bass Sessions have tag keys and BPMs; no track there has mood,
  valence or energy yet, so those shots show "Not analysed yet.". Moods stay on the fake-data previews.

## Open questions

1. The Now playing badge: keep it (recommended), or leave key and BPM only in Track details and drop the two
   switches on iOS?
2. The sheet opens at full height (`.large`, as the app's other sheets). A medium detent would show Key and BPM and
   cut the mood list. Keep large?
3. Add a UI test that opens Track details from a track menu on the real server? It needs a track with a key on the
   test library; CI's tone albums have none.
4. "Analyse again" for admins (#314) is not in this task. It needs its own iOS menu item and toast.

## Build notes

- `scripts/generate-client.sh` fails in the agent sandbox: SwiftPM can't write `.git/config` in the clones under the
  repo. Ran the generator from a copy of `openapi/` in the task's work folder, with `GIT_TEMPLATE_DIR` set to an empty
  folder, and copied the output into `Coral/API/Generated`.
