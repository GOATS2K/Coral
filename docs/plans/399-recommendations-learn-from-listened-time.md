# 399. Recommendations learn from listened time; Like and Dislike go (server + web)

## Goal
Listened time on recommended tracks replaces Like and Dislike as the recommendation signal.
- A play started from a recommendation stores its seed: the seed track (More like this, ∞ autoplay, track radio)
  or the playlist the suggestion was made for (playlist recommendations).
- Such a play with a listened time is a signal. Under 30 s heard: **skipped**. The play counts
  (`PlayCounting`: half the track or 4 minutes): **liked**. Anything between: neutral.
- One signal per user, used by every track recommendation list (More like this, autoplay, track radio, playlist
  recommendations), whatever seed the play came from.
- A skipped track moves down: more skips, further down. The effect halves every 30 days, so a track comes back.
  Candidates close to liked tracks (EffNet embeddings) move up a little.
- Gentle: the lists still come only from the seed's own pool and gate, and the signal is small next to the
  distance to the seed (approved plan of 2026-12-17: the seed counts most, no drift toward favourites).
- Like and Dislike are removed: Coral.Web's buttons and menu items, the ratings API, the service and the table.

Album recommendations (`GET api/history/recommendations/albums`) stay as they are: they already learn from counted
plays and are no track list.

## What changes

### Data
- `TrackPlay` (src/lib/Coral.Database.Models/TrackPlay.cs) gets two columns, separate from `PlaylistId` (the playlist
  a track was played *from*):
  - `SeedTrackId` (`Guid?`, FK to Tracks, `SetNull` on delete).
  - `SeedPlaylistId` (`Guid?`, FK to Playlists, `SetNull` on delete).
  - At most one is set (the service makes sure).
- `TrackRating`, `TrackRatingValue`, `TrackRatingSource` and `DbSet<TrackRatings>` are deleted, with their model
  config in `CoralDbContext`.
- One migration, `RecommendationSeedOnPlays` (`dotnet ef migrations add`): adds the two columns and their FKs and
  indexes, drops the `TrackRatings` table. No data is moved (no installs to keep).

### API
- `LogPlayRequest` (src/lib/Coral.Dto/History/LogPlayRequest.cs) gets:
  - `SeedTrackId` (`Guid?`): "The track this play was recommended from: More like this, autoplay or a track radio."
  - `SeedPlaylistId` (`Guid?`): "The playlist this track was suggested for (playlist recommendations)."
  - Both set: 400 ApiError. A seed track that is not in the library, a seed track equal to `TrackId` (a radio's
    first track), or a playlist that is not the user's: dropped, as `PlaylistId` is today. So apps send what they
    have and never fail a play over its seed.
- `POST api/history/plays` description adds one sentence: plays with a seed and a listened time change the
  user's track recommendations.
- `HistoryService.LogPlay` takes a `PlaySeed(Guid? TrackId, Guid? PlaylistId)` record (no new loose parameters),
  and returns a new `LogPlayResult.TwoSeeds` for the 400.
- Removed: `GET/PUT/DELETE api/recommendations/ratings…` (`TrackRatingsController`), `ITrackRatingService` /
  `TrackRatingService` and its DI line, `TrackRatingDto`, `SetTrackRatingDto`, `RatingPlaylistDto`.
- `VERSION` 1.2.0 → 2.0.0: endpoints are removed (docs/versioning.md, breaking).
- Regenerated as CLAUDE.md says: `openapi.json` (dotnet build), `src/clients/Coral.Web/src/api/schema.d.ts`
  (`bun generate-client`), `src/clients/Coral.Desktop/Api/Models.g.cs` (`generate-models.py`).

### The signal, in one place
New `src/lib/Coral.Services/ListeningSignal.cs` holds every constant and the rules:
- `SkipSeconds = 30`. A play is a skip when it does not count and heard < 30 s. A count wins over a skip (a
  40 s track heard for 20 s counts, so it is liked).
- A skip needs the play to be over: `PlayedAt + duration <= now`. The track playing right now (still at 0 s until
  its first report) is no skip.
- `HalfLifeDays = 30`: each signal weighs `0.5^(age / 30 days)`. `WindowDays = 180`: older plays are not read
  (weight under 1/64).
- `MaxSkipWeight = 3`: a track's skip weight is its summed skip weights, at most 3.
- Liked tracks: each track's summed like weights, at most 1. The `MaxLikedTracks = 50` heaviest are used.
- `LikeRadius = 0.2` (cosine distance, as `RecommendationRanker.CloseDistance`). A candidate's like closeness is
  the highest `likeWeight × (1 − distance / LikeRadius)` over the liked tracks, 0 beyond the radius.
- Per list type, a cost added to the ranking (lower is better):
  - Track lists (`RecommendationRanker`, cost in cosine distance, 0 to 0.3): `TrackSkipCost = 0.015` per skip
    weight (at most 0.045), `TrackLikeBonus = 0.01` at full closeness. 0.01 is below the same-artist penalty
    (0.03): a like reorders near neighbours only.
  - Playlist recommendations (`PlaylistRecommendationScorer`, score in mood units, key mismatch 0.3,
    draw temperature 0.1): `PlaylistSkipCost = 0.05` per skip weight (at most 0.15), `PlaylistLikeBonus = 0.03`.
- `record TrackSignal(double Skips, double Liked)` per candidate. `ListeningSignal.Load(context, embeddings, now,
  candidateIds)` reads the signed-in user's seeded plays with a listened time in the window (one query on the
  `(UserId, PlayedAt)` index; no user: empty), the liked tracks' and candidates' embeddings (one
  `GetEmbeddingsAsync` call) and computes the closeness in C# with `PlaylistSpread.CosineDistance`. Candidates with
  nothing are left out of the map. Pure functions (classify a play, decay, closeness) are separate for unit tests.
- The seed of a play is not used for the weight: one signal everywhere.

### Where it is applied
- `RecommendationRanker.Rank` takes an optional `IReadOnlyDictionary<Guid, TrackSignal>`; each candidate's cost
  adds `ListeningSignal.TrackCost(signal)`. The gate and the pool are unchanged, so no track joins a list because it
  was liked.
- `LibraryService.RankPools` loads the signal once for all seeds' candidates when called from
  `GetRecommendationsForTracks` (More like this, autoplay, radio through `GetRadioForTrack`). Playlist pools
  (`GetPlaylistPools`, `GetRecommendationPools` from `PlaylistRecommender`) are built without it, so the playlist
  signal counts once.
- New `ILibraryService.GetListeningSignal(ids)`. `PlaylistRecommender.Recommend` calls it for its candidates and
  passes it to `PlaylistRecommendationScorer.Score`, which adds `ListeningSignal.PlaylistCost(signal)` to each
  score.
- Hidden tracks (`ExcludedTracks`) stay as they are: hidden is gone, skipped is lower.

### Coral.Web
- `QueueItem` (state/atoms.ts) gets `seedPlaylistId`. `item()` in player/engine.ts sets `seedTrackId` to the radio's
  seed for items queued in a radio context (except the seed track itself). More like this and autoplay already set
  `seedTrackId`.
- The playlist page's suggestion rows (pages/Library.tsx) play with `seedPlaylistId` = the playlist.
- `Plays.start` / `PlayRequests.log` (player/plays.ts) take a seed, and the POST sends `seedTrackId` or
  `seedPlaylistId`.
- Play on keeps `seedTrackId` as today (radio items now carry it too). `seedPlaylistId` does not travel through Play on (open question 2).
- Removed: `ui/Rate.tsx`, `lib/ratings.ts`, `RateButtons` in ui/Player.tsx and pages/NowPlaying.tsx, the Like and
  Dislike items and `rate` option in lib/menus.tsx, `useRowRatings` in ui/NowPlaying.tsx, pages/NowPlaying.tsx and
  pages/Library.tsx, TrackRow's `rating` prop and its glyph, `ThumbUp`/`ThumbDown` in ui/icons.tsx, the `.rate` and
  `.rated` CSS, `e2e/ratings.spec.ts` and the ratings routes in `e2e/mock-api.ts`.
- `docs/design/web/README.md`: the "Like and Dislike" section and its two mentions (player bar, More like this row
  menus) are removed.

### Coral.Desktop (only so it builds)
Regenerating `Models.g.cs` drops the rating types Desktop uses, so Desktop stops compiling. Its rating buttons would
also call endpoints that are gone. So this task removes Desktop's Like and Dislike: `ViewModels/Ratings.cs`, the
buttons and menu items that use it, the thumb glyphs, `TrackRatingTests.cs`, `TrackRatingViewTests.cs` and the
fakes. A queue item's seed becomes the seed track's id (`QueueItem.Seed`, `Guid?`); `PlayingSeed` goes with the
buttons. Sending the
seed stays in the Desktop task. (Open question 1.)

iOS keeps its committed generated client and its rating calls answer 404 until the iOS task removes them.

### Copy (every line removed; one line added)
- "Like" → —
- "Dislike" → —
- "Liked" / "Disliked" (row glyph labels) → —
- "Rate this track" → —
- "Coral will recommend more tracks like {title}" → —
- "Coral will recommend fewer tracks like {title}" → —
- "Rating removed" → —
- "Can’t save your rating. Try again." → —
- ApiError "Choose a seed track or a playlist." / "Seed track not found." / "Playlist not found." /
  "No rating to remove." (ratings endpoints) → —
- — → ApiError "Send one seed only." (POST api/history/plays with both seeds)
- Desktop's matching Like/Dislike labels and toasts → —

## Files
- src/lib/Coral.Database.Models: TrackPlay.cs (edit), TrackRating.cs (delete)
- src/lib/Coral.Database: CoralDbContext.cs, Migrations/…RecommendationSeedOnPlays (+ snapshot)
- src/lib/Coral.Dto: History/LogPlayRequest.cs, Models/TrackRatingDto.cs (delete)
- src/lib/Coral.Services: ListeningSignal.cs (new), HistoryService.cs, LibraryService.cs, RecommendationRanker.cs,
  PlaylistRecommender.cs, PlaylistRecommendationScorer.cs, TrackRatingService.cs (delete),
  RecommendationExclusionService.cs (doc comment only)
- src/server/Coral.Api: Controllers/HistoryController.cs, Controllers/TrackRatingsController.cs (delete),
  ServiceCollectionExtensions.cs, openapi.json
- VERSION
- tests/lib/Coral.Services.Tests: ListeningSignalTests.cs (new), RecommendationRankerTests.cs,
  PlaylistRecommendationScorerTests.cs, HistoryListenedTests.cs or HistoryServiceTests.cs, TrackRatingTests.cs
  (delete)
- src/clients/Coral.Web: src/api/schema.d.ts, src/state/atoms.ts, src/player/engine.ts, src/player/plays.ts (+ its
  unit test), src/pages/Library.tsx, src/pages/NowPlaying.tsx, src/ui/NowPlaying.tsx, src/ui/Player.tsx,
  src/ui/TrackRow.tsx, src/ui/icons.tsx, src/lib/menus.tsx, src/index.css, src/ui/Rate.tsx and src/lib/ratings.ts
  (delete), e2e/ratings.spec.ts (delete), e2e/mock-api.ts, a new e2e test for the seed
- src/clients/Coral.Desktop: Api/Models.g.cs, Api/CoralApi.cs, ViewModels/Ratings.cs (delete) and its users;
  tests/clients/Coral.Desktop.Tests: TrackRatingTests.cs, TrackRatingViewTests.cs (delete), Fakes.cs
- docs/design/web/README.md

## How it is tested and measured
1. **Unit tests (ListeningSignalTests)**: the table of plays → skip / neutral / liked (29 s, 30 s, the count
   threshold, a 40 s track at 20 s, no listened time, no seed, a play still going). Decay: a 30-day-old skip weighs
   0.5, a 200-day-old play is not read. Skip weight stops at 3. Closeness: 1 at distance 0, 0 at 0.2 and beyond.
2. **Ranker tests**: candidates at 0.10, 0.11, 0.12 …: one skip moves the first below its near neighbours, three
   skips move it further. A liked track's near neighbour at 0.12 passes one at 0.11, and never one at 0.15
   (seed counts most). A playlist scorer case: a skipped candidate drops in `Score`'s order.
3. **Service tests** (in-memory SQLite, embeddings substituted as in RecommendationExclusionTests): plays logged with
   `HistoryService.LogPlay` + `UpdateListened` change `GetRecommendationsForTrack`'s order. Plays without a seed,
   without a listened time, or by another user change nothing. Seed rules: both seeds → TwoSeeds, an unknown seed or
   seed == track is dropped, a deleted seed track sets the column to null.
4. **Real library (the measure)**: `.kiruna/scratch-api.sh`, sign in, pick a seed track with a full More like this
   list. Save the top 15. Log plays with `seedTrackId` for list places 1 and 2 at 5 s (skips), and a full listen of
   place 12 (liked). Fetch again: 1 and 2 fall, tracks near 12 rise a few places, the rest of the list stays the
   seed's. Same for a playlist's suggestions with `seedPlaylistId`. The before/after lists go to the task with
   show_code.
5. **Coral.Web**: `bunx eslint .`, the plays unit test, `bun run e2e` (a new test: playing a More like this row and
   a playlist suggestion sends `seedTrackId` / `seedPlaylistId` in the POST; the player bar has no Like/Dislike).
   A screenshot of the player bar and Now playing without the buttons.
6. **Desktop**: `dotnet build` and `dotnet test tests/clients/Coral.Desktop.Tests`. All of `dotnet test`.

## Decisions (open questions, approved 2026-12-21 with these defaults)
1. Desktop's Like/Dislike is removed here, so Desktop builds after `Models.g.cs` is regenerated. The Desktop task
   then only sends the seed. Other choice: keep the rating types hand-written in Desktop until its task (dead code).
   Decided: remove.
2. `seedPlaylistId` stays on this device: a playlist suggestion moved with Play on loses its seed. Adding it to
   the Play on queue item is a small API addition that Desktop and iOS then carry too. Decided: leave it out for now.
3. A deleted seed track or playlist sets the seed to null, so those plays stop being signals. Decided: accept.
4. A track both skipped and liked gets both effects (a fresh like mostly cancels one skip). Decided: accept.
5. Decided: first guesses, tuned on the real library in step 4, with the before/after lists on the task. They were tuned on the real library in step 4. The first guesses (track skip 0.03, like 0.02, playlist
   skip 0.1, like 0.05) were too strong: there the top 15 of More like this lie within about 0.02, so one skip
   moved a track from 2 to 22 and a like moved a track from 12 to 1. Now: one skip moves place 5 to 7, three skips
   move place 2 to 26, a like moves place 12 to 11, and 14 of the new top 15 were in the old top 20.
