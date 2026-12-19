# 324: Coral.iOS Like and Dislike for tracks played from More like this

## Goal

Bring task 318 (PR #199, server + web) to the iPhone app. The user rates a track that plays from More like this, ∞
autoplay or a radio with Like (thumbs up) or Dislike (thumbs down), for the seed it was recommended from. Same
endpoints, same copy, same rules about which tracks can be rated. Ratings change no ranking yet.

Nothing is missing on the server: `GET /api/recommendations/ratings`, `PUT /api/recommendations/ratings/{trackId}`
and `DELETE /api/recommendations/ratings/{trackId}` and the hub's `SeedTrackId` are all in main. No server change.

## Rules (from 318, kept as they are)

- A rating belongs to a seed track (More like this, autoplay, radio) or a playlist (the playlist page's More like
  this, `playlistId`, source `PlaylistRecommendations`). Rating again replaces it. Choosing the same
  rating again clears it.
- The playing track can be rated when it came from a More like this tap (source `MoreLikeThis`), autoplay (`Autoplay`)
  or a radio (`Radio`, seed = the radio's first track). The radio's own first track and any other track (album,
  playlist, artist, Tracks, search, Up next items the user queued) can't: no buttons.
- A seed equal to the track itself counts as none.
- A Dislike is separate from "Don’t recommend this track". Both stay.
- No toast on phones after a rating (the user's rule in 318). The rated row shows its filled thumb.

## Design (built in code on this branch, screenshots on the task)

Rendered on the simulator from the real app signed in to the `coral` service (real covers and recommendations,
Riya's "Sublimation" as the seed album). `RatingDesign` (`Coral/UI/RatingDesign.swift`, DEBUG only) sets the queue
and the ratings: `-design-rating <case>`. `CoralUITests/RatingDesignUITests` shoots every case in dark and light and
opens the row menu. Ratings are a local design stub (`Coral/App/Ratings.swift`) until approval.

- **Now playing:** Dislike then Like, two 44pt buttons with 20pt `hand.thumbsdown` / `hand.thumbsup` glyphs in the
  cover-tinted secondary, touching the heart, in the title row. The chosen one is filled in the accent (the heart's
  colour). Tap it again to clear: that is the undo. The title wraps beside them as it does beside the heart.
- **A track that can't be rated** (album track, radio's first track): the title row is as today (heart only).
- **More like this rows** (Now playing and the Queue page): a rated row shows its filled thumb (15pt, accent text
  colour) before the ···.
- **Row menu:** "Like" and "Dislike" open the last group, before "Don’t recommend this track". The chosen one has a
  check and the filled glyph. Choosing it again clears it. The menu closes with no notice. The row's filled thumb shows the rating (the
  user chose this, option A).
- **Playlist page, More like this:** these rows had only the + (add to this playlist). They get the same ··· track
  menu as every other track row, between the title and the +, with Like and Dislike rated for the playlist. A rated
  row shows its filled thumb before the ···. The + stays on the margin. A track played from there gets no buttons on
  Now playing, as on the web (318's open question 1: that play has no seed on the queue).
  Shot in the build run (design cases `playlist`, `playlist-menu`, with `CORAL_DESIGN_PLAYLIST`). The plan run
  couldn't: the `coral` service had moved to a new port for the next run (the old URL answered "cannot connect").
- **Saving fails:** the old rating comes back and a glass notice without Undo reads "Can’t save your rating. Try
  again." (like "Can’t start radio. Try again."). A notice without Undo stops at 220pt, which cut this line, so
  `QueueNotice` gets `whole` to show the line in full (as the hidden-track notice does).
- **Offline:** a tap shows the existing banner "You’re offline" / "You can change recommendations when you’re back
  online." and changes nothing.
- **Lock screen:** no buttons. The iOS lock screen player has no place for them. `MPFeedbackCommand` (like/dislike)
  only shows in CarPlay, which is on hold. See open question 2.
- **VoiceOver:** the buttons are "Dislike" and "Like" in a group "Rate this track". The chosen one is "Selected".
  A rated row reads "<title>, <artist>, Liked" (or "Disliked"). Menu items read their check. Checked on the simulator
  through the accessibility tree (`RatingDesignUITests` writes it out): "Like" selected, "Dislike" not, the group
  "Rate this track", rows "Because Of You, S.P.Y & Etherwood, Liked" and "Good Thing, Brookes Brothers, Disliked".
- The "before" shot is the album-track case on this branch: a track that can't be rated draws exactly as main.
  While a design case runs, notices stay up (DEBUG only) so the shots catch them.

### Copy (before → after)

- — → "Like" (button label, menu item)
- — → "Dislike" (button label, menu item)
- — → "Rate this track" (VoiceOver, the buttons' group)
- — → "Liked" / "Disliked" (VoiceOver, a rated row)
- — → "Can’t save your rating. Try again." (notice)
- Reused: "You’re offline" / "You can change recommendations when you’re back online."

## What changes (after approval)

### API client
- `openapi/openapi-generator-config.yaml`: add `TrackRatings`, `RateTrack`, `ClearTrackRating`, then
  `scripts/generate-client.sh` (`swift run` works in the task folder here).
- Task #322 (PR open) also adds an operation (`ServerVersion`) to the same config and regenerates
  `Coral/API/Generated/*`. Whichever of the two merges second rebases onto main, keeps both operations in
  `openapi-generator-config.yaml`, and runs `scripts/generate-client.sh` again. The generated files are never merged
  by hand: on a conflict, take main's copy and regenerate.

### Where a playing track came from (`Coral/Player/Player.swift`)
- `QueueItem` gets `seedTrackId: String?` and `picked: Bool` (a More like this tap, so the source is `MoreLikeThis`;
  else an auto item is `Autoplay`).
- iOS's More like this is merged from up to 10 queued tracks, the web's from one. So the Player keeps
  `recommendationSeed: [trackId: seedTrackId]`: for each recommended track, the queued track whose list ranks it
  highest (a tie goes to the newest queued track). The "ran out" refill in `lineUpAuto` maps its tracks to the
  playing track. `playRecommendation` and `lineUpAuto` put the seed on the item.
- A radio: the seed is `context.id` (`PlaybackContext.radio`).
- `Ratings.context(for: item, context:)` gives the seed and source, or nil (the rules above).

### Play on (`Coral/App/PlaybackHub.swift`, `RemoteControl.swift`)
- `HubItemReport` and `HubItem` get optional `seedTrackId`. Reports send it; mirrored items keep it, so the phone
  can rate what another device plays (source from `auto`).

### Ratings (`Coral/App/Ratings.swift`, replaces the stub)
- `@MainActor @Observable`, like `Recommendations`. Ratings by seed and track. Each seed's list loads once per sign-in
  (`GET ?seedTrackId=` or `?playlistId=`), for the playing item's seed, for each More like this seed shown, and for
  the open playlist page. Ratings made meanwhile
  win over the loaded ones. `reset()` on sign-out.
- `choose(_:track:context:)`: shows the change at once, then PUT (or DELETE when it clears). On failure the old rating
  comes back with the notice. Offline: the banner, no change. A 404 on DELETE counts as cleared.
- The server calls go through one injected function so unit tests run without a server.

### UI
- `Coral/UI/RateViews.swift`: `RateButtons`, `RatedMark`, `RateMenuItems` (as in the design, wired to the store).
- `NowPlayingView.swift` (title row, `SimilarRow`), `QueueView.swift` (More like this rows), `PlaylistViews.swift`
  (More like this rows: the ··· menu and the thumb), `LibraryPages.swift` (`TrackMenuItems(rate:)` takes the rate
  context: a seed track or a playlist).
- `docs/design/ios/README.md`: a "Like and Dislike" part under Now playing, and the track menu line.
- The design harness (`RatingDesign.swift`, `RatingDesignUITests.swift`) stays for later shots, DEBUG only, and the
  UI test skips without its variables.

## Files

- New: `Coral/App/Ratings.swift`, `Coral/UI/RateViews.swift`, `Coral/UI/RatingDesign.swift`,
  `CoralTests/RatingsTests.swift`, `CoralUITests/RatingDesignUITests.swift`, `CoralUITests/RatingUITests.swift`.
- Changed: `Coral/App/Playlists.swift` (`QueueNotice.whole`), `Coral/UI/OfflineViews.swift`, `Coral/App/AppModel.swift`, `Coral/App/CoralApp.swift`, `Coral/Player/Player.swift`,
  `Coral/App/PlaybackHub.swift`, `Coral/App/RemoteControl.swift`, `Coral/UI/NowPlayingView.swift`,
  `Coral/UI/QueueView.swift`, `Coral/UI/PlaylistViews.swift`, `Coral/UI/LibraryPages.swift`, `openapi/openapi-generator-config.yaml`,
  `Coral/API/Generated/*`, `docs/design/ios/README.md`.

## Tests

- Unit (`CoralTests/RatingsTests.swift`, fake server function):
  - Like a track: the PUT has the track, `Up`, the source and the seed; the state shows Like.
  - Change Like to Dislike: one PUT with `Down`, the state shows Dislike.
  - Choose Like again: a DELETE with the seed; the state is cleared.
  - A failed save puts the old rating back and posts the notice.
  - Offline: no request, the banner.
  - A playlist row: the PUT and DELETE carry `playlistId` and source `PlaylistRecommendations`, no seed track; its
    rating is apart from the same track's rating under a seed track.
  - Can't be rated: an album track, a user-queued item, the radio's first track, an item whose seed is itself → nil.
    Can: a More like this tap (`MoreLikeThis`), an autoplay item (`Autoplay`), a radio track (`Radio`), a mirrored
    hub item with a seed.
  - Loaded ratings fill the state; a rating made while loading wins.
  - The seed map: a track in two seeds' lists takes the seed that ranks it higher.
- Player (`PlayerQueueTests`): `playRecommendation` puts the seed and `picked` on the item; the hub report carries
  `seedTrackId`.
- `kiruna-xcodebuild test` for CoralTests. Real run on the `coral` service: play an album, tap a More like this row,
  Like, Dislike, clear, check with `GET /api/recommendations/ratings`; rate from a row menu and from a playlist
  page's More like this row (`GET ?playlistId=`); then screenshots.

## Open questions

1. Decided: after a row menu rating there is no notice, only the row's filled thumb (option A).
2. Lock screen: I leave it out (no place on the iOS lock screen; CarPlay is on hold). OK?
3. Playlist page More like this: decided. They are rated, with `playlistId`, as in 318, through a new ··· menu on
   those rows (see Design). Shot in the build run.
4. iOS seeds More like this from several queued tracks. I rate against the one that ranks the track highest.
   OK, or always the newest queued track?

## As built

- API client: the three operations added to the generator config and regenerated (additions only). The script's
  `swift run` can't clone its packages inside the repo here (the sandbox blocks git's hook templates under
  `openapi/.build`), so the generator ran from a copy of `openapi/Package.swift` in the task's work folder with the
  repo's config: the same pinned generator and output.
- `Rating` and `RatingSource` are the generated `TrackRatingValue` and `TrackRatingSource`. `RateContext` is the seed
  (a track or a playlist) and the source; `RateContext.playing` holds the rules for the playing item.
- `Ratings` (`@MainActor @Observable`, no locks): one dictionary by seed and track, each seed loaded once per sign-in
  (a generation number drops loads from before a sign-out), ratings made here win over a later load. `choose` shows
  the change at once and saves in a Task; `rate` is the same, awaited (tests). A failed save puts the old rating
  back only if nothing changed it since, and posts the notice. A 404 on remove counts as removed. Offline: the
  existing banner. The server calls go through `RatingsServer` (the API, or a fake in tests).
- `Player`: `QueueItem.seedTrackId` and `picked`; `recommendationSeeds` from `Player.bestSeeds` (the seed whose
  list ranks the track highest, the newest on a tie) and the "ran out" refill; `playRecommendation` and autoplay put
  the seed on the item. Rows rate with `rateContext(forRecommendation:)`.
- Play on: `HubItemReport` and `HubItem` carry `seedTrackId` (optional, old messages decode).
  A More like this tap is reported as not auto (as the web reports its taps), so the web and Desktop, which take the
  source from `auto`, rate it as `MoreLikeThis`; only autoplay's items go out as auto. On this phone the item stays
  auto.
- Design rules: `docs/design/ios/README.md` has "Like and Dislike" under Now playing and the track menu line.

### Runs

- `kiruna-xcodebuild test -only-testing:CoralTests`: 80 passed, 19 of them new in `RatingsTests`.
- `RatingUITests` on the `coral` service (real music): play Riya's "Sublimation", tap a More like this row, Like,
  Dislike, tap Dislike again; after each step `GET /api/recommendations/ratings` showed Up, then Down with source
  `MoreLikeThis` and the seed track, then nothing. An album track showed no buttons. On a playlist page, Like from a
  More like this row's menu saved `PlaylistRecommendations` for the playlist, the row read "…, Liked", and choosing
  Like again removed it. Both passed.

