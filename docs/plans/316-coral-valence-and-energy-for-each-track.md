# 316 Coral: valence and energy for each track (server + web)

## Goal

Each analysed track gets a valence and an energy score from Essentia's DEAM head
(`deam-msd-musicnn-2.onnx`), run on the same MusiCNN embeddings as the three mood heads. Index 0 of the head's
output is valence, index 1 is arousal, which Coral calls energy. Both are the mean over the track's patches and run
from about 1 to 9. The database stores the raw values in `Track.Valence` and `Track.Energy`, so the user can import
the values a separate tool already rated. The API sends them, and Coral.Web shows them in Track details.

Desktop and iOS follow in their own tasks.

## Builds on #314

#314 (BPM estimation and "Analyse again", has code) changes the same pieces: `TrackAnalysis` gets `Bpm`,
`EmbeddingPipeline` gets a `MelTee` that sends mel frames to the BPM estimator and `MoodClassifier`,
`TrackAnalysisStore.SaveAsync` stores the BPM, `EmbeddingJob.NeedsReanalysis` checks `Bpm`, and the DTOs change next
to `Bpm`. It also adds an admin "Analyse again" for a track or an album (`Reanalyse: true` jobs).

This task is built on top of #314: the branch is rebased onto main once #314 merges (or onto #314's branch if it
is still open when the build starts). So:
- `TrackAnalysis` becomes `(Embedding, Key, Mood, Bpm, ValenceEnergy)`: the new field is added after #314's `Bpm`.
- The DEAM head runs inside `MoodClassifier`, which #314's `MelTee` already feeds. `MelTee` itself does not change.
- `TrackAnalysisStore.SaveAsync` gets one more block after #314's BPM and mood blocks.
- The migration is made after #314's `TrackBpmSource`, so the model snapshot has both.

## What changes

### Model download (`src/lib/Coral.Services/InferenceService.cs`)

- A new `ModelFile` for `MoodModel.DeamFileName` (`deam-msd-musicnn-2.onnx`) from
  `https://essentia.upf.edu/models/classification-heads/deam/deam-msd-musicnn-2.onnx`, SHA-256
  `2cb8f33f188d73fcb651f7c065b049959166c7852f454a59c13e66fe2c092bde` (downloaded and hashed in this task).
- It is in its own one-entry list, `ValenceEnergyModels`, fetched in `EnsureModelExists` after the mood models with
  the same try/catch: a failed download is logged ("Couldn't download the valence and energy model … Tracks get no
  valence or energy.") and the file is deleted.
- The DEAM head is optional on its own. Mood still runs with the four mood files when DEAM is missing. Without the
  MusiCNN backbone, neither runs (DEAM needs its embeddings).
- `CreatePipeline` passes `valenceEnergy: File.Exists(deam)` to `OnnxMoodBackend` and logs "The valence and energy
  model is missing. Tracks get no valence or energy." when it is off.

### Inference (`src/lib/Coral.Inference`)

- `MoodModel.cs`: `DeamFileName`, `ValenceIndex = 0`, `EnergyIndex = 1`; a record
  `ValenceEnergy(float Valence, float Energy)` ("each from about 1 to 9"). `IMoodBackend` gets
  `bool HasValenceEnergy` and `Run` fills 5 values per patch (aggressive, relaxed, happy, valence, energy). The last
  two are left alone when `HasValenceEnergy` is false.
- `OnnxMoodBackend.cs`: loads the DEAM session when asked. In `Run` it reuses the same `embeddings` and
  `headInput`, runs the DEAM head into the same `[count, 2]` score buffer and copies both values. No extra decode and
  no extra MusiCNN pass: one more tiny head call per track.
- `MoodClassifier.cs`: `_moods` grows to 5 per patch. `Complete()` returns a `MoodResult(Mood Mood, ValenceEnergy?
  ValenceEnergy)` record (means over the patches, as the moods). `ValenceEnergy` is null when the backend has no DEAM.
- `EmbeddingPipeline.cs`: `TrackAnalysis` gets `ValenceEnergy? ValenceEnergy` (null without the DEAM head, or with
  no mood patches). `HasValenceEnergy` for logs.

### Database

- `src/lib/Coral.Database.Models/Track.cs`: `public float? Valence { get; set; }` and
  `public float? Energy { get; set; }`. Doc: "From about 1 to 9 (Essentia's DEAM head, energy is its arousal). Null
  until analysed with the DEAM model." No rescaling.
- Migration `TrackValenceEnergy` in `src/lib/Coral.Database/Migrations`: two nullable REAL columns `Valence` and
  `Energy` on `Tracks`. Made with dotnet-ef as the private note says (scratch connection string only for the run).

### Saving (`src/lib/Coral.Services/TrackAnalysisStore.cs`)

- When `analysis.ValenceEnergy` is set, one more `ExecuteUpdateAsync` sets `Valence` and `Energy`, only on a row
  where both are null (`Where(t => t.Id == trackId && t.Valence == null && t.Energy == null)`). The early return and
  the "not in the database" warning count it too.
- **Imported values are kept.** The user imports valence and energy from another tool, and the database has no
  "source" column to tell an import from a DEAM value. So no analysis overwrites a value that is there: a new scan, a
  changed file and #314's "Analyse again" all keep it. "Analyse again" still re-runs the key, BPM and mood as #314
  says, and fills valence and energy on tracks that have none.
- To get DEAM values for a track that already has some, clear its two columns, then use Analyse again. A changed
  file also keeps its old values. Both are rare; a `ValenceEnergySource` column (as `BpmSource`) can come later if
  the user wants DEAM to replace them.

### Re-analysis

- Not changed. `EmbeddingJob.NeedsReanalysis` stays as #314 leaves it (key, BPM or mood missing), so
  tracks that have a mood are not queued again for valence and energy. The user imports those values. New and
  changed files get them from the scan.

### API

- `TrackDto` and `SimpleTrackDto` (both have `Bpm` and `Mood`): `public float? Valence { get; init; }` and
  `public float? Energy { get; init; }`, top level next to `Bpm`, so they are independent of `Mood` (imported values
  can exist without a mood). Mapperly maps them by name; the queries that project to these DTOs get them in the same
  query.
- `openapi.json` from `dotnet build src/server/Coral.Api -p:SkipEssentiaBuild=true -p:SkipFrontendBuild=true`, then
  `bun generate-client` in Coral.Web. Desktop's `Models.g.cs` and the iOS client are left for their tasks (only added
  nullable fields, so they keep working).

### Coral.Web: Track details

Design is on this branch (see below). After approval:
- Drop the cast in `trackValenceEnergy` (`src/lib/musicalKey.ts`) once `schema.d.ts` has the fields.
- `docs/design/web/README.md`, Track details: Valence and Energy in the Mood list as a percent of 1 to 9, the
  states, and the dialog's top of 120 on desktop.

## Design (built in code on this branch, screenshots on the task; the user chose option A)

**In Mood, as percent.**
- Valence and Energy are two more rows in the Mood list, after Happy: the same 44px rows, the 120×6 meter and the
  number, 40 wide, tabular.
- The meter and the number are the place on the 1 to 9 scale as a percent, (v − 1) / 8, clamped to 0 to 100 and
  rounded: 6.4 shows "68%". The moods keep their 0 to 1 score as a percent, so every row in the list reads the same
  way. The database keeps the raw 1 to 9 values; only the dialog converts them.
- No new label or note.
- On desktop (768 and up) the taller dialog opens at top 120, as the merge wizard does, so it fits an 800 tall
  window. Below 768 it stays centred.

### States

- **Mood, valence and energy:** five rows.
- **Mood only** (no DEAM model): the three mood rows, as today.
- **Valence and energy only** (imported, no mood yet): the two rows.
- **Only one of valence and energy:** that row only.
- **None:** "Not analysed yet." under the Mood label, as today.

### Copy (before → after)

- — → "Valence", "Energy" (row labels in the Mood list)
- — → "68%" (the value, as the moods' percent)
- "Not analysed yet." is the existing line, used again.

Server log lines:
- — → "Couldn't download the valence and energy model {file}. Tracks get no valence or energy. Error {message}"
  (as the mood model's line, "Couldn't download the mood model … Tracks get no mood. Error …")
- — → "The valence and energy model is missing. Tracks get no valence or energy."
  (as "The mood models are missing. Tracks get no mood.")
- — → "Track {TrackId} is not in the database. Its key, BPM, mood, valence and energy are not saved."
  (#314's line "… Its key, BPM and mood are not saved." gets the two new words)

"Valence" is the user's name for the field, so it stays. A plainer word ("Positive") is possible if the user prefers.

## Files

Server:
- `src/lib/Coral.Inference/MoodModel.cs`, `OnnxMoodBackend.cs`, `MoodClassifier.cs`, `EmbeddingPipeline.cs`
- `src/lib/Coral.Services/InferenceService.cs`, `TrackAnalysisStore.cs`
- `src/lib/Coral.Database.Models/Track.cs`, a new migration and `CoralDbContextModelSnapshot.cs`
- `src/lib/Coral.Dto/Models/TrackDto.cs`, `SimpleTrackDto.cs`
- `src/server/Coral.Api/openapi.json` (build output)

Web:
- `src/ui/TrackDetails.tsx`, `src/lib/musicalKey.ts` (`trackValenceEnergy`, `valenceEnergyFill`), `src/index.css`
  (done on this branch)
- `src/api/schema.d.ts` (generated)
- `e2e/mock-api.ts`, `e2e/key-bpm.spec.ts`
- `docs/design/web/README.md`

## Tests

- `tests/lib/Coral.Inference.Tests/MoodClassifierTests.cs`: a fake backend with and without valence and energy;
  the means over patches come out right and `ValenceEnergy` is null without DEAM.
- `tests/lib/Coral.Inference.Tests/ValenceEnergyTests.cs`, with the real models (skipped unless
  `CORAL_MOOD_MODELS` names a folder with MusiCNN, the mood heads and the DEAM head): values for a fixture clip fall
  in 1 to 9; without the DEAM head the mood is the same and there is no valence or energy (the case of a DEAM
  download that failed). `EmbeddingWorkerModelDownloadTests` fakes the whole download, so it gets no DEAM case.
- `tests/lib/Coral.Services.Tests`: `TrackAnalysisStore` saves valence and energy on a track with none; a track
  with values (imported) keeps them when a later analysis has new ones, including a `Reanalyse` job (Analyse again);
  a track with them keeps them when a later analysis has none.
- `tests/lib/Coral.Dto.Tests/TrackKeyAndMoodTests.cs`: a track with and without valence and energy, through both DTOs.
- Coral.Web e2e (`key-bpm.spec.ts`, phone and desktop): Low Tide 1 gets valence 6.4 and energy 3.1 in `mock-api.ts`;
  Track details shows Valence "68%" and Energy "26%" after the moods; Low Tide 3 shows "Not analysed yet." once and
  no Valence row.
- `bunx eslint .`, `dotnet build`, `dotnet test` for the changed test projects (one at a time, for the box's memory).
- A scratch Coral.Api scanning `tests/Content` to check that new tracks get values from 1 to 9.

## Open questions

- Analyse again keeps imported valence and energy (see Saving). Say if it should replace them on purpose; that needs
  a source column.

- Keep "Valence" as the label, or a plainer word?
- Should recommendations use valence and energy (as they use mood)? Not in this task; it could be its own.
