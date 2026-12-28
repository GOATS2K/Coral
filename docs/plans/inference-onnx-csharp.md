# Embeddings in C#: ffmpeg + mel + ONNX Runtime, streaming

Replaces Coral.Essentia.Cli (C++, Essentia, TensorFlow) with an in-process C# pipeline that reproduces it.
Supersedes the ONNX-in-the-CLI approach in [inference-performance.md](./inference-performance.md).

## Summary

Measured on saturn (i9-10900X, 10 cores), 16 real library tracks (FLAC, MP3, WAV, AAC; 74–397 s), at the
server's configured 10 concurrent analyses, same 32 jobs for each row:

| Pipeline | Tracks/s | 27,921-track library | Peak working set |
|---|---|---|---|
| Essentia CLI (today, Windows debug build) | 0.63 | ~12.3 h | ~6.5 GB (10 × ~650 MB) |
| Coral.Inference (phase 1, this branch) | 3.5–3.9 | ~2.1 h | 0.5–0.57 GB |

Throughput varies ±8% between runs with saturn's background load; .NET 9 and .NET 11 measure the same
(3.59 tracks/s average each, 2026-12-06). Release Essentia on Linux (the Docker image) costs 12–35 CPU-seconds
per track; Coral.Inference ~1.8 in process plus ffmpeg's decode.

Correctness: on the 16 real tracks, Coral.Inference's embedding equals Coral.Essentia.Cli's average over the same
patches (cosine 1.0000000 on every track, all four formats), and is within 0.99954–0.99999 of the embeddings
Coral stores today (see [Patch hop](#deliberate-departure-patch-hop)).

## Pipeline

```
file ─ffmpeg─▶ WAV, float, native rate, mono or stereo ──▶ (L+R)/2 ──▶ linear resample to 16 kHz (libsamplerate SRC_LINEAR)
     ──▶ 512-sample windows, hop 256 ──▶ mel frame (96 bands) ──▶ 128-frame ring ──▶ patch every 124 frames
     ──▶ batch of 16 ──▶ ONNX Runtime ──▶ running sum ──▶ mean (1280 floats)
```

Every buffer belongs to a worker and is reused across tracks (~1 MB per worker; the 16-patch batch is 786 KB).
Nothing scales with track length: 1.2–1.5 MB allocated per track (ffmpeg process plumbing), against 116.5 MB when
a track is decoded into memory first.

### Faithful to Coral.Essentia.Cli

Coral.Essentia.Cli ran `MonoLoader(sampleRate=16000, resampleQuality=4)` and `TensorflowPredictEffnetDiscogs`
(output `PartitionedCall:1`), which is also how Essentia's own documentation runs this model
(https://essentia.upf.edu/models.html). Every step below was read from Essentia's or libsamplerate's source and is
checked against Essentia's output by the tests.

- **Decoding**: ffmpeg at the file's own rate and channels (`aformat=channel_layouts=mono|stereo`), as float WAV;
  the header gives channels and rate. No resampling or mixing in ffmpeg: its stereo→mono is (L+R)/√2 and its
  mono→stereo is x/√2 per channel, both 3 dB off Essentia.
- **Mixing**: mono is used as is; stereo is (L+R)/2 (Essentia's MonoMixer). Files with more than two channels are
  folded to stereo by ffmpeg; Essentia refused them ("more than 2 channels"), so they are newly analysable.
- **Resampling**: libsamplerate's linear converter: output n is the linear interpolation at input position
  n·step − 1 (it starts one sample late and repeats the first sample before the start); ceil(N·ratio) outputs,
  repeating the last sample past the end; no resampling at 16 kHz. The ratio is computed in single precision, as
  Essentia does (`16000f / rate`); with the exact ratio, positions drift by ~1e-7 samples per sample and the audio
  stops matching within the first second. Reproduces Essentia's 16 kHz audio to one float rounding step.
- **Frames**: 512 samples, hop 256, symmetric Hann (`0.5 − 0.5·cos(2πi/(N−1))`), first frame centred on
  sample 0, tail zero-padded up to the first frame whose centre reaches the end: `1 + ceil(n / 256)` frames
  (read from the streaming FrameCutter; the padding estimate in TensorflowPredictEffnetDiscogs says one fewer).
- **Mel**: power spectrum, 96 Slaney-mel triangles over 0–8 kHz, linear weighting, `unit_tri` normalisation
  (theoretical triangle area), then `log10(1 + 10000·x)`.
- **Patches**: 128 frames; trailing partial patch discarded.
- **Model**: upstream `discogs_track_embeddings-effnet-bs64-1.onnx` with the 1280-dim
  `PartitionedCall/PartitionedCall/flatten/Reshape:0` as its output (the published ONNX only outputs the 512-dim
  head) and a dynamic batch dimension.

### Deliberate departure: patch hop

| Change | Why | Effect on the stored vector |
|---|---|---|
| Patch hop 124 instead of 62 (every 2nd patch, no overlap) | Halves model + mel cost | cosine 0.99954–0.99999 to Coral.Essentia.Cli's on the 16 tracks; similarities move ≤ 0.007 |

Measured and rejected: proper (anti-aliased) resampling instead of linear (0.98–0.9996 to today's vectors, and
not what Essentia documents for this model); analysing excerpts (3 × 30 s: cosine down to 0.89); naive int8
quantisation (1.5× faster model, cosine down to 0.17).

## Design

### Project layout (phase 1, done)

`src/lib/Coral.Inference`, which keeps the ONNX Runtime native libraries out of everything but the projects that
need them.

| Type | Role |
|---|---|
| `EmbeddingPipeline` | Public entry: `Task<float[]> EmbedAsync(string path, CancellationToken)`. Safe to call concurrently; pools one worker state per concurrent call. |
| `AudioDecoder` / `WavFormat` | ffmpeg via CliWrap (as Coral.Encoders), stdout streamed in 64 KB chunks; parses the WAV header. ffmpeg failures → `EmbeddingException`. |
| `SourceConverter` | Mixing and libsamplerate-identical linear resampling to 16 kHz, streaming. |
| `TrackEmbedder` | Framing, mel, 128-frame ring, batches of 16, running mean. |
| `MelFrontend` | The TensorflowInputMusiCNN port. |
| `IEmbeddingBackend` / `OnnxEmbeddingBackend` | The model: patches in, embeddings out, on the provider `OnnxSessions` chose. |
| `EmbeddingModel` | Every fixed parameter and the model file name. |

`InferenceService.RunInference(string)` keeps its signature and delegates to `EmbeddingPipeline`, mapping
`EmbeddingException` to `InferenceException`, so `EmbeddingWorker`, `EmbeddingsCommand` and
`DebugEmbeddingsCommand` change only in construction. The `SemaphoreSlim` in `EmbeddingWorker` stays the
concurrency limit; the pool never holds more workers than that.

### ONNX Runtime settings

One `InferenceSession` per process, shared by all workers (`Run` is thread-safe). `IntraOpNumThreads = 1`
(parallelism comes from workers), `ORT_ENABLE_ALL`, batch 4 for EffNet and 1 for MusiCNN on the CPU (as fast as 16 and 12, much less activation memory).
Memory arena: a setting, `Inference:CpuMemoryArena` (default off). With it on, ONNX Runtime kept ~1.1 GB
committed after a 10-worker run; off, 70–80 MB, with no measurable slowdown in that run. The default is settled by
the full library re-scan in phase 2.

### Backend selection (CPU first, GPU when present)

Built on branch `inference-gpu` (`OnnxSessions`, `ProviderCheck`, `GpuRunner`). `Inference:Device` = `Auto | Cpu | Gpu`
(default Auto). Auto and Gpu try, in order, **CUDA**, **DirectML** then **CoreML**, only those the loaded ONNX Runtime package
has; the first whose sessions open and whose outputs match the CPU's (cosine ≥ 0.9999 on every row, both models)
wins. Anything else is the CPU, with one log line giving the reason (a warning with Gpu). The CPU package Coral ships
has no GPU provider, so nothing changes until the package is chosen (the user's decision).

On a GPU: EffNet batches of 128 (0.12 ms per patch on an RTX 3080 against 0.67 at 16), padded to 16/32/64/128 rows
because each new batch size costs about 200 ms once; MusiCNN padded to 12; the heads stay on the CPU; every GPU call
runs on one thread (`GpuRunner`), as the CUDA provider keeps per-thread state (GPU memory 1.8 GB flat instead of
about 7 GB with 12 workers). TF32 is off and cuDNN's algorithm search is HEURISTIC. `MaxConcurrentInstances` still
sets the number of decode workers.

**CoreML** (Apple Silicon, in the macOS package Coral ships, so no download): measured 2026-12-22 on an M1 Pro, 24
test-library tracks, 8 workers: 2.2 → 4.5 tracks/s and 2.0 → 0.3 CPU-seconds per track, embeddings equal to the
CPU's (cosine 1.0000000), mood and valence/energy within 4e-6. It uses the ML Program format with all compute units
(it ran on the GPU; the Neural Engine only was no faster than the CPU). The NeuralNetwork format ran EffNet on the
Neural Engine at 4.8 tracks/s, but with fp16 rounding (cosine 0.99991) and it can't compile MusiCNN. CoreML compiles
each model for one input shape, so its sessions fix the batch dimension ("batch": EffNet 128, MusiCNN 12) and every
call is padded to it (`ExecutionProvider.FixedShapes`). It needed two model changes, made by `build_model.py` and
output-neutral on the CPU: EffNet coral-1 kept the similarity head's Gemm, whose result nothing reads (CoreML then
returns no output), and ML Program rejects Conv and MaxPool nodes that leave `pads` to its default.
Where Metal finds no GPU (an agent's sandbox on a Mac), CoreML's first call ends the process, so Coral asks Metal first
(`AppleGpu.HasMetalGpu`) and uses the CPU there.

### Storage and re-embedding

No schema change and no pipeline version (decided 2026-12-06): Coral.Inference's embeddings are within 0.9995 of
Coral.Essentia.Cli's, so stored embeddings stay valid and old and new mix freely. New and changed tracks get
Coral.Inference embeddings as they are scanned.

Re-embedding everything is a manual, one-off choice: Coral.Cli's `embeddings` command with existing embeddings not
skipped (it overwrites them) and `--retry-failed` (multichannel files, and files Essentia's bundled decoder failed
on, may now succeed). `--skip-existing` defaults to true; check how Spectre.Console takes `false` for it. The
phase 2 library re-scan for the arena test is exactly this run.

### Model file

Since 2026-12-22 (CoreML): `discogs-track-embeddings-effnet-coral-2.onnx`
(`d84bf6747a6c0eedbcf03ddb647afc4b02c20d109d30ec7c9987631b6b130d26`) and `msd-musicnn-coral-1.onnx`
(`7c84e34037ce77ae054d26f30a4259eae2b44f071eefbca2333905e97de5057c`, from upstream `msd-musicnn-1.onnx`
`49668ffec47e52e94b96f45930bb46a28a1368d4bdfb5c05378fa834aca616e1`), both from `build_model.py`. coral-1 and the
unchanged MusiCNN copy stay on the CDN for older builds. The paragraph below describes coral-1.

Decided 2026-12-06: Coral hosts the modified `.onnx` on its own CDN, a Cloudflare R2 bucket:
https://cdn.nectarine.sh/models/discogs-track-embeddings-effnet-coral-1.onnx (uploaded and verified 2026-12-06). Built by
`src/tools/embedding-model/build_model.py` (output `discogs-track-embeddings-effnet-coral-1.onnx`,
SHA-256 `87026dec9a824a241b4eb5b7ca24e101b39759cf50aa59b6b8b071446ccfd54d` from upstream
`121cec42cf2f2973d9eb86aa1e65a88c5e18087d8faf1a96ddde577fb0a53fa0`). `InferenceService.EnsureModelExists`
downloads it and verifies the pinned SHA-256; Coral's builds are to ship it (fetched from the same URL at build
time, also hash-checked). Published files are never overwritten: a new model gets a new name and hash. It ships with `src/tools/embedding-model/LICENSE.md`: the upstream
licence, **CC BY-NC-SA 4.0** (confirmed from https://essentia.upf.edu/models.html and
https://essentia.upf.edu/models/LICENSE), which allows hosting a modified copy with attribution to UPF/MTG, a note
of what changed, the same licence, and no commercial use. That was already true of the `.pb` Coral downloads today.

### Supply chain

`microsoft/onnxruntime` has returned 404 on GitHub since ~2026-11-17; NuGet and PyPI still serve 1.32.0. Pinned to
`Microsoft.ML.OnnxRuntime` 1.32.0; mirror the `.nupkg`s Coral uses into a local feed, so builds don't depend on
Microsoft's channels. Fallback already validated against the same correctness bar: **OpenVINO** (Apache-2.0, loads
the same `.onnx`, same CPU speed; cosine 1.000000).

## Correctness

`tests/lib/Coral.Inference.Tests` (30 tests). Fixtures: three synthetic, licence-free clips (stereo 44.1 kHz with
drums, mono 48 kHz, stereo 22.05 kHz with 3 s of digital silence) and Essentia's outputs for them, built by
`Fixtures/generate.py` with Essentia's Linux release wheel in Docker (6.2 MB). Tests that need the model read its
path from `CORAL_EMBEDDING_MODEL` and skip without it; CI downloads it from the CDN (phase 2).

| Test | Bar |
|---|---|
| Decoded 16 kHz audio vs Essentia's MonoLoader | same length; every sample within 1e-6 |
| Mel frames vs Essentia's FrameCutter + TensorflowInputMusiCNN | same frame count; every band within 1e-4 |
| Model + mel on Essentia's audio, patch hop 62 | same patch count; worst patch cosine ≥ 0.9999; mean ≥ 0.99999 |
| Whole pipeline from the file vs Essentia (same patches) | mean cosine ≥ 0.99999 |
| Chunk sizes, reuse, concurrency, stereo mix, 16 kHz pass-through | identical results |
| < 2 s, silence, undecodable file, ffmpeg WAV header | defined error / finite output |

Also checked by hand on the 16 real library tracks (outside CI): cosine 1.0000000 to Coral.Essentia.Cli on the
same patches.

## Phases

1. **Coral.Inference on CPU**: done (`feat/inference-onnx-csharp`, 2957cdb).
2. **Wire in**: `InferenceService` delegates to the pipeline (done: model download with SHA-256 check,
   `EmbeddingException` → `InferenceException`, `Inference:CpuMemoryArena` setting, NumSharp dropped); CI downloads
   the model for the tests (done, from the CDN). Benchmark by timing Coral.Cli's `embeddings` command
   (`EmbeddingsCommand`; `BenchmarkCommand` is the search benchmark).
   **Full library re-scan** (~28k tracks on saturn): run with the arena off, logging throughput and process memory
   every few minutes; then the same library with the arena on. The arena default is whichever holds memory flat
   without costing throughput.
3. **GPU backends**: CUDA and DirectML probes; optional GPU package (CUDA runtime is large).
4. **Remove Essentia and the Python service** (decided 2026-12-06): `src/inference/Coral.Essentia.Cli`,
   `src/inference/Coral.Essentia.API`, the Dockerfile's `essentia-build` stage, the
   `CopyBindingLibraries`/`PublishEssentiaCli` targets in Coral.Api and Coral.Cli. Update CLAUDE.md: no Python
   GPU path, no Essentia, and embeddings are 1280-dim (it says 256).

### Later

Remaining in-process CPU per track (~1.8 s) plus ffmpeg's decode:

- The resampler is scalar (a floor and a branch per sample) and the move from ffmpeg into C# cost ~7% throughput
  against the spike; a tighter loop should win that back.
- In-process decoding through the FFmpeg libraries: removes ~0.2 s of process start-up per track.
- Mel in float, 512-point real FFT as a 256-point complex one, `TensorPrimitives` for filterbank and log: ~2× on the
  mel stage (~0.23 s).
- Int8 only with sensitive layers kept in float, and only if it passes the correctness bar.

## Found along the way

- **Duplicate-key failures** (fixed in phase 2): 76 of the 114 recorded failures on saturn were DuckDB "duplicate
  key" errors, and 63 of those tracks had an embedding anyway. Cause: the same track queued twice, both jobs
  inserting at once (reproduced on every such pair). `EmbeddingService` now serialises its writes; regression test
  in `EmbeddingServiceTests`. `EmbeddingWorker` also skips a track that is already in flight, so
  a duplicate job no longer costs an inference.
- **Hard disks pace a library scan, not the CPU.** On saturn's library disk (16 TB SATA HDD) a full scan ran at
  ~1.3 tracks/s with the disk queue at ~13, 17 ms per read and ~30 MB/s delivered, while the CPU sat at ~45%; the
  same pipeline does 3.5–3.9 tracks/s on files in the OS cache. Ten ffmpeg processes reading small interleaved
  chunks make the head seek. **Fixed** by `SequentialFilePrefetcher`: one reader pulls each file whole into the OS
  cache (4 MB reads, without `FileOptions.SequentialScan`, which made Windows drop the pages before ffmpeg read
  them), two files ahead of the workers. Measured 2026-12-12 on the same disk, ~145 uncached tracks per run,
  10 workers: no read-ahead 0.61–0.67 tracks/s (22 MB/s); read-ahead 2 files 4.19, 4.61, 4.69 tracks/s
  (~145 MB/s); read-ahead 6 files 2.65, 4.44, 2.68. The reader alone does ~195 MB/s, so the CPU paces the scan
  again. Coral.Cli's `embeddings` also sorts tracks by path, so an album is read in order.
- **Coral.Desktop's generated API models are stale on main** (regenerating from main's own openapi.json changes
  ~450 lines); left to the Desktop client's owner.

## Open risks

- MP3/AAC decoders differ slightly between ffmpeg builds (Essentia bundled its own); measured effect on the
  16 tracks: none at 7 decimals.
- Linux arm64 and macOS untested. Throughput measured on one Intel CPU with background load.
- Arena-off speed confirmed only on 32-track runs (settled by the phase 2 re-scan).

## Benchmark harness

The spike, the Essentia profiling harness, the Python ONNX reference, the backend comparisons and the net9/net11
harness live outside the repo (session scratch space); move them under `src/tools` if they should be kept.
