# 173: iOS CI fixture tones long enough for embeddings

Fixes the gap note **ios-ci-fixture-tones-too-short**.

## Goal

The iOS CI fixture server (`src/clients/Coral.iOS/scripts/ci-server.sh`) should come up with sound analysis
done, so track radio works on it: one track returns a radio, another returns the 404 "no similar tracks".
Agents (and CI) then no longer need to add their own 70 s albums and rescan.

## Why it fails today

- `ci-server.sh` makes three 20 s FLAC tones. `EmbeddingWorker` skips anything under
  `MinDurationSeconds = 60` (`src/server/Coral.Api/Workers/EmbeddingWorker.cs:15`), so no track gets an embedding
  and every `/api/tracks/{id}/radio` is a 404.
- Even with embeddings, one album isn't enough: `LibraryService.GetRecommendationsForTrack` leaves out the seed's
  own album, keeps only matches within cosine distance 0.2, and drops matches with identical distances
  (`DistinctBy(t => t.Distance)`), so the radio albums need slightly different (not identical) audio.

## What changes

1. **`src/clients/Coral.iOS/scripts/ci-server.sh`**
   - Tones become 70 s (over the 60 s minimum, well under the 15 min maximum).
   - Library: `CI Fixture Album` keeps its three tracks and titles (First/Second/Third Tone; the smoke tests use
     them), now 70 s each. Two more albums by the same artist, `CI Radio Album B` and `CI Radio Album C`, two
     70 s tones each at nearby frequencies, so the fixture's tracks have similar tracks on other albums.
     One album `CI Short Album` with one 20 s track (`Short Tone`): no analysis, so its radio is a 404.
   - Plain sine tones (220-670 Hz) measured fine on a local run: every 70 s track gets a radio of 4-5 tracks; the
     aim is every 70 s tone within 0.2 of the others but not at identical distances.
   - After the scan, wait (up to a few minutes) until `GET /api/tracks/{First Tone}/radio` answers 200 with more
     than the seed; fail with the API log tail if it never does. This also covers the first-start model download
     from cdn.nectarine.sh.
   - Write the radio tests' track names to `$work/fixture.env` (`CORAL_TEST_RADIO_TRACK=First Tone`,
     `CORAL_TEST_RADIO_NONE=Short Tone`), so the workflow and agents can read them. PID stays the last line printed.
   - Update the header comment (what the library holds, that analysis is done when the script returns).
2. **`.github/workflows/ios.yml`** (outside the iOS folder, but it is the script's only caller)
   - Cache `$RUNNER_TEMP/coral/data/Models` keyed on the model file's SHA in `InferenceService.cs`, so CI doesn't
     download the model each run.
   - Add `testTrackRadio` to `SMOKE_TESTS`. It needs `CORAL_TEST_DEBUG_TOKEN`; access tokens last 1 hour and the
     build runs between server start and tests, so the test step logs in right before running (curl
     `/api/auth/login`) and passes the fresh token plus the two radio track names as `TEST_RUNNER_` variables.
   - Update the top comment (the library is no longer "three-track").
3. **`src/clients/Coral.iOS/README.md`**: one line on what the fixture holds and that radio works on it.

No app code or server code changes. No UI changes.

## How I'll test it

- Build the API with the workflow's flags, run `ci-server.sh` locally on a free port with its own work dir
  (never 5031), check: the script finishes, `/radio` for First Tone is 200 with tracks from Albums B/C, for
  Short Tone 404, and time how long analysis takes.
- Run the CI smoke set plus `testTrackRadio` with `kiruna-xcodebuild test-without-building` and `--test-env`
  against that server, to check the extra albums don't break the existing smoke tests (`testRound83`,
  `testPlaylistFlow`, `testDownloadAlbum` and the mini player's "Second Tone").
- Stop the server by its PID afterwards.

## Open questions

- Pure sine tones may be too far apart (> 0.2) or too close in the model's space; if plain tones don't land in
  range I'll mix in shared pink noise or use the same tone with a small frequency offset. Decided by measuring.
- The local run needs cdn.nectarine.sh for the model; if the sandbox still blocks it (#168), I'll download it
  into the work dir's `Models` folder through an allowed request, or report it.
- Adding `testTrackRadio` to the smoke set makes CI a bit longer (the analysis wait plus one test). Assumed
  wanted, since the task is "radio works in CI"; easy to drop if not.
