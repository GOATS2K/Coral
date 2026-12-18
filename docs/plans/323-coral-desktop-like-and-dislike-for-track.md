# 323: Like and Dislike in Coral.Desktop

## Goal

Bring task 318 (PR #199) to Coral.Desktop. The user rates a track that plays from More like this, ∞ autoplay or a
radio with Like or Dislike. The rating is saved on the server for the seed the track came from. Same endpoints, copy
and rules as the web. Ratings change no ranking yet.

## Rules taken from #199

- Endpoints (all exist, nothing new on the server):
  `GET /api/recommendations/ratings?seedTrackId=&playlistId=`, `PUT /api/recommendations/ratings/{trackId}` with
  `SetTrackRatingDto { rating, source, seedTrackId?, playlistId? }`, `DELETE /api/recommendations/ratings/{trackId}?seedTrackId=&playlistId=`.
- A rating belongs to a seed track (More like this, Autoplay, Radio) or a playlist (PlaylistRecommendations).
  Rating again replaces it. Choosing the chosen one again clears it (DELETE).
- Rateable playing track: it has a seed on its queue item (More like this click → `MoreLikeThis`, ∞ item →
  `Autoplay`), or the context is a radio (`Radio`, seed = the radio's first track). A track equal to its seed, and
  every other track, can't be rated.
- The seed travels with Play on in `QueueItemReportDto.SeedTrackId` / `QueueItemDto.SeedTrackId`.
- Saving fails: the old rating comes back and the toast reads "Can’t save your rating. Try again."

## Desktop differences

- **Desktop is always ≥1024 wide**, so it follows the web's 768-and-wider rules: a toast with the rated track's
  cover (its album art, as the web passes the artwork) after a menu rating, no
  thumb on rows.
- **Which seed.** Desktop's More like this is built from up to 10 queued tracks (`Player.Reseed`), the web's from one.
  Each recommendation gets the seed whose list ranks it best (lowest index; a tie goes to the newest queued track).
  `Player` keeps that map (track id → seed id) next to `Recommendations`. The "ran out, more like what's playing now"
  fetch in `LineUpAuto` maps its tracks to that track. Rows, a More like this click and every ∞ item use this seed.
- **Offline** (server on another machine): the buttons and menu items grey to .4. A click shows the existing
  offline toast "You’re offline" / "You can change recommendations when you’re back online." No new copy.
- **Undo.** As on the web: clicking the chosen thumb (or choosing the checked menu item) again removes the rating, and
  the menu path shows "Rating removed". There is no Undo button on the toast. (Assumption: the task's "undo" means this.)

## What changes

### Design (on this branch now)

- `Theme/Icons.cs`: `ThumbUp`, `ThumbDown` (the web's path, and the same turned 180°), `FillAndStroke` set.
- `Views/Controls/Icon.cs`: `Filled` on a `FillAndStroke` glyph fills and keeps the stroke, as the web draws it.
- `Views/PlayerBar.axaml`, wider title block (the user asked to avoid cutting long titles):
  - The left group spans its 300 column and the free column beside it, up to the centre group. That is 300 at a
    1024 window and about 444 at 1440. The centre group stays centred.
  - The title wraps to two lines (15/20), then ends in "…". With the artist line that is 58 tall, inside the 88 bar
    and beside the 56 cover. At 1440 a 62-character title shows in full beside Like and Dislike.
  - `docs/design/web/README.md` gets a "Desktop:" line for both under "Player bar". The web keeps one line at 300.
- `Views/MainWindow.axaml`, toast position (the user asked): every toast is centred on the window, so it sits over
  the player bar's Play, 20 above the bar. It moved out of the content area into the window grid (all three columns,
  above the Up next panel), so it no longer moves left when the panel opens. `docs/design/web/README.md`'s Toast line
  changes its "Desktop: centred over the content area" to "centred on the window, over Play", as the web has it.
  - Banners move with it. The can't-play banner, the Play on banners and the offline toasts are the same
    `ToastPill` element, so they are centred over Play too. The README's Banner line "Centred as the toast is (web: on
    the window, desktop: on the content)" becomes "Centred as the toast is: on the window, over Play".
- `Views/PlayerBar.axaml`: `RateButtons` (Dislike then Like), 36px `ib dim` buttons with 18px glyphs, touching,
  12 from the title and from the ···. The chosen one has the filled glyph in `Now.AccentText` (`.on`). Tooltips
  "Dislike" / "Like", group named "Rate this track", the chosen one has ItemStatus "Selected".
- `ViewModels/Menus.cs` / `Views/MenuHost.cs`: `MenuEntry.Filled` (filled glyph and "Selected"). `TrackTarget.Rate`:
  on More like this rows "Like" and "Dislike" open the recommend group, as the design rules say. Order after #320:
  Like, Dislike, Track details, Analyse again, "Don’t recommend this track".
- `ViewModels/Rows.cs`: `TrackRowViewModel.Rate`. The Up next panel's More like this rows and the playlist page's
  More like this rows set it.
- `ViewModels/Ratings.cs` (new): `RateContext`, the ratings store, `RateRow` with the toasts. Now a design stub
  (local only).
- `Api/Models.g.cs`: `SetTrackRatingDto`, `TrackRatingDto`, `RatingPlaylistDto`, `TrackRatingValue`,
  `TrackRatingSource`, by hand in the generator's order until #326 lands, then regenerated (see below).

### After approval

- `Api/CoralApi.cs`: `TrackRatings(seedTrackId?, playlistId?)`, `RateTrack(trackId, SetTrackRatingDto)`,
  `ClearTrackRating(trackId, seedTrackId?, playlistId?)`.
- `Playback/Player.cs`: `QueueItem` gets `RateSeed? Seed` (`record RateSeed(Guid TrackId, TrackRatingSource Source)`).
  `PlayRecommendation` sets it (`MoreLikeThis`), `LineUpAuto` sets it (`Autoplay`). `SeedFor(trackId)` from the map
  above. `RatingContext()` returns the playing item's seed, or a radio's `Context.Id` (`Radio`) when the track isn't
  the seed, else null.
- `Api/RemoteModels.cs` + `Playback/RemoteControl.cs`: `SeedTrackId` on `QueueItemReportDto` and `QueueItemDto`.
  Reports send it. Mirroring reads it back: the interlude → `MoreLikeThis`, an auto item → `Autoplay`, else
  `MoreLikeThis`. So a web tab can rate what the desktop plays, and the desktop can rate what a web tab plays.
- `ViewModels/Ratings.cs`: ratings in one `Dictionary` owned by the UI thread (no locks). Each seed loads once per
  sign-in with GET (the playing seed, and the seeds of the shown More like this rows and the open playlist). Cleared on
  sign-out or another user. `SetRating` shows the change at once, PUTs or DELETEs, and goes back with the failure toast
  on a `CoralApiException`.
- `ViewModels/NowPlayingViewModel.cs`: `CanRate` and `Rating` come from `Player.RatingContext()` and the store, and
  refresh on a track change, on a loaded seed and when `Offline` changes.
- `docs/design/web/README.md`: the "Like and Dislike" section says desktop follows the 768-and-wider rules, and the
  offline greying.

## Builds on task #320 (Track details)

#320 adds "Track details" as the first item of the same recommend group, and it hand-edits `Api/Models.g.cs`,
`Theme/Icons.cs`, `Views/Controls/Converters.cs`, `ViewModels/Menus.cs` and the README's Analyse again line.
- This task builds on #320's menu. Like and Dislike come first, then Track details, as the web README orders them.
- If #320 merges first, I rebase this branch on main and merge its edits to those files: both keep their models in the
  generator's sorted place, both icon sets and converters stay, and the README lines name both items.
- If this task merges first, #320 rebases over it. The menu order above holds either way.

## Builds on task #326 (generated models)

#326 makes `Api/Models.g.cs` pure output of `Api/generate-models.py`, with a CI step that fails on hand edits.
- The rating models (`SetTrackRatingDto`, `TrackRatingDto`, `RatingPlaylistDto`, `TrackRatingValue`,
  `TrackRatingSource`) are hand edits on this branch for now, since the generator on main adds stale models.
- If #326 merges first, I rebase on it, drop those hand edits and run `generate-models.py`, which writes them from
  `openapi.json`. `Models.g.cs` then keeps no hand edits.
- If this task merges first, #326's regeneration writes the same records, so nothing is lost.
- `SeedTrackId` on `QueueItemReportDto` and `QueueItemDto` goes in the hand-written `Api/RemoteModels.cs`, which the
  generator skips.

## Copy (before → after)

All lines are the web's from #199 except "Selected", which the web says with aria-pressed.
- — → "Like" (button tooltip and name, menu item)
- — → "Dislike" (button tooltip and name, menu item)
- — → "Rate this track" (the buttons' group, screen readers)
- — → "Selected" (the chosen button or item, screen readers)
- — → "Coral will recommend more tracks like <title>" (toast after Like from a menu)
- — → "Coral will recommend fewer tracks like <title>" (toast after Dislike from a menu)
- — → "Rating removed" (toast)
- — → "Can’t save your rating. Try again." (toast)
- Offline: the existing "You’re offline" / "You can change recommendations when you’re back online."

## Files

- New: `src/clients/Coral.Desktop/ViewModels/Ratings.cs`, `tests/clients/Coral.Desktop.Tests/TrackRatingViewTests.cs`,
  `tests/clients/Coral.Desktop.Tests/TrackRatingTests.cs`.
- Changed: `Views/MainWindow.axaml`, `Api/Models.g.cs`, `Api/CoralApi.cs`, `Api/RemoteModels.cs`, `Playback/Player.cs`,
  `Playback/RemoteControl.cs`, `Theme/Icons.cs`, `Views/Controls/Icon.cs`, `Views/Controls/Converters.cs`,
  `Views/PlayerBar.axaml`, `Views/MenuHost.cs`, `ViewModels/Menus.cs`, `ViewModels/Rows.cs`,
  `ViewModels/NowPlayingViewModel.cs`, `ViewModels/LibraryPages.cs`, `tests/.../Fakes.cs` (stub GET ratings to empty),
  `docs/design/web/README.md`.

## Tests

- **View model** (`TrackRatingTests`, NSubstitute API, FakeEngine):
  - A More like this click: `CanRate`; Like PUTs `Up`, `MoreLikeThis` and the row's seed; Dislike PUTs `Down` over it;
    Dislike again DELETEs with the seed and `Rating` is null.
  - An ∞ item rates with `Autoplay`; a radio track with `Radio` and the radio's seed; the radio's own first track,
    an album track and a playlist track can't be rated.
  - The seed is the best-ranked seed list's track (two queued seeds).
  - A failed PUT puts the old rating back and shows "Can’t save your rating. Try again."
  - Row menu: Like/Dislike only on More like this rows (panel and playlist page, the latter with `playlistId` and
    `PlaylistRecommendations`); the toasts; the chosen item is `Filled`; saved ratings from GET show once loaded.
  - Offline: no API call, the offline toast.
  - Play on: reports carry `SeedTrackId`; a mirrored queue with `SeedTrackId` can be rated.
- **View renders** (`TrackRatingViewTests`, dark and light, `CORAL_VIEW_OUT`). They use the library's own tracks
  on the coral server (`RealServer.SignIn()`), never made-up ones. The test picks an album with a cover and a track
  whose first 10 More like this tracks all have covers. It plays that track alone, makes a playlist from its album
  for the playlist page, and deletes the playlist at the end. Of the tracks that qualify, it plays the one with the
  longest title in its list ("The Time Is Here At Last (feat. Hybrid Minds) (Mitekiss Remix)" today). It asserts
  that the title shows in full (no line cut with "…"). Without `KIRUNA_SERVICE_CORAL_URL` it returns at once,
  as `RealServerViewTests` does.
  - Once ratings are wired, the test writes real ratings to the shared server (other tasks, such as iOS #324, read
    them). So it cleans up in `finally`, even when an assert fails: it lists the ratings for each seed it used (the
    played track and the test playlist) with GET and DELETEs each one. Then it deletes the playlist, which would also
    cascade its playlist ratings. It first checks that the seed had no ratings before the run, and leaves any it found.
  Each state has a PNG and an assert:
  - Where the buttons are: a More like this pick plays, `RateButtons` is visible between the title and the ···,
    named "Rate this track" (`rate-buttons`).
  - Liked: Like is filled, ItemStatus "Selected" (`rate-liked`).
  - Disliked: Dislike is filled, Like is not (`rate-disliked`).
  - Can't be rated: an album track plays and `RateButtons` is hidden (`rate-album-track`).
  - Row menu: Like and Dislike come first in the recommend group (`rate-row-menu`); after Like, the toast "Coral will
    recommend more tracks like <title>" (`rate-row-liked-toast`); reopened, Like is the filled, "Selected" item
    (`rate-row-menu-liked`).
  - The toast's centre is the Play button's centre (within 1px), with the Up next panel open.
  - Undo: choosing the checked Like again shows "Rating removed" and the rating is null (`rate-row-removed-toast`).
  - The Like, Dislike and "Rating removed" toasts show the rated track's cover: `Toast.Cover` is that track's album
    art, and the PNGs show it. The failure toast has no cover, as on the web.
  - Dislike toast (`rate-row-disliked-toast`), the failure toast (`rate-failed-toast`), and the playlist page's row
    menu with `PlaylistRecommendations` (`rate-playlist-menu`).
- `dotnet test tests/clients/Coral.Desktop.Tests` (one project, to stay inside the box's memory).
- **Real server**: a scratch Coral.Api from main on a free port with tracks downloaded from the coral service, signed
  in from a view test with `RealServer`-style sign-in; rate, then GET to check the rows.

## Open questions

1. Seed with several queued tracks: I chose the best-ranked seed list per track (above). The other simple choice is
   the newest queued track for every row.
2. Playing a track from the playlist page's More like this gets no thumbs in the player bar (as on the web, open
   question 1 of #199). Only its row menu rates it.
3. While mirroring a radio on another device, the hub sends the radio as a nameless Other, so the radio items can't
   be rated there (same on the web). A More like this or ∞ item can.

## As built

- Rebased on main after #320 and #326 merged. `generate-models.py` writes the rating models from `openapi.json`, and
  `Models.g.cs` matches main's generated file (no hand edits). `SeedTrackId` is in `Api/RemoteModels.cs`.
- Like and Dislike come first in the recommend group, then Track details (#320), Analyse again and "Don’t recommend
  this track".
- `Player`: `QueueItem.Seed` (`RateSeed`), `SeedFor` (a map swapped whole after each More like this fetch),
  `PlayingSeed`. A More like this click with no known seed falls back to the playing track, as the web does.
- `ShellViewModel` (`ViewModels/Ratings.cs`): ratings and loaded seeds in dictionaries the UI thread owns, a version
  number drops a load that returns after sign-out. No locks.
- `NowPlayingViewModel`: `PlayingRate`, `CanRate`, `Rating`, `Liked`, `Disliked`, `RateGreyed`, async Like/Dislike
  commands. More like this rows and the playing seed load their ratings once. The playlist page loads its playlist's.
- `Make.Api()` stubs `TrackRatings` to empty, and `FakeHubData.Queue` carries the seed.
- Design rules: the "Desktop:" lines for the wider title, the toast and banner over Play, and Like and Dislike.

### Runs

- `dotnet test tests/clients/Coral.Desktop.Tests`: 494 passed (13 new `TrackRatingTests`, `TrackRatingViewTests`
  on the coral server).
- `TrackRatingViewTests` on the coral server: Like, Dislike and clear reach the server (checked with GET), the toasts
  have the track's cover and sit over Play, and afterwards the server has no ratings and no test playlist.
- `generate-models.py`: no change to `Models.g.cs`.
