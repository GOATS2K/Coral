# #289 Plan only: recommendations stay too close to the same key

## Goal

The QA note says track recommendations stay close in key (mostly +1 or +2 on the Camelot wheel), and that
Essentia's key, scale and energy models could help. This task measures whether that holds and why, compares the
options, and recommends one. Nothing is built until the user picks.

## What holds today (read from the code)

- No code reads or stores key, scale, BPM or energy. The indexer ignores `INITIALKEY`/`TKEY` tags.
- Every track recommendation is the cosine distance between 1280-dim Discogs-EffNet track embeddings
  (`EmbeddingService.GetSimilarTracksAsync`, DuckDB `array_cosine_distance`).
- `LibraryService.GetRecommendationsForTrack`: 100 nearest, kept when distance ≤ 0.2, minus hidden tracks, the
  seed's album and repeats of the same song, in distance order. Used by
  `GET /api/tracks/{id}/recommendations`, `GET /api/tracks/{id}/radio` (`GetRadioForTrack`: same list, no two
  from one album in a row) and `GET /api/playlists/{id}/recommendations` (`UserPlaylistService`).
- `GetRecommendationsForAlbum`: 50 nearest per track (first 10 tracks), ≤ 0.25, scored by album. Used by
  `GET /api/albums/{id}/recommendations` and `HistoryService` (`GET /api/history/album-recommendations`).

## How it was measured (outside the repo, in /job/exp, not committed)

- Library: the `coral` scratch service. 300 tracks, 34 albums, 112 artists; 191 tracks Drum & Bass, the rest hip
  hop, rap, trip hop, reggae, electronic. Every file was downloaded through the API; Coral's own track
  recommendations and radio were fetched for all 300 tracks.
- Embeddings: recomputed with Essentia 2.1-beta6 (`essentia-tensorflow`, `discogs_track_embeddings-effnet-bs64-1`,
  output `PartitionedCall:1`, mean over patches). Applying Coral's rule (≤ 0.2, other album, one per song) to them
  gives the same top-10 as Coral's API: 98.6 % overlap over 193 seeds. So the analysis below is Coral's ranking.
- Key: file tags written by **Serato** (the user confirmed; the files also carry Serato's own frames, e.g.
  `serato_analysis`, `serato_markers_v2`). 270 of 300 tracks: `INITIALKEY` in 259 FLAC, `TKEY` in 9 MP3 and 2 WAV,
  all as note names (`Am`, `G#m`, `Eb`). Second source: Essentia `KeyExtractor` with the
  `edma`, `bgate`, `temperley` and `krumhansl` profiles. Camelot distance = steps around the wheel + 1 when
  major/minor differ (0 to 7).
- Energy and mood: Essentia models from <https://essentia.upf.edu/models/> (TensorFlow `.pb`, run through
  `essentia-tensorflow`). Two backbones, each run over the whole track, and small heads on their embeddings; each
  head's prediction is the mean over the track's patches:

  | Model file | Kind | Input | Output used |
  |---|---|---|---|
  | `discogs-effnet-bs64-1.pb` (18 MB) | backbone, Discogs-EffNet style model | 16 kHz audio | 1280-dim embedding (`PartitionedCall:1`) |
  | `mood_aggressive-discogs-effnet-1.pb` | head | EffNet embedding | P(aggressive) |
  | `mood_relaxed-discogs-effnet-1.pb` | head | EffNet embedding | P(relaxed) |
  | `mood_party-discogs-effnet-1.pb` | head | EffNet embedding | P(party) |
  | `danceability-discogs-effnet-1.pb` | head | EffNet embedding | P(danceable) |
  | `engagement_regression-discogs-effnet-1.pb` | head | EffNet embedding | engagement score |
  | `msd-musicnn-1.pb` (3 MB) | backbone, MusiCNN | 16 kHz audio | 200-dim embedding (`model/dense/BiasAdd`) |
  | `deam-msd-musicnn-2.pb` | head, DEAM dataset | MusiCNN embedding | valence and arousal (1 to 9); arousal is the "energy" |

  Each head is 0.5 MB (DEAM 80 KB). Essentia has no key model; key is its DSP `KeyExtractor` (HPCP + key profile).
- Second session (after the user pointed at the essentia.js demo and rbxport): the `coral` library had changed to
  596 tracks in 31 albums, mostly M4A. 116 tracks carry a Serato key tag (all M4A, 99 Drum & Bass, 15 electronic);
  the FLAC files no longer have one. The essentia.js demo, rbxport's rule and the mood models were measured on this
  library with essentia.js 0.1.3 in Node (no Python Essentia wheel for this box's arm64). The recommendation
  tables below are still from the first session's 300 tracks.
- Third session (after the user asked how easy rbxport's key detection is to use): the `coral` library is back to
  the first session's 300 tracks. 270 carry a Serato key tag and 271 a BPM tag. rbxport's own key code
  (`crates/rbl-analysis/src/key.rs`, commit `cbca311`, 10 Dec 2026) was built in /tmp as a small Rust program and
  run on every track.

### Key reliability

| Source vs Serato tag | Same key | Within 1 Camelot step |
|---|---|---|
| Essentia `edma` | 50 % | 68 % |
| Essentia `bgate` (default) | 47 % | 69 % |
| Essentia `krumhansl` | 42 % | 63 % |
| Essentia `temperley` | 23 % | 62 % |
| **rbxport `detect_key`, 44.1 kHz** (third session) | **57 %** | **76 %** |
| rbxport `detect_key`, 16 kHz | 54 % | 77 % |

`edma` and `bgate` agree with each other on 84 %. About a third of the misses are one step away (a fifth or the
relative major/minor). Serato is what DJs check their keys with, so it is the reference here; it is not ground
truth either. Essentia's `edma` matches it on only half the tracks: good enough to spread keys in a list, too
weak to stand in for Serato. All numbers below hold with either source.

#### The essentia.js demo

The demo the user pointed at (<https://mtg.github.io/essentia.js/examples/#/demos/>, "Mood classifiers", source in
`MTG/essentia.js` `examples/demos/mood-classifiers`) does this per file:
1. Decode, mix to mono, resample to 16 kHz.
2. Key: `KeyExtractor` with Essentia's defaults (`bgate` profile, 4096-sample frames, hop 4096, 12-bin HPCP,
   25–3500 Hz, 60 peaks per frame) at 16 kHz, over the whole track.
3. BPM: `PercivalBpmEstimator`.
4. Mood: five full MusiCNN classifiers trained on the Million Song Dataset (`mood_happy`, `mood_sad`,
   `mood_relaxed`, `mood_aggressive`, `danceability`, `*-musicnn-msd-2`, 3.2 MB each), run on 15 % of the track
   (10 % cut at each end, then 3 s patches spread evenly), mean over patches.

The same key method as before, so the gain is small. Re-run here exactly as the demo does it (116 tagged tracks):

| Method vs Serato tag | Same key | Within 1 Camelot step |
|---|---|---|
| Demo: `bgate`, 16 kHz | **54 %** | **82 %** |
| `edma`, 16 kHz, demo settings | 53 % | 80 % |
| `edma`, 44.1 kHz | 45 % | 76 % |
| `edma` 44.1 kHz + rbxport's "prefer minor" (+0.1) | 48 % | 82 % |
| the same without spectral whitening, + "prefer minor" (+0.1) | 53 % | 80 % |

- The demo's `strength` output helps: the more confident half of the tracks matches Serato on 72 %, the less
  confident half on 36 %.
- With 116 tracks, a gap under about 9 points is noise. 16 kHz is at least as good as 44.1 kHz, which suits
  Coral: the embedding pass already decodes to 16 kHz.
- Speed (WASM, one core, 8 jobs at once): key 1 ms per second of audio, so 0.3 s for this library's 5.3-min mean
  track. BPM: about 1.5 s per track.
- "Fairly accurate" holds within one step (82 %, mostly fifths and relative major/minor, which mix well anyway).
  For the exact key, Essentia and Serato agree only about half the time on this music.

#### rbxport (the user's second pointer)

<https://github.com/chrisle/rbxport> (`crates/rbl-analysis/docs/algorithms/key.md`) rewrites Essentia's
`KeyExtractor` in Rust: the same frames, peaks and 12-bin HPCP, whitening applied to every peak alike, the `edma`
profile, and a "prefer minor" rule (+0.1 on every minor key's score). It reports 141 of 155 (91 %) equal to
**Rekordbox's** key; the rule alone takes it from 103 to 141. Against Serato here, the same rule adds only 4–7
points (table above). The method is tuned to Rekordbox. Its 91 % does not carry over to Serato.

rbxport is GPL-2.0-or-later and Coral is Apache-2.0: its docs can guide an own implementation, its code can't be
copied. Its tests (`crates/rbl-db/tests/key_tag.rs`) record what Rekordbox 7.2 writes with "Write the value to the
ID3 tag": `TKEY` in MP3 and AIFF, `INITIALKEY` in FLAC, **nothing in M4A or WAV**, as classic names (`Dbm`) or
Camelot (`12A`) depending on the key notation setting.

#### Running rbxport's key code (third session)

rbxport's current key code is its own front end ("edmkey"), described step by step in
`crates/rbl-analysis/docs/algorithms/key.md`: 4096-sample frames (hop 4096), up to 60 spectral peaks per frame from
25 to 3500 Hz, whitening, a 12-bin HPCP where each peak also credits f/2, f/3 and f/4 (weights 0.6, 0.36, 0.22), a
gate at 0.2 of each frame's top bin, the `edma` profile, then the "prefer minor" rule (+0.1). The bass rules need a
beat grid and are off by default.

Run on the 270 Serato-tagged tracks:
- 57 % same key, 76 % within one step (at 44.1 kHz). Essentia `edma` on the same tracks: 50 % and 68 %. With 270
  tracks a gap under about 6 points is noise, so rbxport is likely a little better, and no worse.
- 16 kHz (the rate Coral's embedding pass already decodes to): 54 % and 77 %, the same within noise.
- Misses by distance: 0 steps 153, 1 step 51, 2 steps 28, 3+ steps 38.
- By genre: Drum & Bass 61 % (191 tracks), trip hop 64 % (14), hip hop 15 % (20).
- Speed: 0.35 s per track at 44.1 kHz, 0.2 s at 16 kHz, one core, after decoding.
- Its 91 % match with Rekordbox (its own test playlist) does not carry over to Serato's keys.

**Is it easy to use in Coral?** Its method is easy to use. Its code is not.
- The code can't go into Coral. rbxport is GPL-2.0-or-later and Coral is Apache-2.0. Linking it or copying it would
  put Coral under the GPL.
- Running it as a separate program is not easy either. rbxport has no key command line tool, its crates are built
  for its own app, and Coral would have to build and ship a Rust binary for every platform, with its source.
- Writing the method again in C# is easy. `key.md` gives every step and number. It needs one FFT (Coral.Inference
  already has one in `MelFrontend.cs`), a peak picker, the HPCP fold, 24 correlations and one rule. About 200 lines.
  It runs on the 16 kHz audio the embedding pass already decodes, so no extra decode.
- The one-off check: the C# version should give the same key as rbxport's own code on at least 90 % of tracks.

**DJ tools as the key source.** Most DJs have analysed their files with Serato, Rekordbox or Mixed In Key, so tags
are the best key source Coral can get, and they cost nothing to read. What each tool writes is to be checked
against real files before building (this library only has Serato's):
- Serato: `INITIALKEY` (FLAC, M4A) or `TKEY` (MP3, WAV, AIFF), note names. Seen here.
- Mixed In Key: writes the key into the file; the notation (Camelot, note names or Open Key) and the field are
  settings. It can also write its 1–10 energy level. To check: which fields it uses.
- Rekordbox: only with "Write the value to the ID3 tag" on, and then `TKEY` (MP3, AIFF) or `INITIALKEY` (FLAC),
  classic names or Camelot; nothing in M4A or WAV (from rbxport's tests, above). Otherwise its collection XML export
  is the only way in (a follow-up, not in this plan).

### Is the note true? Yes.

Camelot distance from each seed to its top-10 recommendations (other albums only, file tags):

| Pairs | n | Mean distance | Same key | ≤ 1 step | ≤ 2 steps |
|---|---|---|---|---|---|
| Coral's top-10 | 1,641 | **1.64** | 21 % | **58 %** | **78 %** |
| Random pairs, other album | 69,256 | 3.12 | 8 % | 23 % | 39 % |
| Same artist, other album | 2,270 | 3.28 | 6 % | 20 % | 35 % |
| Same genre, other album | 33,940 | 3.13 | 8 % | 23 % | 39 % |

- Same artist and same genre carry **no** key effect on their own (3.28 and 3.13 against 3.12 for random pairs).
- Matched on same artist and same genre, Coral's top-10 is 1.48 steps closer than expected
  (95 % CI 1.36 to 1.60, bootstrap over seeds). So almost all of the key effect is left after artist, album and
  genre are taken out.
- Remixes don't explain it: only 14 of 1,724 pairs are versions of the same song; without them the numbers don't move.
- Over all pairs, embedding distance rises with key distance inside every group (same genre, other artist:
  Spearman 0.29; same-key pairs 0.296 apart against 0.380 for pairs 3+ steps apart).

**Why: the embedding itself carries key.** Causal check: 24 tracks were pitch-shifted with rubberband (tempo
unchanged) and embedded again.

| Shift | Distance to the original | Top-10 Camelot distance to the old key | to the new key |
|---|---|---|---|
| none | 0.000 | 1.51 | 1.51 |
| +1 semitone (7 steps on the wheel) | **0.158** | 4.26 | **1.69** |
| +2 semitones (2 steps) | 0.066 | 2.32 | 1.76 |
| −2 semitones (2 steps) | 0.065 | 2.34 | 1.57 |

A one-semitone shift moves a track further than its median nearest neighbour (0.113), and the neighbours follow
the new key. A two-semitone shift (a near key on the wheel) moves it less than one semitone. The model's mel input
keeps pitch, and it treats keys a fifth apart as near. That is exactly the "+1 or +2 on the wheel" pattern.

### What else makes lists feel narrow

- **Empty lists**: 107 of 300 tracks get no recommendations at all with the 0.2 limit. Whole hip hop, reggae and
  trip hop albums have no neighbour under 0.2 outside their own album (MF DOOM's nearest other-album track is 0.303).
  This is mostly the small, Drum-&-Bass-heavy library.
- **Distance limit** (seeds with none / with ≥ 10): 0.2 → 106 / 156; 0.25 → 92 / 183; 0.3 → 68 / 192;
  0.35 → 39 / 201; 0.4 → 23 / 217.
- **Variety**: a top-10 holds 6.2 artists and 5.6 albums on average; 12–14 % are by the seed's own artist.

### Energy and mood models

- The Essentia heads need embeddings from `discogs-effnet-bs64-1`, a different network from Coral's track model.
  On Coral's stored vectors they give noise (`mood_aggressive`: Pearson 0.03 against the right backbone). So they
  need a second full EffNet pass per track; DEAM arousal needs a third network (MusiCNN).
- On this library they don't track energy: Drum & Bass gets lower DEAM arousal (4.63) than hip hop (5.17),
  arousal rises with `mood_relaxed` (Spearman 0.52), and `danceability` is 0.94 ± 0.12 for nearly everything.
- Today's top-10 already sits closer in arousal than random same-genre pairs (0.31 against 0.40).
- Mixed In Key's energy level (if present in the tags) would be a cheaper energy source. This library has none, so
  it is untested.
- So DEAM arousal adds cost, and on this music it adds no signal.

**The demo's MusiCNN mood models** (second session, 358 of the 596 tracks; the rest ran too slowly on tfjs's CPU
backend and were stopped):

| Genre | n | happy | sad | relaxed | aggressive | danceable |
|---|---|---|---|---|---|---|
| Hip hop | 122 | 0.63 | 0.62 | 0.57 | 0.41 | 0.92 |
| Drum & Bass | 167 | 0.45 | 0.42 | 0.54 | **0.57** | 0.90 |
| Pop | 10 | 0.54 | 0.80 | 0.76 | 0.22 | 0.72 |
| Dancehall | 10 | 0.50 | 0.87 | 0.76 | 0.14 | 0.92 |

- These make more sense than DEAM: Drum & Bass is the most "aggressive", and `aggressive` runs against `sad`
  (Spearman −0.76) and `relaxed` (−0.56). `danceability` is again near 0.9 for nearly everything.
- Today's top-10 already sits close in mood. Mean gap, top-10 / same genre other album / any other album:
  aggressive 0.21 / 0.30 / 0.32, relaxed 0.10 / 0.15 / 0.17, happy 0.15 / 0.18 / 0.22.
- So the embedding already carries mood, as it carries key. A mood input would keep lists the same or make them
  narrower, which is the opposite of this note. It could drive a "same mood" or "more energy" radio later.
- Cost: one MusiCNN pass on 15 % of the track. Essentia publishes it as ONNX: `msd-musicnn-1.onnx` (3.2 MB) and a
  head per mood (`mood_aggressive-msd-musicnn-1.onnx`, 80 KB). That fits Coral's fetch by name and hash.
- Not needed to widen keys. Now in scope after all: the user wants the extra picks to stay in the same mood
  (answer 4), and a mood radio later (answer 7).

## Options

All three are run on the same 300 tracks with the same embeddings. "Variety" is a greedy re-rank of the candidates:
each pick costs its distance + 0.03 per earlier pick by the same artist + 0.03 per earlier pick from the same album
(+ 0.3 × its similarity to the closest earlier pick); option B also adds + 0.04 per earlier pick in the same key.

| | Seeds with no list | Seeds with 10 | Artists / list | Albums / list | Keys / list | Mean Camelot distance | Mean embedding distance |
|---|---|---|---|---|---|---|---|
| Today (C) | 106 | 156 | 6.2 | 5.6 | 4.7 | 1.67 | 0.140 |
| A: limit 0.3 + artist/album variety | 68 | 192 | 7.9 | 7.7 | 4.8 | 1.81 | 0.175 |
| B: A + key variety | 68 | 192 | 7.8 | 7.7 | **7.2** | **2.26** | 0.183 |

A gives more and broader lists but doesn't touch key: the neighbours are near in key because the embedding is.
Only a key-aware rank (B) spreads keys, at a small cost in closeness.

### Example lists (file-tag Camelot key in brackets)

**Break – Gun Finger [11A]**
- Today: Arcatype – Interval Dub [1A], Arcatype – Mind Loop [2A], FD – Gorilla Glue [9A], Thread – Groove [9A],
  Kendrick Lamar – Swimming Pools (Primal Bootleg) [1A], Hybrid Minds – Prophecy [12A], FD – LBW [1A],
  Cesco – No Fuss [1A], FD – Deadly Styles [1A], FD – Cold Neon [12A]
- A: Arcatype – Interval Dub [1A], Hybrid Minds – Prophecy [12A], Thread – Groove [9A], FD – Gorilla Glue [9A],
  Nu:Logic – New Technique (Stay-C Remix) [1A], Kendrick Lamar – Swimming Pools [1A], Cesco – No Fuss [1A],
  Zero T – The Technique [1A], FD – Deadly Styles [1A], Hybrid Minds – Take It Away (Saxxon Remix) [12B]
- B: Arcatype – Interval Dub [1A], Hybrid Minds – Prophecy [12A], Thread – Groove [9A], FD – Top2Bottom [6A],
  Hybrid Minds – Take It Away (Saxxon Remix) [12B], Calibre – Tripping Out [8A], Nu:Logic – Strut [10A],
  Kendrick Lamar – Swimming Pools [1A], Fred V – Away (Kyrist Remix) [2A], FD – Gorilla Glue [9A]

**Calibre – Cousin [7A]**
- Today: Hybrid Minds – New Orleans [8A], FD – Baby Blue [7A], Break – Day One [6A], Archangel – Nobody Else [7A],
  Hybrid Minds – Starlet (Phil Tangent Remix) [6B], Break – Acquiesce [9A], Hybrid Minds – Drama [6A],
  Satl – Magma [7A], FD – Foundations [4A], Break – Kickback [5A]
- A: Hybrid Minds – New Orleans [8A], Break – Day One [6A], Satl – Magma [7A], FD – Baby Blue [7A],
  Bratwa – Heart Of Love (Loxy & Ink Remix) [5A], Hybrid Minds – Starlet [6B], Paige Julia – Ease Your Mind [1A],
  Random Movement – Fessing Up About Nothing [9A], Zero T – Let Me Know [5A], Archangel – Nobody Else [7A]
- B: Hybrid Minds – New Orleans [8A], Break – Day One [6A], FD – Gorilla Glue [9A], Paige Julia – Ease Your Mind [1A],
  Danny Byrd – Salute (Remarc Remix) [10A], Hybrid Minds – Starlet [6B], Zero T – Let Me Know [5A],
  Random Movement – Change For The Train Home [11A], Archangel – Nobody Else [7A], FD – Foundations [4A]

**Camo – Feel Your Pulse (Mind Vortex Remix) [6A]** (9 today)
- Today: Hybrid Minds – Drama (Neonlight Remix) [6A], Grafix – Let Go [4A], Urbandawn – Come Together [2A],
  Kings Of The Rollers – Shella [2A], Hybrid Minds – Prophecy (Teddy Killerz Remix) [5A], Optiv – Inertia [6A],
  Metrik – Cadence (VIP) [1A], Redman – How High (DJ Keita Bootleg) [4A], Degs – 4 Days (Grafix Remix) [5A]
- A: the same nine, reordered, minus Degs, plus Arcatype – Mind Loop [2A] and FD – Don't Ramp [1A]
- B: Grafix – Let Go [4A], Kings Of The Rollers – Shella [2A], Hybrid Minds – Prophecy [5A], Metrik – Cadence [1A],
  Optiv – Inertia [6A], Urbandawn – Come Together [2A], Redman – How High [4A], Hybrid Minds – Starlet [6B],
  Break – Acquiesce [9A], Zero T – The Technique [1A]

**FD – Always Something (Instrumental) [12A]**
- Today: Nu:Tone – Tides [2A], Submorphics – Daydreaming [2A], FD – Cold Neon [12A],
  Artificial Intelligence – Twisted Love [11A], Phil Tangent – Bedouin [2A], Hybrid Minds – Take It Away [12B],
  Random Movement – Kids In The Sea [11A], Arcatype – Interval Dub [1A], Nu:Logic – Side by Side [1A],
  Random Movement – Lucky Guess [11A]
- A: the first nine, reordered by variety, then Calibre – No Stopping [9A]
- B: Nu:Tone – Tides [2A], Artificial Intelligence – Twisted Love [11A], Hybrid Minds – Take It Away [12B],
  Arcatype – Interval Dub [1A], Submorphics – Daydreaming [2A], Random Movement – Yeah, That's It [8A],
  Calibre – No Stopping [9A], Nu:Logic – Sun Goes Down [10A], FD – Cold Neon [12A], Zero T – Smokescreen [4A]

**MF DOOM – Dead Bent [5A]**: no list today, and none with A or B at 0.3. Its nearest track off its album is
Comp – Do Sumptin (0.303). Only a limit of 0.35 or more gives it a list. The fix here is more hip hop in the library.

### Cost and fit

| | A | B (key only) | B + demo mood (MusiCNN) | B + EffNet heads / DEAM | C |
|---|---|---|---|---|---|
| New analysis | none | key per track | key + MusiCNN on 15 % of each track | key + 2nd EffNet + MusiCNN | none |
| Time per track (one core) | 0 | ~0.2 s for key (rbxport's method, 16 kHz, native; the demo's WASM: 0.3 s), in the existing decode | + ~1 s features + one MusiCNN pass (tfjs WASM: ~1.4 s per model, contended; one shared ONNX backbone would be less) | + about the present embedding cost again (~1.8 s CPU) + MusiCNN | 0 |
| 27,921-track library, 10 workers | 0 | ~15 min if done in a new full scan; tags first, so often less | + roughly 10–20 min | about doubles today's ~2.1 h | 0 |
| Download | none | none (a key profile is 24 numbers) | `msd-musicnn-1.onnx` 3.2 MB + 80 KB per mood head | ~18 MB EffNet + ~3 MB MusiCNN + heads 0.5 MB each | none |
| Licence | none | own C# code from the published method (Gómez 2006, Faraldo et al. 2016, rbxport's docs); Essentia and essentia.js are AGPL-3.0 and rbxport GPL-2.0+, so no code is ported | UPF models: CC BY-NC-SA 4.0 on the models page, CC BY-NC-ND 4.0 in `/models/LICENSE`; the same terms as today's model | the same | none |
| Fits the engine | `LibraryService` only | key estimator in `Coral.Inference` on the 16 kHz stream it already decodes (demo settings: HPCP stops at 3.5 kHz); tags read by the indexer | one ONNX backbone + heads fetched by name and hash, like `InferenceService`; needs MusiCNN's own mel input (96 bands) | two more ONNX models fetched by name and hash | — |

Option D, noted only: remove the key directions from the embedding (a fixed projection, no new analysis). Learned
from half the albums' tags and tested on the other half, it moves the top-10 from 1.86 to 2.48 steps and keeps 71 %
of the list. 135 training tracks is far too few; it needs a large tagged set or pitch-shifted training pairs.
Research, not a plan.

### What the user would notice

- A: fewer empty "More like this" lists and radios (106 → 68 here), fewer tracks by the same artist (14 % → 6 %),
  keys as narrow as today.
- B: the same, plus about 7 different keys in a top-10 in place of about 5; tracks are a little less close.
- B with mood: nothing more for variety, since today's lists are already close in mood. It keeps the extra picks
  from the wider limit close to the seed. A slower first scan.
- C: as today.

## The user's answers

1. Radio should vary in key.
2. A DJ tool's key tag wins over Coral's estimate.
3. Tracks without a tag get an estimated key, with rbxport's method.
4. The wider limit is fine when the extra picks stay in the same mood, key and BPM range.
5. Keys come from tags and new scans. No re-analysis of existing libraries.
6. No Mixed In Key files to check with.
7. A mood-based radio is wanted, as a later task.

## Recommendation

**B with key and mood, plus A's changes.**
- Key: from the DJ tool's tag when there is one, else estimated with rbxport's method, written again in C# from its
  docs (57 % same key as Serato, the best measured here).
- BPM: from the tag (`BPM`/`TBPM`; Serato wrote one on 271 of 300 tracks). No BPM estimate in this task.
- Mood: the MusiCNN mood heads (aggressive, relaxed, happy) from the essentia.js demo, as ONNX. Needed for the
  user's answer 4, and the base for the later mood radio.
- Ranking: limit 0.2 → 0.3, with variety across artist, album and key. A pick between 0.2 and 0.3 must also be close
  to the seed in mood, BPM and key (the gate below). Picks under 0.2 are kept as today, then spread by key.
The narrow keys come from the embedding, so variety by artist and album alone (A) can't fix them.

## What changes (after approval)

1. `Coral.Database.Models/Track.cs`: `MusicalKey` (Camelot, e.g. `8A`, nullable), `MusicalKeySource`
   (Tag or Estimated), `Bpm` (nullable, from tags) and `MoodAggressive`, `MoodRelaxed`, `MoodHappy` (nullable);
   one EF migration.
2. Indexer (`src/lib/Coral.Services/Indexer`): read `INITIALKEY`/`TKEY`/`KEY` (ATL additional fields; check ATL's
   source for the field names), parse note names, Camelot and Open Key into Camelot (`Helpers/MusicalKey.cs`).
   Formats come from real Serato files (this library), Rekordbox's as recorded in rbxport's tests and Mixed In
   Key's documented settings. Serato also writes M4A (`----:com.apple.iTunes:INITIALKEY`, seen here); that field is read too.
3. `src/lib/Coral.Inference`: `KeyEstimator`, rbxport's method from `key.md` (peaks 25–3500 Hz, whitening, HPCP
   with f/2, f/3, f/4, gate 0.2, `edma`, prefer minor +0.1) on the 16 kHz stream in the same pass as the mel frames.
   Written for Coral; no rbxport code copied. `key.md` leaves out some steps (the whitening envelope, squared
   weights, the gate on the track's sum), so those were taken from reading rbxport's `key.rs`. The result gives the
   same key as rbxport's own code on all 300 tracks of the coral service. `TrackEmbedder` returns it next to the embedding; the embedding
   worker stores it when the track has no tag. It runs only for tracks the embedding worker analyses, so for new
   and changed files. Coral has no "Analyse again" action, so tracks already analysed get no estimate.
   `MoodClassifier`: `msd-musicnn-1.onnx` (3.2 MB) and the mood heads (80 KB each), fetched by name and SHA-256
   from essentia.upf.edu (Coral's CDN does not have them), on twelve 3 s patches spread over the middle 80 % of the
   track (the demo reads 15 %). It reads the same mel frames as the embedding model. The mood models are optional:
   when they can't be fetched, tracks get no mood. Stored the same way.
4. `LibraryService.GetRecommendationsForTrack`: limit 0.2 → 0.3. A candidate between 0.2 and 0.3 is kept only when
   it passes the gate: BPM within 6 % of the seed's (or half or double), each mood score within 0.15, and key within
   2 Camelot steps. A value missing on either track skips that check; with no value known at all, the candidate is
   dropped (today's behaviour). Then, after today's filters, a greedy re-rank with penalties for the same artist,
   the same album and the same key as earlier picks (0.03, 0.03, 0.04). The gate's numbers are starting points,
   set from today's top-10 gaps and checked in the before/after run. Radio and playlist suggestions use this list,
   so they follow.
   The ranking works on a pool of 400 neighbours (`RecommendationRanker.PoolSize`, one constant) and returns at
   most 100 (`MaxResults`), as today. For the pool it loads only what the ranking needs (id, album, title, main
   artists, key, BPM, mood); full track DTOs are loaded only for the tracks returned. Hidden tracks, the seed's
   album and repeats of the same song are filtered over the whole pool. Why 400: in a large library the 100 nearest
   tracks are nearly all within 0.2 (see "Pool size" under Results), so with 100 the ranking only reorders them.
   #300 changes how playlist recommendations fetch neighbours (one scan for all seeds); whichever merges second
   adapts to the other.
4a. One-time tag read for tracks already indexed. `DirectoryScanner` skips a file whose write time has not changed
   (`IsIndexed`), so a normal scan never reads its tags again. After the migration, a background job reads only the
   key and BPM tags (ATL, no audio decode) of every track with no `MusicalKey` and no `Bpm`, and stores what it
   finds. It is a data migration (`DataMigrations/ReadKeyAndBpmTags.cs`), so it runs once per install at startup.
   Libraries added later get their tags from their first scan.
4c. New files keep their key and mood. The indexer saves created tracks in batches (every 50 folders, then in
   `FinalizeIndexing`). The analysis writes key and mood into the track's row, so a track queued before its batch is
   saved lost them, and no later scan analysed it again. The indexer now yields a `BatchSaved` event after each
   batch save. `ScanWorker.IndexAndQueueAnalysis` holds created and changed tracks until that event (or until
   `FinalizeIndexing` has run) and then queues them, so a large first scan is analysed while it runs. No retry and
   no waiting on time. `TrackAnalysisStore.SaveAsync` logs a warning when the track has no row.
4b. What an existing library gets, by the user's answer 5:
   - Tracks with a key or BPM tag: those values, so key variety and the key and BPM checks in the gate.
   - Tracks with no tag: no key, no BPM and no mood. The gate drops them between 0.2 and 0.3, so they get today's
     0.2 limit, with artist and album variety.
   - Mood for everything already analysed: none. Only new and changed files get mood and estimated keys.
5. Album recommendations stay as they are (album scoring already mixes many tracks).
6. No API shape change. No UI. Follow-ups: a key, BPM and mood on the track DTO, and the mood radio ("more energy",
   "calmer"; the user's answer 7) for web, Desktop and iOS.

Endpoints whose results change: `GET /api/tracks/{id}/recommendations`, `GET /api/tracks/{id}/radio`,
`GET /api/playlists/{id}/recommendations`.

## How I'll test it (after approval)

- Unit tests (`tests/lib/Coral.Services.Tests`): key tag parsing (note names, sharps and flats, Camelot, Open Key,
  junk); the re-rank on fake distances (artist, album and key spread, order kept when there is no conflict); the
  0.3 limit; the existing recommendation and radio tests still pass.
- `tests/lib/Coral.Inference.Tests`: `KeyEstimator` on cadences made in the test from sine tones
  (A minor, C major, F♯ minor: known keys). These are the only key tests in CI. They need no network, no coral
  service and no essentia.js.
- One-off check, outside the repo and not in CI: agreement of `KeyEstimator` with rbxport's own `detect_key` (GPL,
  built in /tmp as in the third session) on the coral service's tracks (target ≥ 90 % same key), and its match with
  the Serato tags (expected about 55 %). The numbers go in the PR.
- Unit tests for the gate on fake tracks: BPM, mood and key in and out of range, and missing values.
- `LibraryServiceTests`: 121 close neighbours, 120 in the seed's key and one in another key past the first 100: the
  search asks for the pool, the list has 100 tracks, and the other key is in the top 10.
- `ScanAnalysisQueueTests` (Coral.Api.Tests): a real scan of a test album where each track's analysis is saved the
  moment it is queued; every track keeps its key and mood, and each is counted once as queued. A second test checks
  that created tracks are queued at the batch save, and the rest after `FinalizeIndexing`. Both fail on the old
  queueing.
- One-off before/after check, outside the repo: the first session's B row (300 tracks, 270 with a Serato tag) can't
  be the target, because the library changed between sessions (300 tracks, then 596, now 300 again). So both sides are measured again on
  today's library:
  1. Copy the coral service's audio files once into /tmp, so both runs see the same tracks.
  2. Index that copy with two scratch Coral.Api servers, each with its own data folder: one from main (C) and one
     from the branch (B).
  3. Run the measurement scripts on both for every track: top-10 Camelot distance (tagged pairs only, and all pairs
     with estimated keys, reported apart), keys, artists and albums per list, seeds with no list, mean embedding
     distance.
  4. Expected: B has more keys per list, a larger Camelot distance and fewer empty lists than C, with the embedding
     distance a little higher. The PR shows both rows and the five example lists from each.

## Results (the build)

Before/after on the coral service's 300 tracks (270 with a Serato key tag), copied once to /tmp and indexed by two
scratch Coral.Api servers: one on main, one on this branch. Every seed's top-10 from
`GET /api/tracks/{id}/recommendations`. Camelot distances use the Serato tags.

| | Main | Branch |
|---|---|---|
| Seeds with no list | 107 | 101 |
| Seeds with 10 | 154 | 165 |
| Artists / list | 6.9 | 8.6 |
| Albums / list | 5.7 | 7.4 |
| Keys / list | 4.7 | 6.5 |
| Mean Camelot distance | 1.65 | 1.93 |
| Within 1 step | 58 % | 48 % |
| Mean embedding distance | 0.135 | 0.151 |

- Keys spread less than the plan's B row (7.2 keys, 2.26 steps), because the gate keeps picks between 0.2 and 0.3
  within 2 steps of the seed's key (the user's answer 4). Fewer seeds gain a list (107 → 101) for the same reason:
  all three mood scores must be within 0.15.
- `KeyEstimator` gives the same key as rbxport's own `detect_key` (at 16 kHz) on 300 of 300 tracks, and matches
  Serato on 54 % (77 % within one step).
- The mood from 12 patches against Essentia's full-track mood (Python, `.pb` models, 40 tracks): Pearson 0.97
  (aggressive), 0.98 (relaxed), 0.99 (happy).
- Cost: mood adds about 1.6 s of CPU per track. The key adds about 0.5 s. Reading key and BPM tags takes about
  6.5 ms per file, so the data migration takes about 3 minutes for 28,000 tracks.

### Pool size (after the review)

The table above used a pool of 100 neighbours. On this 300-track library the pool hardly matters: few seeds have
more than 100 neighbours within 0.3. The reviewer ran the ranking on a library of 27,929 analysed tracks (40 random
seeds, keys and BPM from tags, no mood). There, a median of 0 of the 100 nearest are farther than 0.2, so the 0.3
limit never came into play:

| | Main | Pool 100 | Pool 400 |
|---|---|---|---|
| Keys in the top 10 | 5.1 | 7.6 | 7.6 |
| Keys in the top 50 (what radio plays) | 9.1 | 10.6 | 13.2 |
| Top 50 within 1 step of the seed | 49 % | 45 % | 38 % |
| Top 50 mean embedding distance | 0.118 | 0.140 | 0.150 |

So the pool is now 400. The 300-track table above was not measured again.

Time of `GetRecommendationsForTrack` (what `GET /api/tracks/{id}/recommendations` runs), on a made-up library of
28,000 tracks in clusters (in-memory SQLite and a DuckDB file, 400+ neighbours within 0.3 for each seed), 40 seeds
after 5 warm-up calls, one core of this box:

| | Pool 100 (961df7a) | Pool 400 |
|---|---|---|
| Median | 198 ms | 239 ms |
| 90th percentile | 237 ms | 256 ms |
| DuckDB scan alone | 134 ms | 130 ms |
| Tracks returned (mean) | 90 | 100 |

The DuckDB scan reads every embedding either way, so the larger pool costs about 40 ms, for loading and ranking
400 tracks. One run of each; the HTTP and JSON part is the same for both and not included.

**Break, Total Science – Gun Finger [11A]**
- Main: Arcatype – Interval Dub [1A]; Arcatype – Mind Loop [2A]; FD – Gorilla Glue (feat. Cronic) [9A]; Thread – Groove [9A]; Hybrid Minds – Prophecy (feat. Ad-Apt) [12A]; FD – LBW (Lil Bass Wobbler) [1A]; Kendrick Lamar – Swimming Pools (Drank) (Primal Bootleg) [1A]; FD – Deadly Styles [1A]; FD – Cold Neon (feat. Lenzman) [12A]; Cesco – No Fuss [1A]
- Branch: Arcatype – Interval Dub [1A]; FD – Gorilla Glue (feat. Cronic) [9A]; Hybrid Minds – Prophecy (feat. Ad-Apt) [12A]; Break – Shipment [2A]; Thread – Groove [9A]; Hybrid Minds – Take It Away (feat. BCee) (Saxxon Remix) [12B]; Kendrick Lamar – Swimming Pools (Drank) (Primal Bootleg) [1A]; FD – Top2Bottom (Roller) [6A]; Calibre – Treason [5B]; B-Complex – Beautiful Lies (L-Side Remix) [7A]

**Calibre – Cousin [7A]**
- Main: Hybrid Minds – New Orleans (feat. Holly Drummond) [8A]; FD – Baby Blue (feat. Lenzman) [7A]; Break – Day One [6A]; Archangel – Nobody Else [7A]; Hybrid Minds – Starlet (feat. Mimi Page) (Phil Tangent Remix) [6B]; Break, Total Science – Acquiesce [9A]; Hybrid Minds – Drama (feat. Lawrence Baker & Tempza) [6A]; Satl – Magma [7A]; FD – Foundations [4A]; Break, Silent Witness – Kickback [5A]
- Branch: Hybrid Minds – New Orleans (feat. Holly Drummond) [8A]; FD – Baby Blue (feat. Lenzman) [7A]; Break – Day One [6A]; Danny Byrd – Salute (feat. MC GQ) (Remarc Remix) [10A]; Paige Julia – Ease Your Mind [1A]; Hybrid Minds – Starlet (feat. Mimi Page) (Phil Tangent Remix) [6B]; Break, Total Science – Acquiesce [9A]; Archangel – Nobody Else [7A]; FD – Foundations [4A]; Bratwa, SKC – Heart Of Love (Loxy & Ink Remix) [5A]

**Camo, Krooked – Feel Your Pulse (Mind Vortex Remix) [6A]**
- Main: Hybrid Minds – Drama (feat. Laurence Baker & Tempza) (Neonlight Remix) [6A]; Grafix – Let Go [4A]; Kings Of The Rollers – Shella (feat. Chimpo) (Halogenix Remix) [2A]; Urbandawn – Come Together (feat. Tyson Kelly) (Dillinja Remix) [2A]; Hybrid Minds – Prophecy (feat. Ad‐Apt & Mike Romeo) (Teddy Killerz Remix) [5A]; Optiv – Inertia [6A]; Degs – 4 Days (Grafix Remix) [5A]; Metrik – Cadence (feat. Reija Lee) (VIP) [1A]; Redman, Method Man – Redman & Method Man - How High (DJ Keita Bootleg) [?]
- Branch: Hybrid Minds – Drama (feat. Laurence Baker & Tempza) (Neonlight Remix) [6A]; Grafix – Let Go [4A]; Kings Of The Rollers – Shella (feat. Chimpo) (Halogenix Remix) [2A]; Degs – 4 Days (Grafix Remix) [5A]; Optiv – Inertia [6A]; Redman, Method Man – Redman & Method Man - How High (DJ Keita Bootleg) [?]; Metrik – Cadence (feat. Reija Lee) (VIP) [1A]; Hybrid Minds – Prophecy (feat. Ad‐Apt & Mike Romeo) (Teddy Killerz Remix) [5A]; Break – Run Off [7A]; Urbandawn – Come Together (feat. Tyson Kelly) (Dillinja Remix) [2A]

**FD – Always Something (Instrumental) [12A]**
- Main: Nu:Tone – Tides (feat. Lea Lea) (Winslow Remix) [2A]; Submorphics – Daydreaming (feat. Big Brooklyn Red) [2A]; FD – Cold Neon (feat. Lenzman) [12A]; Artificial Intelligence – Twisted Love [11A]; Phil Tangent – Bedouin (feat. Steo) (Satl Remix) [2A]; Hybrid Minds – Take It Away (feat. BCee) (Saxxon Remix) [12B]; Random Movement – Kids In The Sea [11A]; Arcatype – Interval Dub [1A]; Random Movement – Lucky Guess [11A]; Nu:Logic – Side by Side (feat. Thomas Oliver) [1A]
- Branch: Nu:Tone – Tides (feat. Lea Lea) (Winslow Remix) [2A]; FD – Cold Neon (feat. Lenzman) [12A]; Artificial Intelligence – Twisted Love [11A]; Hybrid Minds – Take It Away (feat. BCee) (Saxxon Remix) [12B]; Submorphics – Daydreaming (feat. Big Brooklyn Red) [2A]; Arcatype – Interval Dub [1A]; Random Movement – Kids In The Sea [11A]; Nu:Logic – Sun Goes Down [10A]; Phil Tangent – Bedouin (feat. Steo) (Satl Remix) [2A]; Nu:Logic – Side by Side (feat. Thomas Oliver) [1A]

**MF DOOM – Dead Bent [5A]**
- Main: no list
- Branch: no list


## What the numbers can't show

- 300 tracks, 64 % Drum & Bass, mostly minor keys: other genres and big libraries may differ.
- No ground-truth key: Serato is the reference, and Essentia agrees with it only half the time.
- Only Serato tags were seen; Mixed In Key's format is untested, Rekordbox's comes from rbxport's tests.
- The demo's key accuracy uses 116 tagged tracks, nearly all Drum & Bass: differences under about 9 points are
  noise. rbxport's uses 270, so under about 6 points is noise.
- Hip hop keys are poor with every method (rbxport 15 % on 20 tracks).
- The mood numbers cover 358 of 596 tracks.
- Whether more key variety sounds better is a matter of taste. Nobody listened to the B lists.
- Energy models may work better on pop or rock than on this library.

## Open questions for the user

1. Answer 4 asks for picks in the same "key range", and answer 1 for radio varied in key. I assumed the extra picks
   (0.2 to 0.3) stay within 2 Camelot steps, and all picks are spread across keys inside that. Is that right?
2. BPM comes only from tags in this task. Tracks without a BPM tag skip the BPM check. Is that fine, or should Coral
   also estimate BPM?
3. Coral has no "Analyse again" action. By default, tracks already analysed get keys and BPM only from their tags
   (the one-time tag read), and no estimated key and no mood. So an untagged existing library keeps today's 0.2
   limit, with artist and album variety. Is that fine, or should this task add a server action that analyses
   existing tracks again for key and mood? The action needs a button on web, Desktop and iOS as a follow-up.
