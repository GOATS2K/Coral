# 401. Coral.iOS: send the recommendation seed with each play; remove Like/Dislike

## Goal
Task 399 (PR #258) made listened time on recommended tracks the recommendation signal and removed the ratings API.
The iPhone app follows it:
- A play that started from a recommendation sends its seed with `POST api/history/plays`. Listened time is already
  reported (task 372, `PlayReport`).
- The Like/Dislike feature from task 324 goes: its model, views, design harness, tests and generated API code.

No new UI. The screens go back to how they looked before task 324.

## What the server gives (merged in #258, used as is)
- `LogPlayRequest` has `seedTrackId` and `seedPlaylistId` (both `Guid?`). The repo's `openapi.json` already has them.
- At most one seed per play (both: 400). A seed track equal to the played track, a track not in the library, or a
  playlist that is not the user's is dropped. So the app sends what it has.
- `api/recommendations/ratings…` (`TrackRatings`, `RateTrack`, `ClearTrackRating`) is gone. `VERSION` is 2.0.0.

Nothing is missing on the server.

## Which plays get a seed
The same rules as Coral.Web (`engine.ts` in #258):

| How the track started | Field | Value |
|---|---|---|
| A More like this tap (Now playing, Queue) | `seedTrackId` | the queued track it was recommended from (`QueueItem.seedTrackId`, set today) |
| ∞ autoplay and a More like this run | `seedTrackId` | the same (set today) |
| Track radio | `seedTrackId` | the radio's first track (`PlaybackContext.radio(id)`); none on the first track itself |
| A playlist page's More like this row | `seedPlaylistId` | that playlist |
| Anything else (album, playlist, search, …) | none | — |

`playlistId` (the playlist a track was played *from*) stays as it is.

## What changes

### API client
- `openapi/openapi-generator-config.yaml`: remove `TrackRatings`, `RateTrack` and `ClearTrackRating`.
- Run `scripts/generate-client.sh` from the repo's `openapi.json`. `LogPlayRequest` gains `seedTrackId` and
  `seedPlaylistId`; the rating operations and the `TrackRating*` / `SetTrackRatingDto` / `RatingPlaylistDto` types
  go. Commit `Coral/API/Generated` as the script writes it.

### Where a play came from (`Coral/Player/Player.swift`)
- `QueueItem` gets `seedPlaylistId: String?` ("The playlist it was suggested for: playlist recommendations.").
  It stays on this iPhone, as on web: the hub's items have no such field. The `seedTrackId` doc comment changes from
  "Like and Dislike rate it" to "sent with its play".
- `play(tracks:at:from:context:…)` gets an optional `seedPlaylist: String?`. Each item gets
  `seedPlaylistId = seedPlaylist`. With a `.radio(id)` context, each item except the seed track gets
  `seedTrackId = id` (the radio's tracks then also carry it on the hub, as web's do).
- `playRecommendation`: when nothing is playing (no `index`), the fallback `play([QueueItem(…)])` keeps the seed
  item it built (today it drops `seedTrackId`).
- Removed: `rateContext(forRecommendation:)`. `recommendationSeeds` stays (it sets `seedTrackId`); its comment
  drops the Like/Dislike line.

### The request (`Coral/Player/PlayReport.swift`)
- New `static func request(id: UUID, item: QueueItem) -> Components.Schemas.LogPlayRequest` on `APIPlaySink`:
  `id`, `trackId`, `playlistId: item.playlist`, and at most one seed. `seedTrackId` when the item has one (and it
  is not the track itself), else `seedPlaylistId`. A pure function, unit-tested.
- `log(id:item:)` uses it. Its debug log line adds the seed (`seed track …` / `seed playlist …`), for checks on the
  simulator.

### Playlist page (`Coral/UI/PlaylistViews.swift`)
- A More like this row's tap plays `player.play(tracks: [t], from: p.name, seedPlaylist: id)`.
- Removed: `RatedMark` and its "Liked"/"Disliked" VoiceOver suffix, `TrackMenuItems(…, rate:)` (the row's ··· keeps
  the other track menu items; see open questions), and the `RatingDesign.ratePlaylistRecs` call.

### Like/Dislike removed
- Deleted files: `Coral/App/Ratings.swift`, `Coral/UI/RateViews.swift`, `Coral/UI/RatingDesign.swift`,
  `CoralTests/RatingsTests.swift`, `CoralUITests/RatingUITests.swift`, `CoralUITests/RatingDesignUITests.swift`.
  Then `xcodegen generate`.
- `Coral/App/AppModel.swift`: `ratings` and its `app` and `reset()` lines.
- `Coral/App/CoralApp.swift`: the `RatingDesign.apply` call (`debugAutoplay` stays).
- `Coral/UI/NowPlayingView.swift`: `RateButtons` before the heart, the `RatingDesign.scrollsToSimilar` task, and
  `RatedMark` and `rate:` on `SimilarRow`.
- `Coral/UI/QueueView.swift`: `RatedMark`, its VoiceOver suffix and `rate:` on More like this rows.
- `Coral/UI/LibraryPages.swift`: `TrackMenuItems.rate` and `RateMenuItems`.
- `Coral/UI/OfflineViews.swift`: the `RatingDesign.launched` check.
- `CoralUITests/UITestWaiting.swift`: the comment that names the Rating tests.
- `docs/design/ios/README.md`: the "Like and Dislike" section and the Like/Dislike line in the track menu order
  (item 4 keeps Don't recommend / Recommend again). The section's one layout rule that still holds moves to the track
  menu list: on the playlist page's More like this rows, the ··· sits between the title and the +.

### Copy (before → after)
Only removals:
- "Like" (button, menu item) → —
- "Dislike" (button, menu item) → —
- "Rate this track" (VoiceOver group) → —
- "Liked" / "Disliked" (VoiceOver on a row) → —
- "Can’t save your rating. Try again." (notice) → —

"You’re offline" / "You can change recommendations when you’re back online." stays: Don't recommend uses it too.

## Files
- `src/clients/Coral.iOS/openapi/openapi-generator-config.yaml`, `Coral/API/Generated/*` (generated)
- `Coral/Player/Player.swift`, `Coral/Player/PlayReport.swift`
- `Coral/App/AppModel.swift`, `Coral/App/CoralApp.swift`
- `Coral/UI/PlaylistViews.swift`, `NowPlayingView.swift`, `QueueView.swift`, `LibraryPages.swift`,
  `OfflineViews.swift`
- Deleted: the six rating files above
- Tests: `CoralTests/PlayReportTests.swift` (or a new `CoralTests/PlaySeedTests.swift`), `CoralTests/RadioTests.swift`
- `docs/design/ios/README.md`

## Overlap with task 390 (iOS file split)
Task 390 splits the files this plan edits: `PlaylistViews.swift`, `NowPlayingView.swift`, `LibraryPages.swift`
(`TrackMenuItems`), `Player.swift` and `AppModel` (which holds `ratings`), and it changes the `CoralApp` and
`OfflineViews` wiring. The file list above is today's layout. The edits are the same in either layout.
- If 390 merges first: rebase onto main before building, and make each edit in the file that now holds that code
  (for example `Coral/UI/Playlists/UserPlaylistView.swift`, `Coral/UI/Library/TrackMenuItems.swift`,
  `Coral/UI/NowPlaying/UpNextRows.swift`, and the `AppModel` part that holds `ratings`). Find them with
  `grep -rn "RatedMark\|RateButtons\|RateMenuItems\|RatingDesign\|ratings\|rateContext"`, which must come back empty
  at the end.
- If this task merges first: tell task 390 that `Ratings.swift`, `RateViews.swift` and `RatingDesign.swift` are gone,
  with every use of them, and that `QueueItem` has `seedPlaylistId` and `play(tracks:…)` has `seedPlaylist:`.

## How I will test it
- Unit tests (fake data, no server):
  - `APIPlaySink.request`: no seed; a seed track; a seed track equal to the track (none sent); a seed playlist;
    both on the item (only the track is sent); `playlistId` kept.
  - Player with the fake `PlaySink` (it records the logged item): a radio's first track has no seed and its second
    has the radio's track; `play(tracks:seedPlaylist:)` gives each item the playlist; a More like this tap and an
    autoplay item keep their `seedTrackId`; an album play has none.
- `kiruna-xcodebuild` build and the CoralTests unit tests; `scripts/lint.sh`.
- UI tests the change touches: `MoreLikeThisUITests`, the radio and autoplay tests in `PlaybackUITests`, and the
  smoke tests `scripts/ci-smoke-tests.sh` picks.
- On the simulator against the coral service (`scripts/test-server.sh`): start a radio, tap a More like this row and
  play a playlist suggestion. With `log stream` (the debug lines), check each play's seed. If the service's
  database is readable, also check the `TrackPlays` seed columns. Check that the service has #258 first
  (`GET /api/recommendations/ratings` answers 404).
- Screens: Now playing (title row), Queue and the playlist page's More like this, rendered once to see they look as
  before task 324 (heart alone, no thumb on rows).

## Open questions
- The playlist page's More like this rows got a ··· menu in task 324. It also holds Play next, Add to queue, Start
  radio and the rest. Default: keep the ··· and drop only Like and Dislike from it.
- `seedPlaylistId` stays on this iPhone (the hub has no field for it, as on web). A playlist suggestion moved to
  another device with Play on is then sent with no seed. Default: accept it, as web does.
