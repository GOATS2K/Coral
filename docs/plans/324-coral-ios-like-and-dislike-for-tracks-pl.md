# 324: Coral.iOS Like and Dislike for tracks played from More like this

## Goal

Bring task 318 (PR #199, server + web) to the iPhone app. The user rates a track that plays from More like this, ∞
autoplay or a radio with Like (thumbs up) or Dislike (thumbs down), for the seed it was recommended from. Same
endpoints, same copy, same rules about which tracks can be rated. Ratings change no ranking yet.

Nothing is missing on the server: `GET /api/recommendations/ratings`, `PUT /api/recommendations/ratings/{trackId}`
and `DELETE /api/recommendations/ratings/{trackId}` and the hub's `SeedTrackId` are all in main. No server change.

## Rules (from 318, kept as they are)

- A rating belongs to a seed track (More like this, autoplay, radio). Rating again replaces it. Choosing the same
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
  check and the filled glyph. Choosing it again clears it. The menu closes with no notice (option A).
- **Option B (for review):** the same, plus the glass notice "Liked" / "Disliked" / "Rating removed" with Undo after
  a row menu rating. Recommended: A, as the user ruled out toasts on phones in 318.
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
- Option B only: — → "Liked", "Disliked", "Rating removed" (notice, with Undo)
- Reused: "You’re offline" / "You can change recommendations when you’re back online."

## What changes (after approval)

### API client
- `openapi/openapi-generator-config.yaml`: add `TrackRatings`, `RateTrack`, `ClearTrackRating`, then
  `scripts/generate-client.sh` (`swift run` works in the task folder here).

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
  (`GET ?seedTrackId=`), for the playing item's seed and for each More like this seed shown. Ratings made meanwhile
  win over the loaded ones. `reset()` on sign-out.
- `choose(_:track:context:)`: shows the change at once, then PUT (or DELETE when it clears). On failure the old rating
  comes back with the notice. Offline: the banner, no change. A 404 on DELETE counts as cleared.
- The server calls go through one injected function so unit tests run without a server.

### UI
- `Coral/UI/RateViews.swift`: `RateButtons`, `RatedMark`, `RateMenuItems` (as in the design, wired to the store).
- `NowPlayingView.swift` (title row, `SimilarRow`), `QueueView.swift` (More like this rows), `LibraryPages.swift`
  (`TrackMenuItems(rate:)`).
- `docs/design/ios/README.md`: a "Like and Dislike" part under Now playing, and the track menu line.
- The design harness (`RatingDesign.swift`, `RatingDesignUITests.swift`) stays for later shots, DEBUG only, and the
  UI test skips without its variables.

## Files

- New: `Coral/App/Ratings.swift`, `Coral/UI/RateViews.swift`, `Coral/UI/RatingDesign.swift`,
  `CoralTests/RatingsTests.swift`, `CoralUITests/RatingDesignUITests.swift`.
- Changed: `Coral/App/Playlists.swift` (`QueueNotice.whole`), `Coral/UI/OfflineViews.swift`, `Coral/App/AppModel.swift`, `Coral/App/CoralApp.swift`, `Coral/Player/Player.swift`,
  `Coral/App/PlaybackHub.swift`, `Coral/App/RemoteControl.swift`, `Coral/UI/NowPlayingView.swift`,
  `Coral/UI/QueueView.swift`, `Coral/UI/LibraryPages.swift`, `openapi/openapi-generator-config.yaml`,
  `Coral/API/Generated/*`, `docs/design/ios/README.md`.

## Tests

- Unit (`CoralTests/RatingsTests.swift`, fake server function):
  - Like a track: the PUT has the track, `Up`, the source and the seed; the state shows Like.
  - Change Like to Dislike: one PUT with `Down`, the state shows Dislike.
  - Choose Like again: a DELETE with the seed; the state is cleared.
  - A failed save puts the old rating back and posts the notice.
  - Offline: no request, the banner.
  - Can't be rated: an album track, a user-queued item, the radio's first track, an item whose seed is itself → nil.
    Can: a More like this tap (`MoreLikeThis`), an autoplay item (`Autoplay`), a radio track (`Radio`), a mirrored
    hub item with a seed.
  - Loaded ratings fill the state; a rating made while loading wins.
  - The seed map: a track in two seeds' lists takes the seed that ranks it higher.
- Player (`PlayerQueueTests`): `playRecommendation` puts the seed and `picked` on the item; the hub report carries
  `seedTrackId`.
- `kiruna-xcodebuild test` for CoralTests. Real run on the `coral` service: play an album, tap a More like this row,
  Like, Dislike, clear, check with `GET /api/recommendations/ratings`; rate from a row menu; then screenshots.

## Open questions

1. Option A (no notice after a row menu rating) or B (a glass notice with Undo)? I recommend A.
2. Lock screen: I leave it out (no place on the iOS lock screen; CarPlay is on hold). OK?
3. The playlist page's More like this rows have no ··· on iOS (only +), so they can't be rated there yet. The web
   rates them with `playlistId`. Add a ··· menu there in a later task?
4. iOS seeds More like this from several queued tracks. I rate against the one that ranks the track highest.
   OK, or always the newest queued track?
