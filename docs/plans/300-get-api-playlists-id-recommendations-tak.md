# 300: Faster playlist recommendations

## Goal

`GET /api/playlists/{id}/recommendations` answers in under 500 ms for 50 tracks on a library of 28,000 tracks, on the
first call. It returns the same tracks in the same order as today.

## Where the time goes (measured)

The user's server is not reachable from the box, and the `coral` service has only 31 albums. So I built the same
size in the box: a throwaway test (not committed) made a SQLite library of 28,011 tracks (2,800 albums of 10 tracks)
and a DuckDB file with a 1280-float embedding for every track (418 MB, clustered vectors so each seed has 100 hits
under 0.2). It then called the real `UserPlaylistService.GetRecommendations` with the real `LibraryService` and
`EmbeddingService`, and timed each part. Box: 8 vCPU, 3 GB.

The first run was on main before #297. #297 (merged, `39163fef`) is now in this branch, so I ran the test again on
this base (`1fad02ad`). #297 changed only `LibraryService.GetArtist`, and the SQLite numbers are the same: 64 to 68 ms
per 100-track load, 82 to 99 ms for 1,000 ids, `GetPlaylist` 62 to 66 ms, SQLite + filters 0.67 to 0.76 s for 10
seeds. DuckDB was 2.15 to 2.37 s for 10 searches (0.65 s for 3) on this run, with fewer DuckDB threads. The table
below is from the first run.

| Playlist | Total | DuckDB searches | SQLite + filters + mapping | Load playlist (`GetPlaylist`) |
|---|---|---|---|---|
| 3 rows (3 seeds) | 1.06 s | 0.78 s (3 searches) | 0.21 s | 64 ms |
| 24 rows (10 seeds) | 3.3 s | 2.6 s (10 searches) | 0.69 s | 64 ms |
| 53 rows (10 seeds) | 3.3 s | 2.6 s (10 searches) | 0.69 s | 65 ms |

This matches the user's 1.3 s / 4.0 s / 4.2 s, about 1.25 times slower than the box. The time grows with the number of
seeds (capped at 10), not the number of rows. Your guess is right: one search per seed, one after another. Each seed
costs about 0.33 s: 0.26 s in DuckDB and 0.07 s in SQLite.

### DuckDB, per seed (0.26 s)

Measured on the same 28,000 embeddings, 10 seeds:

| Way | Time |
|---|---|
| Today: 10 searches one by one | 2.3 s |
| 10 searches, database kept open | 1.4 s |
| One scan that scores all 10 seeds per row | 0.56 s (0.66 s with a cold open) |
| That scan cut in 2 row slices, run side by side | 0.36 s |
| That scan cut in 4 row slices, run side by side | 0.23 s |
| That scan cut in 8 row slices | 0.42 s |
| Read all vectors into .NET (no maths yet) | 0.95 s |

Two causes:
1. **The database is opened again for every search.** DuckDB.NET 1.1.3 closes the database when its last connection
   closes (`ConnectionManager.ReturnConnectionReference`), so each search starts with an empty buffer pool and reads
   the 418 MB file again. About 0.1 s per search.
2. **Each search reads every row and computes one cosine distance per row.** The maths is about 1.7 µs per pair and
   runs on one thread: 28,000 rows fit in one DuckDB row group (122,880 rows), and DuckDB scans one row group on one
   thread. More DuckDB threads did not help (same times with 2 and 8).

### SQLite, per seed (0.07 s)

`GetRecommendationsForTrack` loads its ~100 candidates with `ProjectToSimpleTrackDto`. SQLite's plan
(`EXPLAIN QUERY PLAN`) first materialises the whole artists subquery (`ArtistWithRoleTrack` joined to
`ArtistsWithRoles` and `Artists`, all 28,000 rows) and the genres subquery, then picks the 100 tracks. So every load
costs about 65 ms however few ids it asks for. For 1,000 ids it is 85 ms. #297 left this as it is: it changed how
`GetArtist` finds an artist's albums and did not touch `ProjectToSimpleTrackDto` or the track loads. Excluded tracks and favourites are 0 to 2 ms.
`GetPlaylist` (64 ms) has the same cost, plus mosaics and artwork the recommendations don't need.

## What changes

1. **One DuckDB scan for all seeds** (`EmbeddingService.GetSimilarTracksForTracksAsync(seeds, limit, maxDistance)`).
   The seeds' vectors are read once. One query per row slice computes `array_cosine_distance` against every seed and
   keeps each seed's nearest `limit + 1` with `min_by(track_id, distance, n)`. The slices split the table by `rowid`
   and run side by side on their own connections, at most `min(Environment.ProcessorCount, 4)` of them (8 was slower
   than 4 here). The results are merged per seed: the seed itself left out, sorted by distance, the first `limit`
   kept, then cut at `maxDistance`. That is exactly what `GetSimilarTracksAsync` returns today for each seed. A seed
   with no embedding gets an empty list and the same warning. `GetSimilarTracksAsync` stays as it is (album
   recommendations use it).
2. **Keep the embeddings database open.** `EmbeddingService` (a singleton) opens one connection in `InitializeAsync`
   and keeps it until the app stops (it becomes `IDisposable`). Every other connection then shares the open database
   and its buffer pool. This helps every DuckDB call, inference writes included. Cost: DuckDB keeps the embedding
   blocks it has read in memory (up to about the file size, here 418 MB). See open questions.
3. **Batch the SQLite side** (`LibraryService.GetRecommendationsForTracks(seeds)`). One excluded-tracks query, one
   track load for all seeds and candidates (about 85 ms for 1,000 ids), one favourites pass. Then each seed's list is
   built by the same code as today, moved without change into a private helper: excluded tracks out, identical
   distances out, the seed's own release out, the same song only once. `GetRecommendationsForTrack(id)` calls the
   batch with one seed, so More like this, radio and playlists keep one code path.
4. **Lighter playlist load in `UserPlaylistService.GetRecommendations`.** It reads only the owned playlist's track ids
   and added dates, and gets the tracks for the song keys with `GetTracksById`. No mosaics or artwork. Then it calls
   `GetRecommendationsForTracks` once and scores the seeds in the same order as today (`Seeds`, then `BestRank`,
   then the first seen).

Expected on the box: DuckDB ~0.25 s, SQLite ~0.1 s, the rest a few ms. About 0.35 to 0.4 s, and on the user's server
(about 1.25 times slower) about 0.45 to 0.5 s. I will measure it again with the same throwaway test after the change
and put the numbers on the task. If it stays over 500 ms, the next step is the SQLite track load (see open questions).

### Same results

- Each seed's DuckDB list is the same exact top 100 under 0.2, with the same distances (the same DuckDB function on
  the same vectors). No approximate index is used.
- One change at exact ties: today two tracks at the exact same distance come back in DuckDB's order, which is not
  fixed. The batch sorts ties by track id. `LibraryService` already keeps only the first of tracks with identical
  distances, so which one is kept becomes fixed. Tracks with different distances keep their order.

### Not done

- An HNSW index (DuckDB `vss`): approximate, so results could change, and it needs an extension download.
- Computing distances in .NET: reading the vectors out of DuckDB alone takes 0.95 s.
- Pre-normalised vectors or stored norms: faster maths, but the float results differ a little, which can reorder
  near ties and move tracks across the 0.2 cut.
- A cache of results: the first call would stay slow.

## Files

- `src/lib/Coral.Services/EmbeddingService.cs`: `GetSimilarTracksForTracksAsync` on `IEmbeddingService`, the kept-open
  connection, `IDisposable`.
- `src/lib/Coral.Services/LibraryService.cs`: `GetRecommendationsForTracks` on `ILibraryService`; the body of
  `GetRecommendationsForTrack` moves into a per-seed helper used by both.
- `src/lib/Coral.Services/UserPlaylistService.cs`: lighter playlist load, one batched call.
- `src/lib/Coral.Services/RecommendationExclusionService.cs`: its doc comment names the method every track
  recommendation goes through.
- Tests in `tests/lib/Coral.Services.Tests`: `EmbeddingServiceTests.cs`, `LibraryServiceTests.cs`,
  `UserPlaylistServiceTests.cs`.

No API, DTO or `openapi.json` change. No client change.

## Tests

No timing assertions, no sleeps.

1. **Golden test, written and committed first, on today's code.** Real `EmbeddingService` (a temp DuckDB file) and
   real `LibraryService` and `UserPlaylistService` on the test SQLite database. Fixed vectors for the test tracks, so
   several are under 0.2 of each other. The playlist holds two tracks from different albums, close enough that each
   is in the other's DuckDB list. One candidate is hidden by the user (excluded track). One candidate is the same song
   as a playlist track on another release. The test asserts the exact list of ids today's code returns, and that
   neither playlist track, the excluded track nor the other release is in it. The same test must pass unchanged
   after the change.
2. **Batch equals one by one** (`EmbeddingServiceTests`): 300 seeded random vectors, 10 seeds (one without an
   embedding), small `limit` and a `maxDistance` that cuts some. `GetSimilarTracksForTracksAsync` returns for each seed
   exactly what `GetSimilarTracksAsync` returns, with at least 2 slices so the merge is covered.
3. **Library batch equals single** (`LibraryServiceTests`): for each seed, `GetRecommendationsForTracks([...])[seed]`
   equals `GetRecommendationsForTrack(seed)`, with an excluded track in the candidates.
4. `UserPlaylistServiceTests.GetRecommendations_...`: mocks move from `GetRecommendationsForTrack` to the batch. Same
   assertions.
5. `dotnet test` for the whole solution.

## Overlap with other tasks

- **#289** (ranking in `LibraryService.GetRecommendationsForTrack`, not approved): I move that method's body into a
  per-seed helper without changing a line of its filters. #289's ranking change would go into that helper and apply
  to the batch too. If #289 needs more candidates per seed, it changes the `limit` passed to the batch.
- **#297** (faster artist request) is merged and in this branch. It rewrote `LibraryService.GetArtist` only. My
  change touches other methods in the same file (`GetRecommendationsForTrack`, a new batch method), so nothing
  overlaps. On main today, `ProjectToSimpleTrackDto` still materialises the artists and genres subqueries for every
  track load. `.AsSplitQuery()` on it loads 100 tracks in 5 to 7 ms in place of 65 ms (same rows), but 1,000 tracks
  take 190 to 270 ms in place of 85 ms.

## Open questions

1. **Memory from keeping DuckDB open.** It holds the embedding blocks it reads, up to about the file size (418 MB
   here for 28,000 tracks), until the server stops. Without step 2 the first call is about 0.1 s slower. I assume this
   is fine for a server; say if you want a memory cap (`memory_limit`) or to drop step 2.
2. **If the result is still over 500 ms on your server**, the next cut is the SQLite track load (85 ms): load the
   tracks in chunks of about 100 with `.AsSplitQuery()` (about 5 ms each here). I will only do this if the measure
   after the change asks for it.
3. **Slices**: I cap the side-by-side slices at 4, from the box's numbers. A server with fewer cores gets fewer.
