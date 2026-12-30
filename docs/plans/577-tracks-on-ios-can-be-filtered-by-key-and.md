# Tracks on iOS: filter by key and BPM, start from a track (577)

## In the app now

Opened Library › Tracks on the simulator with the test library (596 tracks):
- Tracks has Find, the count, Play and Shuffle. Sort has Title, Artist and Recently modified.
- Key and BPM are only in Track details, one track at a time. There is no way to see what mixes with a track.
- Settings has no Key notation.
- The API of main filters and sorts as PR 536 says. "Light Years" (5A, 174 BPM) gives 123 matches. The coral service is
  older: it answers 400 to `sort=Bpm` and ignores `keys`.

## Goal

A DJ starts from one track on the iPhone and sees what mixes with it, the most alike first. They can also filter Tracks
by key and BPM. The server does all sorting and filtering.

## What changes

- **Chips** under Find: Start from a track, Key, BPM. Each opens a sheet.
- **The track's card** in the chips' place: cover, title, artist, one row with its key and BPM. A tap on that row opens the
  key and BPM chips. ✕ shows all tracks.
- **Sorts**: BPM and Key. Most alike while the list starts from a track, and it is the default there. The page's own sort
  comes back with ✕.
- **Rows** show key and BPM while the list is filtered or sorted by them. They stand on two lines before the ···, beside the
  title and the artist. The title still has about 200pt. Other times and other pages: rows stay as they are.
- **Settings › Appearance › Key notation** is new. The task says key choices follow this setting, and iOS had none. Track
  details puts the chosen notation first.
- **Older server and offline**: no chips, no card, no new sorts. The page asks the server once with `sort=Bpm`. A 400 means
  an older server. The filter comes back when the phone is online again.
- Play, Shuffle and a tapped row use the same filter as the list.

### Copy

All lines are new. Those marked (web) are the web's.

- — → "Start from a track", "Key", "BPM", "8A and keys that mix", "172 to 176 BPM", "From 172 BPM", "To 176 BPM" (web)
- — → "Find a track", "Playing now", "No tracks found.", "No tracks match." (web)
- — → "Minor", "Major", "Any key", "Include keys that mix", "From", "To", "Any BPM" (web)
- — → "Mixes with", "Show all tracks", "±2%", "±4%", "±6%", "Any", "167 to 181", "Most alike" (web)
- — → "Key and BPM", "Key notation", "Camelot", "Traditional" (web Settings)
- — → "5 keys" (new: the card's short line, "5 keys · ±4%")
- VoiceOver: "One step down", "Same key", "One step up", "Two steps up", "Relative major", "Relative minor",
  "Tracks that mix with …", "Estimated key 8A" (web)

## Files

In `src/clients/Coral.iOS`. Done with this plan (the design, not wired; the app shows no filters until `canFilter` is set):
- `Coral/App/MusicalKey.swift`, `MixFilter.swift`: keys on the wheel, the filter's values.
- `Coral/UI/Collections/MixFilterViews.swift`, `MixFilterSheets.swift`: chips, card, sheets. `MixFilterDesign.swift`: previews.
- `TracksView.swift`, `CollectionPage.swift` (the row), `AppearancePage.swift`, `TrackDetails.swift`, `AppSettings.swift`.
- `DiscographyView.swift`: its chips use the new shared `ChipLabel`.
- `docs/design/ios/README.md`.

After approval:
- `Coral/API/Generated`: `scripts/generate-client.sh`.
- `Coral/App/TrackList.swift`: `TrackQuery` carries the filter and the new sorts.
- `Coral/App/LibraryTracks.swift`: sends the filter, asks once if the server can filter, keeps the library's count apart
  from the matches.
- `Coral/App/TrackShuffle.swift`: the filter for Shuffle, and offline with a filtered list on screen.
- `MixFilterSheets.swift`: Find a track asks the server.

## Tests

- New, one UI test in `TracksUITests`: start from a track, turn a key off, back to all tracks. It checks the count each time.
  It is skipped with a server that can't filter. Sound is off (`CORAL_TEST_MPV_AO=null`).
- Changed code: `TrackListTests`, `LibraryTracksTests`, `TrackShuffleTests`, `TrackAnalysisTests`. Those that check the
  exact requests follow the new ones.
- Code that uses it: `TracksUITests`, `LibraryTabUITests`, `TrackDetailsUITests`, and what `ci-smoke-tests.sh` picks.
- By hand on the simulator: this branch's API, the older coral service, going offline and back with a track chosen.
- The whole suite runs in the PR's checks.

## Open questions

None that stop the work. Assumptions to check in the design:
- Key notation goes in Settings › Appearance.
- Sort has no Album, as today.

## Size

About 720 lines of app code: 680 are the design in this commit, about 40 are the wiring. Previews (100) and the generated
client (160) come on top.
