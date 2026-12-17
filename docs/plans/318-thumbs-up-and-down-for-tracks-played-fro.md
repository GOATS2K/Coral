# 318: thumbs up and down for tracks played from More like this (server + web)

## Goal

Step 1 of a per-user taste profile. The user rates a recommended track: thumbs up ("Like") or thumbs down
("Dislike"), for the seed it was recommended from. The server stores the rating. Nothing ranks by it yet: later
tasks (playlist profiles, a learned mood layer) read it.

A thumbs down is a different thing from "Don’t recommend this track" (`ExcludedTrack`, task 107). Thumbs down says
"a bad pick for this seed". Hide says "never suggest this track". Both stay, with their own tables and endpoints.

Desktop and iOS follow in their own tasks, with the same endpoints and copy.

## What changes

### Server

**Model** `src/lib/Coral.Database.Models/TrackRating.cs` (new), like `ExcludedTrack`:
- `TrackId` (the rated track), `UserId`, `Rating` (`TrackRatingValue`: `Up`, `Down`), `Source`
  (`TrackRatingSource`: `MoreLikeThis`, `Autoplay`, `Radio`, `PlaylistRecommendations`), and the context: exactly one
  of `SeedTrackId` (More like this, autoplay, radio) or `SeedPlaylistId` (playlist recommendations).
  `CreatedAt` / `UpdatedAt` from `BaseTable`; `UpdatedAt` is "when".
- `CoralDbContext`: `DbSet<TrackRating> TrackRatings`, the per-user query filter (as `ExcludedTrack`), cascade
  delete from the track, the user, the seed track and the playlist.
- One rating per user, track and context: two filtered unique indexes,
  `(UserId, TrackId, SeedTrackId) WHERE SeedTrackId IS NOT NULL` and
  `(UserId, TrackId, SeedPlaylistId) WHERE SeedPlaylistId IS NOT NULL` (SQLite treats NULLs as distinct, so a plain
  index would not hold). The source is not part of the key: a track picked by hand and by ∞ for the same seed is one
  rating.
- Migration `AddTrackRatings` (`dotnet ef migrations add`; the repo's local dotnet-ef ran as is in the box).

**Service** `src/lib/Coral.Services/TrackRatingService.cs` (new), `ITrackRatingService`, registered next to
`IRecommendationExclusionService`:
- `Set(trackId, SetTrackRatingDto)`: checks the track, and the seed track or the playlist (the user's own), then
  upserts: an existing rating for the same context gets the new value, source and `UpdatedAt`. Returns the DTO or a
  result enum (`Done`, `TrackNotFound`, `ContextNotFound`, `BadContext`).
- `Clear(trackId, seedTrackId?, playlistId?)`: deletes that one rating (`ExecuteDeleteAsync`). NotFound when none.
- `List(seedTrackId?, playlistId?)`: newest first (`UpdatedAt`), optionally only one context (the web uses this
  to show the ratings for the playing seed). Built like `RecommendationExclusionService.List`: `SimpleTrackDto`s via
  `ProjectToSimpleTrackDto`, artwork via `PlaylistArtwork.ByAlbum`, favourites mapped.
- No locks: plain EF calls per request. A race of two PUTs for the same context hits the unique index; the service
  catches that `DbUpdateException` once and updates the row the other request made.

**DTOs** `src/lib/Coral.Dto/Models/`:
- `SetTrackRatingDto { Rating, Source, SeedTrackId?, PlaylistId? }`
- `TrackRatingDto { Track (SimpleTrackDto), Artworks?, Rating, Source, SeedTrack (SimpleTrackDto?), Playlist
  ({ Id, Name }?), RatedAt }`

**Controller** `src/server/Coral.Api/Controllers/TrackRatingsController.cs` (new), `[Authorize]`, route
`api/recommendations/ratings` (beside `excluded-tracks`):
- `GET /api/recommendations/ratings?seedTrackId=&playlistId=` → `List<TrackRatingDto>`, newest first.
- `PUT /api/recommendations/ratings/{trackId}` with `SetTrackRatingDto` → 200 `TrackRatingDto`. 400 ApiError when
  both or neither of seed/playlist are set, 404 ApiError for an unknown track, seed or playlist.
- `DELETE /api/recommendations/ratings/{trackId}?seedTrackId=&playlistId=` → 200, 404 ApiError when there is no
  such rating.
- Build to regenerate `openapi.json`, then `bun generate-client`.

**Play on: the seed travels with the queue.** The web marks where an item came from on the queue item, and other
tabs and devices mirror the queue through the hub. So the hub DTOs get one optional field, like `PlaylistId`:
- `QueueItemReportDto(..., Guid? PlaylistId = null, Guid? SeedTrackId = null)` and
  `QueueItemDto(..., SimpleTrackDto? Track, Guid? SeedTrackId = null)`; `PlaybackHub` copies it.
- Additive JSON only (no new enum value), so Desktop and iOS keep decoding the hub's messages. Desktop's own reports
  send no seed until its task.

### Web (src/clients/Coral.Web)

**Where a playing track came from** (`state/atoms.ts`, `player/engine.ts`, `remote/hub.ts`):
- `QueueItem` gets `seedTrackId?: string`.
- `playInterlude(track)` (a click in More like this) sets it to `moreLikeThisForAtom` (the track the list is for).
- `continueWithAutoplay()` sets it on every ∞ item it appends (same seed; these items are `auto`).
- A radio queue (`context.kind === 'radio'`) has the seed in `context.id`; every item but the seed itself can be rated.
- `toItem` / `toReport` in `remote/hub.ts` carry `seedTrackId`.
- Source: interlude → `MoreLikeThis`, `auto` → `Autoplay`, radio → `Radio`.

**Ratings state** `src/lib/ratings.ts` (replaces the design stub on this branch):
- A Jotai atom of ratings by seed and track (app-wide state, as CLAUDE.md asks), filled per seed with
  `GET /api/recommendations/ratings?seedTrackId=` (or `playlistId=`) once per sign-in: for the playing track's seed and
  for the More like this list's seed (`moreLikeThisForAtom`). A new user or sign-out empties it.
- `playingRateContext(current, interlude, context)`: the queue item's `seedTrackId` (source `MoreLikeThis` for the
  interlude, `Autoplay` for an `auto` item), else a radio's `context.id` (source `Radio`), else none. A seed equal to
  the track itself counts as none.
- `usePlayingRating()` → `{ rateable, rating, rate }`; `rate(r)` PUTs, `rate(null)` DELETEs, shows the change at
  once and puts it back if the call fails (toast "Can’t save your rating. Try again.").
- `rowRating(trackId, ctx)` / `useRowRatings(ctx)` / `rateRow(track, r, ctx)` for the row menus and the narrow row
  thumb, with the toasts below. `trackMenu`'s `rate` option takes the list's `RateContext`.
- Playlist page More like this rows rate with `playlistId` and source `PlaylistRecommendations`.

**UI** (designed on this branch, see screenshots):
- `ui/Rate.tsx` (new) `RateButtons`: Dislike then Like, 36px `.ib` buttons in the secondary colour with 18px
  thumb glyphs. Shown only while the playing track is rateable. The chosen one has the filled glyph in the accent text
  colour and `aria-pressed`. Clicking it again clears the rating. A `role="group"` named "Rate this track".
- Player bar (≥768): between the title block and the ··· (the user chose this). A long title gets about 100px
  while the thumbs show.
- Narrow Now playing page: 40px buttons (22px glyphs) before the heart, in the title row.
- Row menus of More like this (Up next panel, narrow Now playing list, playlist page): "Like" and "Dislike" join
  the recommend group, above "Don’t recommend this track". The chosen one shows the filled glyph (`menuitemradio`,
  `aria-checked`). Choosing it again clears it. The menu closes, so at 768px and wider a toast with the cover says
  what happened.
- Below 768px there is no toast. A rated More like this row (narrow Now playing list, playlist page) shows its filled
  thumb, 16px in the accent text colour, before the duration (`TrackRow`'s `rating` prop, `.tr .rated`). Screen readers
  hear "Liked" or "Disliked". At 768px and wider rows show no glyph (rows keep no space there), so the toast stays.
- Mini player and Up next rows: no change.
- `ui/icons.tsx`: `ThumbUp` / `ThumbDown` (stroke, or filled when chosen).
- `index.css`: `.rate`, `.rate .ib[aria-pressed='true']`, `.npp-title .rate .ib`, `.tr .rated` (narrow only).
- `docs/design/web/README.md`: a "Like and Dislike" part under the Up next panel, plus the player bar, Now playing and
  menu lines below.

### Copy (before → after)

- — → "Like" (button label and menu item)
- — → "Dislike" (button label and menu item)
- — → "Rate this track" (the buttons' group, for screen readers)
- — → "Coral will recommend more tracks like <track title>" (toast after Like, 768px and wider)
- — → "Coral will recommend fewer tracks like <track title>" (toast after Dislike, 768px and wider)
- — → "Rating removed" (toast, 768px and wider)
- — → "Liked" / "Disliked" (the row's filled thumb, for screen readers, below 768px)
- — → "Can’t save your rating. Try again." (toast)
- API errors (ApiError): — → "Track not found.", "Seed track not found.", "Playlist not found.",
  "Choose a seed track or a playlist.", "No rating to remove."

## Files

- New: `src/lib/Coral.Database.Models/TrackRating.cs`, migration in `src/lib/Coral.Database/Migrations/`,
  `src/lib/Coral.Services/TrackRatingService.cs`, `src/lib/Coral.Dto/Models/TrackRatingDto.cs`,
  `src/server/Coral.Api/Controllers/TrackRatingsController.cs`, `tests/lib/Coral.Services.Tests/TrackRatingTests.cs`,
  `src/clients/Coral.Web/src/ui/Rate.tsx`, `src/clients/Coral.Web/src/lib/ratings.ts`,
  `src/clients/Coral.Web/e2e/ratings.spec.ts`.
- Also new: `tests/lib/Coral.Api.Tests/TrackRatingsControllerTests.cs`.
- Changed: `CoralDbContext.cs`, service registration in `Coral.Api` (`ServiceCollectionExtensions.cs`),
  `RemoteControlDtos.cs`, `PlaybackHub.cs`, `openapi.json`, `src/api/schema.d.ts`, `state/atoms.ts`,
  `player/engine.ts`, `remote/hub.ts`, `ui/Player.tsx`, `pages/NowPlaying.tsx`, `ui/NowPlaying.tsx`,
  `pages/Library.tsx`, `lib/menus.tsx`, `ui/icons.tsx`, `ui/TrackRow.tsx`, `index.css`, `e2e/mock-api.ts`,
  `docs/design/web/README.md`.

## Tests

- **Server** (`TrackRatingTests`, xUnit, in-memory SQLite, like `RecommendationExclusionTests`): set up, set down
  over it (one row, new value and time), clear, clear when none (NotFound), list newest first with track, seed and
  playlist, list filtered by seed, the same track under two seeds is two ratings, one user can't see another's,
  unknown track / seed / playlist, both or neither context (BadContext), cascade when the seed track is deleted, and a
  rating leaves `ExcludedTrack` alone (and hiding leaves ratings alone). Run with `dotnet test
  tests/lib/Coral.Services.Tests --filter TrackRating` (one project, to stay inside the box's memory).
- **API by hand** on a scratch server (`dotnet run --no-launch-profile`, own data folder and port): PUT, GET, DELETE
  with curl, and the error bodies.
- **e2e** (`e2e/ratings.spec.ts`, both sizes): the mock serves GET/PUT/DELETE `/api/recommendations/ratings` with an
  in-memory list (added to `routes` in `mock-api.ts`). Play an album, click a More like this row; the thumbs show;
  Like → pressed and a PUT with the seed and `MoreLikeThis`; Dislike → swaps; click Dislike again → cleared,
  DELETE sent. Row menu: Like → on desktop the toast "Coral will recommend more tracks like <title>", on the phone no
  toast and the row's filled thumb ("Liked"); the item is checked on reopen; choose again → "Rating removed" on
  desktop, the thumb goes on the phone. An album
  track has no thumbs. Narrow uses the Now playing page; menus open inside `toPass()` (the phone scroll trap).
- **Real music**: `bun dev` against my scratch server with the coral service's tracks; rate from More like this, ∞
  and a radio, and check the rows with GET. Screenshots of the built screens.
- `bunx eslint .` in Coral.Web.

## Copy change (after the first design review)

The user asked for "Like" / "Dislike" in place of "Good pick" / "Bad pick", and for a toast that says Coral will
recommend more tracks like the rated one. After the second review the toasts use the user's sentence in full:
"Coral will recommend more tracks like <title>" and "Coral will recommend fewer tracks like <title>". Ratings change
no ranking in this task. The toast says what later tasks do with them.

A plain toast was one line with no width limit, so a long line ran off a phone screen. `index.css` now caps a plain
toast at the window width less 24 and ends its text in "…". On a phone the sentence alone is about as wide as the
screen, so a long title is mostly or fully cut ("Coral will recommend fewer tracks lik…").

After the third review: no toast below 768px. The rated row shows its filled thumb there. The toast width cap
stays, since it keeps any long toast on screen.

## As built

- Server as planned. The upsert retries once after a `DbUpdateException` from the unique index (two PUTs at once).
  No locks.
- Web as planned, with ratings in a Jotai atom (above). The design stub's local-only ratings are gone.
- Found on the way: `addToQueue` and `enqueue` in `player/engine.ts` called `tracks.map(item)`, so `map` passed the
  array index as `auto`. Every queued track after the first was marked as an autoplay item (reported to the hub as
  auto, and dropped from the queue by "Don’t recommend this track"). Now `tracks.map((t) => item(t))`, which also keeps
  the new `seedTrackId` parameter clean.
- e2e `ratings.spec.ts` (both sizes, 6 tests): no buttons on an album track; Like, Dislike, clear from the buttons
  with the PUT/DELETE the server gets; a failed save goes back with the toast; row menu Like / Dislike / clear with the
  toast on desktop and the row thumb ("Liked", "Disliked") and no toast on the phone; ratings saved before show on load;
  an ∞ autoplay track is rated with source `Autoplay` and the ended track as seed.
- Design rules: `docs/design/web/README.md` has a "Like and Dislike" section, plus lines under the player bar and
  the track menu.

### Runs

- `dotnet test tests/lib/Coral.Services.Tests`: 534 passed, 16 skipped (9 new `TrackRatingTests`).
- `dotnet test tests/lib/Coral.Api.Tests` (ratings, exclusions, remote control): 7 passed (2 new).
- `bun run e2e`: 108 passed, 8 skipped. `ratings.spec.ts` with `--repeat-each=3`: 36 passed.
- `bunx eslint .`: clean.
- Real run on a scratch Coral.Api from this branch (tests/Content): curl PUT, replace, GET by seed, DELETE and every
  ApiError. In the browser against it, Like then Dislike from the player bar saved and replaced, a reload showed
  Dislike from the server, and clicking it again cleared it. `/api/remote/snapshot` and a second tab showed the
  interlude's `seedTrackId` over Play on. tests/Content has no analysed tracks, so the More like this pick was started
  from code (`engine.playInterlude`).

## Open questions

1. Playing a track from the playlist page's More like this uses no context today, so it gets no thumbs in the
   player; only its row menu rates it. Giving it a context needs a new `PlaybackContextKind`, which breaks Desktop and
   iOS hub decoding. I'd leave it for the Desktop/iOS tasks.
2. When Desktop or iOS is the player, its queue items have no seed yet, so a web tab can't rate autoplay items they
   play (a radio still works, it uses the context). Fixed when those apps report `SeedTrackId`.
3. Should a thumbs down also skip to the next track? I assumed no: it only saves the rating.
