# 317: playlist recommendations re-ranked by mood, valence, energy and key; New recommendations gives a new set

## Goal

Playlist "More like this" (`GET /api/playlists/{playlistId}/recommendations`) today takes the 10 newest tracks as
seeds, merges their embedding neighbours and sorts by "how many seeds named it, then best rank". The list is the same
on every call, so the refresh button ("New recommendations") shows the same songs, and older tracks never act as seeds.

After this task:

- Seeds come from the whole playlist, weighted toward recent adds.
- Their embedding neighbours form the candidate pool (as now), re-ranked with the method the user approved on
  2026-12-17: BPM gate, mood fit to the 3 nearest playlist tracks, key as a check, spread over key and artist.
- The list is drawn from the ranked pool at random, weighted by score. Each call gives a new set; the best matches
  stay likely.
- Same endpoint, same response (`List<SimpleTrackDto>`). Web, Desktop and iOS get it with no client change.

Track radio and album/track "More like this" stay as they are (`RecommendationRanker` and
`LibraryService.GetRecommendationsForTracks` keep their behaviour).

## The approved method (proof of concept, 2026-12-17)

The reference for the scoring is the user's proof-of-concept script below (Python, read-only on coral.db, playlist
":("). It is a reference, not code to copy into Coral. It scored the whole library (28,677 rated tracks) against
":(" (44 liquid drum & bass tracks) with the stored features only. 16,194 tracks passed the BPM gate. 25 picks came
out, all drum & bass, in 16 different keys, by artists the playlist already has. The user called it "great
recommendations".

```python
import sqlite3, os, re, statistics as st, sys
db = os.path.join(os.environ['LOCALAPPDATA'], 'Coral', 'coral.db')
con = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
PL = '3BAA1E72-3846-4AF9-B667-89FFACE4B684'
F = ['MoodAggressive','MoodRelaxed','MoodHappy','Valence','Energy']
rows = con.execute(f"""select t.Id, t.Title, coalesce(t.ArtistTag,''), a.Name, t.AlbumId, coalesce(g.Name,''), t.MusicalKey, t.Bpm, {','.join('t.'+f for f in F)}
 from Tracks t join Albums a on a.Id=t.AlbumId left join Genres g on g.Id=t.GenreId
 where {' and '.join('t.'+f+' is not null' for f in F)}""").fetchall()
pl_ids = {r[0] for r in con.execute("select TrackId from PlaylistTracks where PlaylistId=?", (PL,))}
T = {r[0]: r for r in rows}
pl = [T[i] for i in pl_ids if i in T]
sd = [st.pstdev([r[8+j] for r in rows]) for j in range(5)]
def vec(r): return [r[8+j]/sd[j] for j in range(5)]
def song(r):
    t = re.sub(r'\s*[\(\[].*', '', r[1]).lower().strip()
    return t.split(' - ', 1)[1] if ' - ' in t else t
def cam(k):
    m = re.fullmatch(r'(\d{1,2})([AB])', k or '')
    return (int(m[1]), m[2]) if m else None
def kdist(a, b):
    if not a or not b: return None
    d = abs(a[0]-b[0]); d = min(d, 12-d)
    return d + (a[1] != b[1])
pl_keys = [cam(r[6]) for r in pl if cam(r[6])]
pl_vecs = [vec(r) for r in pl]
pl_songs = {song(r) for r in pl}
bpms = [r[7] for r in pl if r[7]]
lo, hi = min(bpms)*0.98, max(bpms)*1.02
def bpm_ok(b): return b and any(lo <= t <= hi for t in (b, b*2, b/2))
out = []
for r in rows:
    if r[0] in pl_ids or song(r) in pl_songs or not bpm_ok(r[7]): continue
    v = vec(r)
    ds = sorted(sum((x-y)**2 for x, y in zip(v, p))**0.5 for p in pl_vecs)
    mood = sum(ds[:3]) / 3                     # mean distance to the 3 nearest playlist tracks
    k = cam(r[6])
    near = sum(1 for p in pl_keys if (kdist(k, p) or 99) <= 1) / len(pl_keys) if k else 0
    key_pen = 0 if (k and near >= 0.05) else 0.3   # compatible: within 1 Camelot step of 5%+ of the playlist
    out.append((mood + key_pen, mood, near, r))
out.sort(key=lambda x: x[0])
picked, artists, albums, songs = [], {}, set(), set()
keys = {}
pool = [c for c in out[:600]]
while pool and len(picked) < 25:
    best = min(pool, key=lambda c: c[0] + 0.06*keys.get(c[3][6], 0) + 0.05*artists.get(c[3][2], 0))
    pool.remove(best); r = best[3]
    if r[4] in albums or song(r) in songs: continue
    picked.append(best); albums.add(r[4]); songs.add(song(r))
    artists[r[2]] = artists.get(r[2], 0) + 1; keys[r[6]] = keys.get(r[6], 0) + 1
print(f"library rated: {len(rows)}, playlist rated: {len(pl)}, BPM gate {lo:.0f}-{hi:.0f} (or half/double), passed: {len(out)}")
print(f"{'#':>2} {'score':>5} {'mood':>4} {'key%':>4}  {'title':32} {'artist':24} {'genre':12} {'key':>3} {'bpm':>3} agg  rel  hap  val en")
for i, (s, m, n, r) in enumerate(picked, 1):
    print(f"{i:>2} {s:5.2f} {m:4.2f} {n*100:4.0f}  {r[1][:32]:32} {r[2][:24]:24} {r[5][:12]:12} {r[6] or '-':>3} {r[7] or 0:3.0f} {r[8]:.2f} {r[9]:.2f} {r[10]:.2f} {r[11]:.1f} {r[12]:.1f}")
```

What Coral takes from it:

1. **BPM gate.** A candidate passes when its BPM, half or double is within the playlist's BPM range, widened by 2 %
   (min × 0.98 to max × 1.02).
2. **Mood fit.** Features `MoodAggressive`, `MoodRelaxed`, `MoodHappy`, `Valence`, `Energy`, each divided by its
   population standard deviation over the library's **rated tracks** (tracks with all five values, as the script's
   `rows`), so 0-1 moods and 1-9 valence/energy weigh alike. Fit = the mean Euclidean distance to the candidate's 3
   nearest rated playlist tracks. Lower is better.
3. **Key as a check.** A candidate is key-compatible when it is within 1 Camelot step (`MusicalKeys.Distance` ≤ 1:
   same letter ±1, or the relative major/minor; the script's `kdist`) of at least 5 % of the playlist's keyed
   tracks. Not compatible, or no key: add 0.3. Key is never a score by "how many playlist tracks are near" (that put
   20 of 25 picks in 4A, the problem plan #289 measured).
4. **Spread.** Picks are made one at a time. Each earlier pick in the same key adds 0.06, each by the same artist adds
   0.05. One track per album. No song twice, and no song already in the playlist (the script's `song()`, see Song
   de-dupe).

Where Coral differs from the script on purpose:

- **Candidates.** The script scores the whole library. Coral scores only the embedding pools of the playlist's seeds
  (the task keeps the embedding search, which hears vocals and sound).
- **Missing values.** The script drops tracks without all five values and fails tracks without a BPM. Coral keeps
  them, as the task asks: a candidate with no BPM skips the gate (a playlist with no BPM skips it too), and unrated
  candidates mix in by embedding order (see below). A playlist with no keyed tracks skips the key check (the script
  would divide by zero).
- **Fewer than 3 rated playlist tracks.** The mean is over those there are (the script divides by 3 regardless).
- **Artists.** The script counts the raw artist tag string. Coral counts each main artist id (a "A & B" credit counts
  for A and for B). The key spread counts only known keys (the script also counts "no key" as one key).
- **The pick.** The script takes the lowest cost each time from the best 600, 25 picks. Coral draws from the 10
  lowest costs, weighted (below), 50 picks, so each refresh differs.

## What changes

### New: `src/lib/Coral.Services/PlaylistRecommendationScorer.cs`

A static class next to `RecommendationRanker`, with records for inputs (no tuples) and named, documented constants
in the same style.

Records:

- `MoodFeatures(string? MusicalKey, double? Bpm, float? MoodAggressive, float? MoodRelaxed, float? MoodHappy,
  float? Valence, float? Energy)`: what the scorer knows about a track. Any value may be null.
- `FeatureSpread(double MoodAggressive, double MoodRelaxed, double MoodHappy, double Valence, double Energy)`: the
  standard deviations over the library's rated tracks. A spread of 0 or unknown counts as 1.
- `PlaylistCandidate(Guid TrackId, Guid AlbumId, IReadOnlyCollection<Guid> MainArtistIds,
  string SongKey, MoodFeatures Features, int EmbeddingRank)`: a track from the seeds' pools.
  `EmbeddingRank` is its place in today's merged order (most seeds first, then best rank).
- `PlaylistProfile(IReadOnlyList<MoodFeatures> Tracks)`: the playlist's tracks.
- `ScoredCandidate(PlaylistCandidate Candidate, double Score)`.

Constants: `BpmRangeMargin = 0.02`, `NearestTracks = 3`, `KeyMaxSteps = 1`, `KeyMinShare = 0.05`,
`KeyMismatchPenalty = 0.3`, `SameKeyPenalty = 0.06`, `SameArtistPenalty = 0.05`, `DrawWindow = 10`,
`DrawTemperature = 0.1`, `UnratedStep = 0.002`.

Methods:

- `Score(PlaylistProfile playlist, FeatureSpread spread, IEnumerable<PlaylistCandidate> candidates)`: drops
  candidates that fail the BPM gate and scores the rest (fit + key penalty).
- `Pick(IReadOnlyList<ScoredCandidate> scored, int limit, Random random, int window = DrawWindow)`: the spread and
  the weighted draw (below). A window of 1 is the script's plain lowest-cost pick (used by the parity test).
- Small public helpers the tests call directly: `PassesBpmGate`, `MoodFit`, `KeyCompatible`.

**Tracks with missing features.** A candidate is "rated" when it has all five mood values (the playlist side counts
only its rated tracks for the fit). Unrated candidates still get the BPM gate and the key penalty, and their base
fit is the upper quartile (75th percentile) of the rated candidates' fits plus `UnratedStep` × their place in
embedding order among the unrated. So they mix in below the best rated matches, in embedding order. When nothing is
rated (library not analysed yet, or a playlist of unrated tracks) the quartile is 0, and the score is the embedding
order alone: the list is today's order, with the spread and the draw on top.

**The draw.** At each pick: every remaining candidate's cost = score + 0.06 × earlier picks in its key + 0.05 ×
earlier picks by each of its main artists. Candidates from an album already picked, or with a song key already
picked or in the playlist, are skipped. Among the `DrawWindow` (10) lowest costs, one is drawn with weight
`exp(-(cost - lowest) / DrawTemperature)`. With 0.1, a candidate 0.1 worse is about a third as likely as the best,
and a key mismatch (0.3) is about 1/20 as likely. Repeat until 50 picks or the pool is empty. The window keeps each
pick close to the best one left; the weights keep the best likely.

The penalties and the window are starting points (the script's values for the penalties). I tune them only if the
real-music check shows a problem, and say so on the task.

### Song de-dupe

`LibraryService.SongKey` (title + main artists) stays for the other lists. The scorer uses the script's `song()` as a
`SongKey` helper in the scorer file: the title, lower case, cut at its first `(` or `[` (with the space before it),
trimmed; when what is left has " - " (an untagged "Artist - Title" file), the part after the first " - ". The key is
the title alone, with no artists, as in the script: an untagged file's artist is "Unknown Artist", so an artist in the
key would miss it. Example: "Blank Pages (Original Mix)" by Halogenix and the untagged "Halogenix - Blank Pages" both
give "blank pages". Two different songs with the same title (for example "Intro") count as one; the script accepts
that, and it only drops a track from the list.

### `src/lib/Coral.Services/LibraryService.cs`

- New `GetRecommendationPools(IReadOnlyCollection<Guid> trackIds)`: the ranked track ids per seed. This is today's
  `GetRecommendationsForTracks` up to the ranking (DuckDB search, `ExcludedTracks`, `RankRecommendations`), with no
  DTO load. `GetRecommendationsForTracks` calls it and then loads the DTOs as now, so radio and album/track lists do
  not change.
- New `GetMoodFeatures(IEnumerable<Guid> trackIds)`: per track the album, main artists (id and name), title and
  `MoodFeatures`, in one query (like `GetRankingInfo`).
- New `GetFeatureSpread()`: one aggregate query over `Tracks` with all five values (as the script), AVG(x) and
  AVG(x × x) for each feature, giving the population standard deviations. SQLite has no STDEV, so it is
  sqrt(E[x²] − E[x]²). It runs on each request (one scan of 28k rows, a few ms); I measure it on the scratch
  server and only cache it if it is slow.

### `src/lib/Coral.Services/UserPlaylistService.cs` (`GetRecommendations`)

1. Load the playlist entries (as now). No entries: empty list.
2. **Seeds:** up to `RecommendationSeeds = 20` (was 10). The 5 newest adds are always seeds. The other 15 are drawn
   without repeats from the rest of the playlist with weight `1 / (1 + i / 10)`, where `i` is the place in
   newest-first order. A playlist of 20 tracks or fewer uses them all.
3. `GetRecommendationPools(seeds)`; merge into candidates as now (most seeds, then best rank → `EmbeddingRank`),
   minus tracks in the playlist and songs in the playlist (now by the scorer's `SongKey`). `ExcludedTracks` stay out
   (filtered in the pools, as now).
4. `GetMoodFeatures` for playlist tracks and candidates, `GetFeatureSpread`, then `Score` and `Pick(limit: 50)`.
5. Load `SimpleTrackDto`s for the 50 picks only (`GetTracksById`, which maps favourites), in pick order.

The interface gets an optional seed: `GetRecommendations(Guid userId, Guid playlistId, int? seed = null)`. With a
seed, one `new Random(seed)` drives both the seed draw and the pick draw, so the same seed and the same library give
the same list. Without one, the server takes `Random.Shared.Next()`.

**First load: random.** Every call without `seed` gives a new set, the first load too. This needs no client change,
so the refresh button in Web, Desktop and iOS gives a new set as soon as the server has this task. A stable first
load would need a client to send a new seed on refresh, and Desktop and iOS would keep showing the same list until
their own tasks.

### `src/server/Coral.Api/Controllers/PlaylistsController.cs`

- `RecommendationsForPlaylist(Guid playlistId, [FromQuery] int? seed)`. Optional; for tests and repeatable lists.
- Summary, before → after:
  - "Tracks like the playlist's that aren't in it, those recommended by most of its tracks first." → "Tracks like the
    playlist's that aren't in it. Each call draws a new set. Send the same seed for the same set."
- `openapi.json` as `dotnet build` writes it, and `bun generate-client` for `src/clients/Coral.Web/src/api/schema.d.ts`
  (the optional `seed` query parameter). No other Coral.Web change: `pages/Library.tsx` `refresh` already fetches
  again.

### Log lines

None new. No copy changes: the button, its label and the page stay.

## Files

- `src/lib/Coral.Services/PlaylistRecommendationScorer.cs` (new)
- `src/lib/Coral.Services/LibraryService.cs`
- `src/lib/Coral.Services/UserPlaylistService.cs`
- `src/server/Coral.Api/Controllers/PlaylistsController.cs`
- `src/server/Coral.Api/openapi.json` (build output)
- `src/clients/Coral.Web/src/api/schema.d.ts` (generated)
- `tests/lib/Coral.Services.Tests/PlaylistRecommendationScorerTests.cs` (new)
- `tests/lib/Coral.Services.Tests/PlaylistRecommendationTests.cs`, `UserPlaylistServiceTests.cs` (updated)

## Tests

`PlaylistRecommendationScorerTests` (fake tracks, no database):

- BPM gate: playlist 170-176; 174 passes, 87 (half) and 348 (double) pass, 140 fails, 178 passes (inside +2 %),
  181 fails, no BPM passes.
- Nearest-3 beats the mean: a playlist of two clusters (calm and dark); a candidate in the calm cluster scores better
  than one at the playlist mean, which sits between the clusters.
- Spread scaling: a valence gap of 1 (on 1-9) and a mood gap of 0.12 (on 0-1) weigh alike when their library spreads
  are 1 and 0.12.
- Key check: 1 step and the relative key are compatible; 2 steps are not (+0.3); no key gets +0.3; a key that only
  one track of 40 is near (under 5 %) is not compatible; a playlist with no keys gives no penalty.
- Key spread: 40 candidates with equal fit, 30 in 4A and 10 spread over other compatible keys; no key has more than
  half of the 20 picks.
- One per album; the same song is picked once (bracketed "(Original Mix)" and an untagged "Artist - Title" file);
  a song already in the playlist is not picked. `SongKey` cases from the script: "Title (VIP) [Remastered]" →
  "title", "Artist - Title (Mix)" → "title".
- Spread: standard deviations come from rated tracks only (a track with only valence does not change them).
- Script parity: a small fixed library (about 30 rated tracks, two clusters, several keys) where every candidate is
  rated, has a BPM and one artist; with a window of 1, the picks equal the script's picks for the same data (the
  expected list comes from the script's scoring run on that data in /job/work, pasted into the test).
- Missing features: unrated candidates are picked after the best rated ones and in embedding order among
  themselves; with nothing rated the list follows embedding order (modulo the draw).
- Draw: two different seeds give different lists from the same pool; the same seed gives the same list; over 200
  seeds the best candidate is picked first most often.

Service tests:

- `PlaylistRecommendationTests` (real DuckDB, fixed vectors): its fixed expected list goes (the order is now a
  draw). It checks with a fixed seed that the playlist's tracks, the excluded track, the playlist song on another
  release and the far track stay out; the same seed twice gives the same list; and a playlist older than 20 tracks
  uses older tracks as seeds too (a track only near the oldest entry can show up).
- `UserPlaylistServiceTests`: the mocked call moves to `GetRecommendationPools` / `GetMoodFeatures`; still checks
  playlist tracks stay out and another user's playlist gives null.
- `dotnet test tests/lib/Coral.Services.Tests` (one project at a time, for the box's memory). Radio and
  `RecommendationRankerTests` must pass unchanged.

Real music (scratch server, own port and data folder, never 5031):

- `tests/Content` is too short to analyse, so download about 60 tracks from the coral service
  (`GET /api/stream/tracks/{id}/file`): about 30 drum & bass and 30 from two other genres, picked by the service's
  genres. Register the folder on the scratch server and let it analyse (embeddings, BPM, key, mood, valence, energy).
- Make a playlist of ~10 drum & bass tracks; call the endpoint twice without a seed and twice with the same seed.
  Check: the two unseeded lists differ, the seeded ones match, and the lists stay drum & bass.
- Post the before (main's list, same playlist) and after lists (title, artist, genre, BPM, key) on the task with
  show_code, and the timing of one call.
- If the box can't analyse the tracks (no Essentia CLI), I say so and run the same check in a test harness against
  the features and embeddings the coral service's API exposes.

## As built

- Built as planned. Script parity: `Pick_WindowOne_MatchesTheScript` runs the scorer with a window of 1 on a fixed
  41-track fake library and gets the same 14 picks as the script's scoring (`/job/work/parity/parity.py`).
- One track per album also applies to the fixture tests: `RecommendationExclusionTests` and
  `PlaylistRecommendationTests` now expect one track from an album where they expected two.
- Real run: a scratch server with 235 tracks from the coral service (about 200 drum & bass, the rest hip hop, rap,
  reggae and trip hop), all analysed in the box. Playlist of 10 liquid drum & bass tracks. Main gives the same 50 on
  every call. This branch gives 17 tracks (one per album: the library has about 20 drum & bass albums), all drum &
  bass, 7 of the top 10 shared between two refreshes; `?seed=42` twice gives the same list. A call takes 0.1-0.17 s.
  In a small library the list is shorter than main's because of one per album; a 28,000-track library has enough
  albums for 50.

## Open questions

1. First load is random too (no client change). Say if you want it stable until refresh; then Web sends a seed on
   refresh, and Desktop and iOS follow in their own tasks.
2. BPM gate on a playlist that mixes half and full time tags (87 and 174) gives a range of 85-177, which with half
   and double lets almost any tempo through. I keep the script's rule. A fix would fold every BPM into one
   octave first; say if you want it.
3. The draw's window (10) and temperature (0.1) are my starting values. The script had none, since it was not random.
4. Seeds: 20, with the 5 newest always in. The task said "weighted toward recent adds" without numbers.
