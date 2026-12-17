# 319: playlist recommendations follow the playlist's own range, plus a tool that measures them

## Goal

Step 2 of a per-user taste profile. Server only, no new UI. 317 (PR #197) stays: its BPM gate, mood fit, key check,
key and artist spread, and weighted-random draw.

A playlist is a range. The user's "rollin" playlist (64 tracks) has outliers ("Together Again" by Urbandawn, "Deepee
(DJ Marky & XRS Remix)" by Total Science) about 4× farther from the playlist's centre than its core tracks, kept on
purpose to keep it fresh. The 50 library tracks nearest the rollin centre are almost all core rollers, so a list built
around the centre loses that variety.

After this task:

- Every playlist track is a seed, the outliers too.
- The list keeps the playlist's own spread: as many picks near the core and at the edges as the playlist has, and
  nothing farther from the centre than the playlist's farthest track.
- A Coral.Cli command measures recommendations on any server's data, read-only, and prints a short report.
- Same endpoint (`GET /api/playlists/{playlistId}/recommendations`), same response, no client change.

Track radio and album/track "More like this" stay as they are.

## How 317 builds the list today

`UserPlaylistService.GetRecommendations`:

1. Loads the playlist's entries, newest first.
2. `PlaylistRecommendationScorer.ChooseSeeds`: **20 seeds**, the 5 newest always in, the other 15 drawn weighted
   toward recent adds. So in a 64-track playlist about two thirds of the tracks are not seeds on a given call, and
   an outlier is a seed only now and then.
3. `LibraryService.GetRecommendationPools(seeds)`: one DuckDB scan for all seeds (`GetSimilarTracksForTracksAsync`,
   400 per seed, cosine distance ≤ 0.3), hidden tracks removed, each seed's pool ranked by `RecommendationRanker`.
4. Pools merged (most seeds first, then best rank = `EmbeddingRank`), playlist tracks and songs removed.
5. `GetMoodFeatures`, `GetFeatureSpread`, `Score` (BPM gate, mood fit, key check), `Pick` (50, drawn).

There is no playlist centre in 317. Nothing limits how far from the playlist a pick may be, and nothing balances core
and edge.

## What changes

### 1. Every track is a seed

`ChooseSeeds` goes, with `NewestSeeds` and `SeedRecencyScale`. The seeds are all the playlist's distinct tracks, up to
`MaxSeeds = 100`. A playlist with more than 100 tracks uses 100 drawn at random (with the call's `Random`, so a seed
gives the same list). The rest of steps 3 to 5 stays.

`GetSimilarTracksForTracksAsync` already scores every seed in one scan, one column per seed, so 60 seeds cost one scan
with 60 columns. I time it (see Tests). If a 60-track playlist is much slower than 317's 20 seeds, the per-seed pool
for playlists gets smaller (`PoolSize` 400 → 400 × 20 / seeds, at least 50) and I say so on the task.

### 2. The list keeps the playlist's spread

New: `src/lib/Coral.Services/PlaylistSpread.cs`, a static class with records (no tuples).

- **Centre.** The mean of the playlist tracks' embeddings, each scaled to length 1. Distance = cosine distance, as the
  embedding search uses.
- **The playlist's own distances.** For each playlist track, its distance to the centre of the *other* tracks
  (leave-one-out). Counting a track in its own centre makes it look closer than any library track; in a 10-track
  playlist that bias is large.
- **Bands.** The playlist's distances cut into `Bands = 4` equal-count bands at their quartiles. Band 1 is the core,
  band 4 the edge, up to the farthest track. A playlist with fewer than 8 tracks with embeddings uses
  `count / 2` bands (at least 1). Fewer than 2 tracks with embeddings: no spread step, the list is 317's.
- **Limit.** A candidate farther from the centre than the playlist's farthest track is dropped before scoring.
- **Quota.** Each band gets the same share of the 50 picks as the playlist's tracks in it (a quarter each with 4
  bands; rounding goes to the core bands first).

Records:

- `SpreadBands(IReadOnlyList<double> UpperEdges)`: band i holds distances up to `UpperEdges[i]`; the last edge is the
  limit.
- `PlaylistSpreadResult(float[] Centre, IReadOnlyList<double> PlaylistDistances, SpreadBands Bands)`.

Methods (pure, tested on fake vectors): `Centre`, `CosineDistance`, `LeaveOneOutDistances`, `Bands`, `BandOf`,
`Quotas(SpreadBands bands, int limit)`.

`PlaylistCandidate` gets `int Band` (0 when there is no spread step). `PlaylistRecommendationScorer.Pick` gets an
optional `IReadOnlyList<int>? quotas`: at each pick only candidates in a band with quota left take part in the draw.
When no candidate is left in any band with quota left, the remaining picks come from all bands (still inside the
limit), so a band with few candidates does not shorten the list. Without quotas, `Pick` works as in 317 (its tests
stay).

The score is unchanged: the mood fit, key check and draw decide *which* tracks in a band; the bands decide *how many*
from the core and from the edge.

### 3. Distances from DuckDB

`IEmbeddingService` gets:

- `GetEmbeddingsAsync(IReadOnlyCollection<Guid> trackIds)` → `Dictionary<Guid, float[]>` (the query `FindSeeds`
  already runs).
- `GetDistancesAsync(float[] point, IReadOnlyCollection<Guid> trackIds)` → `Dictionary<Guid, double>`: one scan with
  `array_cosine_distance` against the centre, kept for the given ids. Candidates without an embedding are left out
  (all candidates come from the embedding search, so this is only a track deleted in between).

### 4. One recommender for the endpoint and the tool

New: `src/lib/Coral.Services/PlaylistRecommender.cs` (scoped, uses `ILibraryService` and `IEmbeddingService`):

```csharp
public sealed record PlaylistRecommendationResult(IReadOnlyList<Guid> TrackIds, PlaylistSpreadResult? Spread);

Task<PlaylistRecommendationResult> Recommend(IReadOnlyList<Guid> playlistTracks, Random random, int limit = 50);
```

It holds steps 1 to 5 above with the spread step between merge and score. `UserPlaylistService.GetRecommendations`
keeps the ownership check and the seed parameter, calls `Recommend`, and loads the DTOs as now. The measuring tool
calls `Recommend` with a playlist minus one track, so it measures exactly what the endpoint does, with nothing saved.

### 5. The measuring tool: `coral measure-recommendations`

New: `src/tools/Coral.Cli/Commands/MeasureRecommendationsCommand.cs`, pure maths in
`src/lib/Coral.Services/RecommendationMetrics.cs` (so `Coral.Services.Tests` can test it).

```
coral measure-recommendations --data <folder> [--playlist <id>]... [--classify <id>,<id>,...]... [--seed 1] [--max-held-out 100]
```

- `--data`: the server's data folder (`coral.db`, `embeddings.db`). Opened read-only: SQLite with `Mode=ReadOnly`,
  DuckDB with `ACCESS_MODE=READ_ONLY`, and the command never calls `EmbeddingService.InitializeAsync` (which creates
  tables). DuckDB refuses a file another process has open for writing, so on a running server the operator copies
  the two files to a folder first. The report says so when the open fails.
- `--playlist`: playlists to measure (any user's). None given: all playlists with at least 5 tracks.
- **Leave-one-out per playlist.** For each track (up to `--max-held-out`, drawn with `--seed`): hide it, call
  `Recommend` on the rest with `new Random(seed)`, and record the hidden track's place in the list. Recall@10 =
  share found in the first 10 picks, recall@50 in the 50. Hidden tracks the user hid from recommendations
  (`ExcludedTracks`, with `CurrentUserId` set to the playlist's owner) are counted apart.
- **Distances.** The playlist's own leave-one-out distances to its centre, next to the picks' distances to the
  centre of the playlist minus the hidden track (pooled over all runs): the 25th, 50th, 75th, 90th percentile and
  the max, and the share of picks farther than the playlist's farthest track.
- **Time.** Mean and slowest `Recommend` call.
- **Which playlist a track belongs to.** For each `--classify` group: every track in exactly one of the group's
  playlists is assigned to the playlist whose centre is nearest, its own playlist's centre made without it
  (leave-one-out nearest centre). Accuracy on embeddings (cosine distance) and on the five mood values (scaled by the
  library spread, as the scorer does; Euclidean). Tracks in two of the group's playlists, or without an embedding or
  mood values, are skipped and counted.

Output, plain text (the numbers are made up):

```
Playlist rollin (64 tracks, 64 measured)
  Recall@10: 9%  Recall@50: 31%
  Distance to centre    p25   p50   p75   p90   max
    Playlist           0.06  0.08  0.11  0.16  0.27
    Picks              0.07  0.09  0.12  0.17  0.26
  Picks past the playlist's farthest track: 0%
  Time per call: 0.21 s (slowest 0.34 s)

Playlist group :( / :o / :D (130 tracks, 2 skipped)
  Embeddings: 75%  Mood: 70%
```

Copy (every line is new, "—" → after):

- — → "Playlist {name} ({n} tracks, {m} measured)"
- — → "Recall@10: {x}%  Recall@50: {y}%"
- — → "Distance to centre" (table header), "Playlist", "Picks"
- — → "Picks past the playlist's farthest track: {x}%"
- — → "Time per call: {x} s (slowest {y} s)"
- — → "Playlist group {names} ({n} tracks, {m} skipped)"
- — → "Embeddings: {x}%  Mood: {y}%"
- — → "{name} has too few tracks." (under 5 tracks)
- — → "Can't open the data. Copy coral.db and embeddings.db to a new folder and use that folder."
- — → "Playlist {id} not found."
- Command description: — → "Measure playlist recommendations"

Registered in `Program.cs` with `UserPlaylistService`'s dependencies it needs (`PlaylistRecommender`).

## Files

- `src/lib/Coral.Services/PlaylistSpread.cs` (new)
- `src/lib/Coral.Services/PlaylistRecommender.cs` (new)
- `src/lib/Coral.Services/RecommendationMetrics.cs` (new)
- `src/lib/Coral.Services/PlaylistRecommendationScorer.cs` (`Band`, quotas in `Pick`; `ChooseSeeds` removed)
- `src/lib/Coral.Services/UserPlaylistService.cs` (calls `PlaylistRecommender`)
- `src/lib/Coral.Services/EmbeddingService.cs` (`GetEmbeddingsAsync`, `GetDistancesAsync`, a read-only open)
- `src/server/Coral.Api/Program.cs` (or where services are registered: `PlaylistRecommender`)
- `src/tools/Coral.Cli/Commands/MeasureRecommendationsCommand.cs` (new), `Program.cs`,
  `Extensions/ServiceCollectionExtensions.cs`
- `tests/lib/Coral.Services.Tests/PlaylistSpreadTests.cs`, `RecommendationMetricsTests.cs` (new)
- `tests/lib/Coral.Services.Tests/PlaylistRecommendationScorerTests.cs`, `PlaylistRecommendationTests.cs`,
  `UserPlaylistServiceTests.cs` (updated)

No API change, so `openapi.json` and `schema.d.ts` stay.

## Tests

Unit (fake vectors, no database):

- `PlaylistSpread`: the centre of two unit vectors; leave-one-out distances are larger than in-centre ones; a playlist
  of 20 core tracks and 2 outliers gives a last band edge at the farthest outlier; quotas for 4 bands and 50 picks
  are 13/13/12/12; fewer than 8 tracks gives fewer bands; one track gives no spread.
- `Pick` with quotas: a pool of 100 core and 100 edge candidates with better scores in the core gives the quota mix
  (not 50 core); a band with too few candidates is filled from the others; without quotas the 317 tests pass as they
  are.
- `RecommendationMetrics`: recall@k on a fixed list; percentiles; leave-one-out nearest-centre accuracy on three
  clear clusters is 100%, and a track that sits in another cluster is counted wrong.

Service tests (real DuckDB, fixed vectors, as `PlaylistRecommendationTests`):

- A playlist of a core cluster and one outlier: a library track near only the outlier can show up (in 317 it could,
  but only when the outlier was drawn as a seed; now with any seed).
- No pick is farther from the centre than the playlist's farthest track.
- Exclusions, playlist tracks and songs stay out; the same seed gives the same list.

`dotnet test tests/lib/Coral.Services.Tests` (one project at a time, for the box's memory).

Real music and the before/after numbers:

- The coral service has 34 albums and no playlists, and its server is main's, and the tool needs the data files,
  which the service does not expose. So, as 317 did: download the coral service's tracks
  (`GET /api/stream/tracks/{id}/file`), register them on a scratch server (own port and data folder), let it analyse.
- Create playlists there: one of about 60 drum & bass tracks with a few outliers (the rollin case), and three smaller
  ones of other moods or genres for the classifier.
- Order of work: first the refactor and the tool with 317's method unchanged (one commit), run the tool on a copy of
  the scratch data → "before". Then the seed and spread change → "after". Both reports go in this plan, with the time
  per call on the 60-track playlist from the tool and from the endpoint.

## Open questions

1. **The classifier.** I use leave-one-out nearest centre. The 75 % / 70 % baseline may come from another method
   (k nearest neighbours, for example); then my numbers are not comparable to it. Say which you used.
2. **Distance space.** Bands use the embedding's cosine distance to the centre, not the mood values. I assume your
   "4× farther" was measured that way.
3. **Bands.** 4 equal-count bands (quartiles). More bands follow the shape more closely but need bigger playlists.
4. **Large playlists.** Up to 100 seeds; a bigger playlist uses 100 drawn at random on each call.
5. **Running on your server.** The tool reads a copy of the data folder. On Docker that means copying `coral.db`
   and `embeddings.db` out of the data volume and running the CLI on the host (it needs .NET 11).
