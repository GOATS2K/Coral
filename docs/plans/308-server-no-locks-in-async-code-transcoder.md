# 308. Server: no locks in async code (TranscoderService, ScanReporter)

## Goal

The user's rule: "I do not want locks being used in an asynchronous context." Remove the `lock` blocks from
`ScanReporter` and `TranscoderService` with no change in behaviour. No SemaphoreSlim, Monitor, hand-made spin loop or
other lock takes their place. Add the rule to CLAUDE.md. Tests pin today's guarantees first, pass on main, and keep
passing after the change.

One PR, two commits in this order: tests, then ScanReporter, then TranscoderService. ScanReporter is small and
independent, so it doesn't need a PR of its own.

## Every lock in src today

| Where | What | This task |
| --- | --- | --- |
| `src/server/Coral.Api/ScanReporter.cs` | `lock (progress)` x6 | Removed (part 1) |
| `src/lib/Coral.Services/TranscoderService.cs` | one `Lock _lock`, 8 `lock` blocks | Removed (part 2) |
| `src/lib/Coral.Services/ArtworkService.cs` `_semaphore` | `SemaphoreSlim(ProcessorCount)` + `WaitAsync`: limits parallel artwork work | Fine, kept |
| `src/server/Coral.Api/Workers/EmbeddingWorker.cs` `_semaphore` | `SemaphoreSlim(MaxConcurrentInstances)`: limits parallel inference | Fine, kept |
| `src/lib/Coral.Services/EmbeddingService.cs` `_writeLock` | async mutex around every DuckDB write | Not touched (#300 owns the file). See below |
| `src/server/Coral.Api/Workers/DirectoryEventTracker.cs` `_scanSemaphore` | async mutex around `TriggerScan` | Not touched. See below |
| `src/clients/Coral.Desktop/Api/CoralApi.cs` `_refreshLock` | async mutex: one token refresh at a time | Outside the area. Not touched |
| `src/clients/Coral.Desktop/Playback/LinuxMediaSession.cs` `lock (_gate)` x9 | sync blocks (no `await` inside), some in async methods | Outside the area. Open question 1 |
| `src/tools/Coral.Cli/Prototypes/FileWatcherPrototype.cs`, `Prototypes/DirectoryEventTracker.cs` | `lock` in watcher and timer callbacks | Prototype code, no `await` inside. Open question 1 |
| `Interlocked` (EmbeddingWorker `_inFlight`, ArtworkService, Cli EmbeddingsCommand, Desktop) | atomic counters | Not locks. Kept |

`SessionCacheService` (#296) and `EmbeddingService` (#300) are left alone.

**EmbeddingService._writeLock** protects DuckDB writes: two writes for the same track at once both deleted nothing and
the second insert failed with "duplicate key", so the track was recorded as failed (the field's own comment). DuckDB
allows one writer per connection pool anyway. It is needed while writes are delete-then-insert. A Channel-fed writer
would replace it, but that is #300's file.

**DirectoryEventTracker._scanSemaphore** makes one `TriggerScan` at a time drain the event bag and queue scans. The
debounce restarts on each event, so two `TriggerScan`s only overlap when one is still writing to the scan channel when
the next debounce fires. Without it, the second would take the events the first missed and queue its own scan: two
scans of one directory, not a wrong result. It is cheap and keeps scans in one batch, so keep it. (The `_debounceCts`
swap in `TrackEvent` is not atomic: two events at once can both start a debounce. Pre-existing, out of scope.)

## Part 1: ScanReporter

### What can go wrong today

Callers: the scan worker (one loop, one scan at a time: `RegisterScan`, `ReportIndexOperation`, `EmbeddingQueued`,
`AddExpectedEmbeddings`, `IndexingFinished`, `FailScan`, and `CompleteScan` for renames) and the embedding workers
(several at once: `ReportEmbeddingCompleted`). Readers: `ScanController`, `MusicFoldersController`, `LibraryHub`.

- `TracksAdded/Updated/Deleted += 1` with no lock: only the scan worker writes them, one event at a time, so no lost
  update today. An embedding worker reading them for its progress event can see them mid-scan. That is fine.
- `ExpectedTracks`, `EmbeddingsQueued`: also only written by the scan worker. The lock around them only matters against
  readers. `EmbeddingsCompleted` is the one counter written by several threads: the lock keeps it exact.
- `Completing`: the check-and-set under the lock makes the scan complete exactly once. This is the real guarantee.
- `CompleteScan`, `FailScan` and `EmitProgress` read without the lock: a progress event can carry numbers from two
  moments (Added from before, EmbeddingsCompleted from after). Cosmetic.
- `GetProgress` / `GetActiveScans` return the live object. JSON serialisation reads it while workers write it: the
  numbers can be a mix of two moments. No crash (ints are read whole). Cosmetic.
- `FailScan` and the completion can both run for one scan: `IndexingFinished` → `CompleteScan` → the hub send throws →
  the scan worker's catch calls `FailScan`, which still finds the scan (it is removed after the send). The client gets
  "complete" and "failed". Rare (the hub send has to throw), pre-existing.
- The scan stays in the active list until its complete event is sent. A client that reloads folders on the event can
  still see it as scanning. Pre-existing.

### What changes

- `ScanJobProgress` becomes an immutable `sealed record` with `init` properties. Same properties, same JSON, same
  OpenAPI schema (checked with the build's `openapi.json`: it must not change).
- `_scanJobs` stays a `ConcurrentDictionary<Guid, ScanJobProgress>`. Every change goes through one helper:

  ```csharp
  /// The new state, or null when the scan is gone. change must be pure: it can run more than once.
  private ScanJobProgress? Update(Guid id, Func<ScanJobProgress, ScanJobProgress> change)
  {
      while (_scanJobs.TryGetValue(id, out var current))
      {
          var next = change(current);
          if (_scanJobs.TryUpdate(id, next, current)) return next;
      }
      return null;
  }
  ```

  `TryUpdate` swaps only when the value is still `current`. When another thread changed it first, the loop reads the
  new value and applies the change again. Nobody waits on anybody: a retry only happens because another change
  succeeded. Records compare by value; a swap against an equal value gives the same result, so that is safe.
- Side effects (hub sends, completing) run only after the swap, from the state the swap returned. `change` only builds a
  new record.
- Completing once: `IndexingFinished` and `ReportEmbeddingCompleted` each swap in their change, then call
  `TryComplete(id)`, which swaps `Completing = true` only when `!Completing && IndexingDone && Completed >= Queued`.
  The one call whose swap turned `Completing` on completes the scan; the others see it already on and stop.
- One end per scan: `CompleteScan` and `FailScan` start with `_scanJobs.TryRemove`. Whoever removes it sends the one
  event (complete or failed), built from the removed state. This also fixes the "complete then failed" case and the
  stale active list above (the scan is gone before its event is sent). Those two are the only visible changes, both for
  the better. Open question 2.
- `GetProgress` / `GetActiveScans` return the immutable records: each one is one consistent moment.
- Progress events use the state their own swap returned, so the numbers in one event belong together.

## Part 2: TranscoderService

### What the lock protects (and must keep holding)

1. Two requests for the same output (`JobKey`) share one job.
2. A queued background job asked for at playback priority moves to the playback lane and runs once, before the
   background jobs.
3. A job is cancelled only when its last owner lets go and nothing pinned it.
4. Nobody joins a job at the moment it is cancelled (a new owner never gets a job that is about to be cancelled).
5. A job runs once: the worker's Queued → Running is a check-and-set (the job sits in both lanes after a move).
6. `QueuePosition` is computed from one consistent state.

State under the lock: `_jobsByKey`, every job's `Status`, `Priority`, `QueueSequence`, `Owners`, `Pinned`.
Outside it today: `_queueSequence` (only written inside), `LastAccessedAt` (written by `MarkAccessed` from any request
thread, read by the sweep), and job creation's disk work (`Directory.CreateDirectory`, `File.Exists`,
`encoder.ConfigureCommands`), which runs inside the lock.

### Shapes compared

**A. One state loop fed by a Channel (chosen).** One task owns all the state above. Everyone else sends it a message
(start, release, claim, finished, accessed, sweep) through an unbounded `Channel<Message>` and, when they need an
answer, awaits a `TaskCompletionSource` in the message (created with `RunContinuationsAsynchronously`, so a caller's
code never runs on the loop). Messages are handled one at a time, so every check-and-set above is a plain `if`.
The two lane channels and the workers stay as they are; only the worker's claim and finish go through the loop.
Follows the repo's Channels rule. Cost: `Release` becomes async (callers below). Disk work at job creation stays
serial, as it is today under the lock.

**B. Immutable state swapped with compare-and-swap** (`ImmutableInterlocked.Update` over one record of all jobs).
The update function can run more than once, so it can't create directories, configure the encoder, cancel a token or
complete a job's task. Every change would need a two-step protocol (reserve, then do the side effect, then fix up the
state if someone else won), and the retry loop under contention is close to the "spin loop of your own" the task rules
out. More code and harder to read than A. Rejected.

**C. Per-job atomic state** (`ConcurrentDictionary.GetOrAdd` with `Lazy<TranscodingJob>` for sharing, the status and
owner count packed in one `long` changed with `Interlocked.CompareExchange`). Guarantee 4 needs "owners = 0 and
not pinned → cancelled" and "add owner unless cancelled" to be one atomic step, which means a packed word, a CAS retry
loop, and a second step to swap a cancelled job out of the key map. Hard to get right and to review. Rejected.

A is the simplest that keeps every guarantee.

### Shape A in detail

Messages (records):

| Message | From | Answer | What the loop does |
| --- | --- | --- | --- |
| `Start(key, encoder, request, priority, owner)` | `StartJob` | the job | today's `lock` block in `StartJob`: reuse or create, move to playback, add owner or pin |
| `Release(jobId, owner)` | `Release` | done | today's `Release`: remove owner, cancel when none left and not pinned |
| `Claim(job)` | worker | bool | Queued → Running, sets `LastAccessedAt`; false when it is no longer Queued |
| `Finished(job, status, error)` | worker | none | sets `Status` (and `Error`), then completes `CompletionSource` |
| `Accessed(jobId)` | `MarkAccessed` | none | sets `LastAccessedAt` |
| `Sweep` | the sweep timer | none | today's `StopAbandonedStreams` |

- `StartJob` keeps its signature. The encoder check stays outside the loop (it throws `EncoderUnavailableException`
  before anything is sent), and `WaitForPlaylist` stays outside too (it polls the disk; only the job's `Status` is read).
- **QueuePosition stays synchronous.** After each message that changes the queue, the loop publishes an immutable
  `FrozenDictionary<Guid, int>` of queue positions (queued jobs sorted by priority, then sequence) into a field.
  `QueuePosition` reads it. It is always one consistent state, and a caller that awaited `StartJob` or `Release`
  sees its own change, because the loop publishes before it answers. So `TrackDeliveryService.GetTranscode`, the sync
  job DTOs and the downloads/transcodes controllers don't change. A sync job of N tracks is N dictionary lookups per
  poll, where an async `QueuePosition` would be N round trips through the loop. The loop keeps a `HashSet` of queued
  jobs so building the map doesn't scan every job ever made.
- **Release becomes `Task Release(Guid jobId, Guid owner)`.** It must stay awaited: today the job is cancelled when
  `Release` returns, and the sync job status read right after must say so. Callers:
  - `TrackDeliveryService.CancelSyncJob` → `Task<bool> CancelSyncJob`, awaits each release. `ITrackDeliveryService`
    changes with it.
  - `DownloadsController.CancelSyncJob` → `async Task<ActionResult>`. Same route, same responses, same operation id
    (the build's `openapi.json` must not change).
  - `StreamController` only calls `MarkAccessed` (stays sync, sends a message without waiting).
  - Coral.Cli only registers `TranscoderService` in DI: no change.
  - The existing transcoder tests' `service.Release(...)` become `await service.Release(...)`.
- `MarkAccessed` stays `void`: `TryWrite` of an `Accessed` message. Nobody needs an answer. The sweep and the access
  both go through the loop, so `LastAccessedAt` has one writer.
- `_queueSequence` becomes a plain field of the loop.
- The sweep `Timer` stays; its callback only does `TryWrite(new Sweep())`.
- `Status`, `Priority`, `QueueSequence`, `Owners`, `Pinned` and `LastAccessedAt` are written only by the loop.
  Readers outside (`GetTranscode`, `WaitForPlaylist`, the tests) read `Status`/`Priority`/`Error` without
  synchronisation, as they do today (one enum or reference read is atomic).
- `Execute` keeps running the encoder, moving the partial file and deleting it, on the worker. It no longer writes
  `Status`: it cleans up first, then sends `Finished`. The loop sets the status and then completes `Completion`, so a
  caller that awaits `Completion` sees the status and no partial file. The worker needs no answer: its next `Claim`
  comes after `Finished` in the channel.
- Cancelling a running job: the loop calls `job.Cancellation.Cancel()` as today under the lock. The encoder's kill
  callback runs there; it is short.
- Job creation's disk work stays in the loop (as it is in the lock today). Moving it out would make two requests
  create two directories and then throw one away. Open question 3.

**One message throws.** Each message is handled in its own `try`/`catch`. The exception goes to that message's answer
(`StartJob` throws it to its caller, as today when `ConfigureCommands` or `CreateDirectory` throws), is logged, and the
loop reads the next message. State is written only after the step that can throw (as today: the job is created first,
then added to the maps), so a failed `Start` leaves nothing behind. A message with no answer (`Accessed`, `Sweep`) only
logs.

**Shutdown.** `Dispose` stops the sweep timer and cancels `_shutdown` as today, then sends one last `Shutdown` message.
The loop cancels the running encoders (today `Dispose` does this directly) and goes on answering messages until every
worker has exited (a worker ends after its current job: its `Claim` returns false after shutdown, and its `Finished`
is still answered, so the job ends Cancelled as today). Then the loop completes the channel and ends. After that, a
caller's message can't be written: `StartJob` and `Release` throw `ObjectDisposedException`, `MarkAccessed` does
nothing. Every message that got into the channel is answered, so no caller waits forever on the loop. Queued jobs keep
today's behaviour: their `Completion` stays open (open question 4).

## Files

- `src/server/Coral.Api/ScanReporter.cs`, `src/server/Coral.Api/ScanModels.cs`
- `src/lib/Coral.Services/TranscoderService.cs`
- `src/lib/Coral.Services/Delivery/TrackDeliveryService.cs` (`CancelSyncJob` async)
- `src/server/Coral.Api/Controllers/DownloadsController.cs` (`CancelSyncJob` async)
- `src/lib/Coral.Encoders/TranscodingJob.cs` (doc comments only: who writes which field)
- `tests/lib/Coral.Api.Tests/ScanReporterTests.cs` (new)
- `tests/lib/Coral.Services.Tests/TranscoderServiceConcurrencyTests.cs` (new), `TranscoderServiceTests.cs` (`await Release`)
- `CLAUDE.md`: one line under "Notes to Claude", next to the Channels rule:
  "- No locks in async code (`lock`, `Monitor`, a `SemaphoreSlim` used as a mutex): give the state one owner (a loop fed by a Channel) or swap immutable state atomically."
- `src/server/Coral.Api/openapi.json`: rebuilt; it must come out unchanged.

## Tests

Written first, run on main (they must pass there), committed, then kept through the change.

No sleeps and no timing. Every wait is a `TaskCompletionSource` with a `WaitAsync` safety timeout so a broken test
fails instead of hanging.

**Fake encoder (`GateEncoder`).** `ConfigureCommands` counts calls per job and can block on a gate (to hold a job in
creation). The command it builds is `cat` writing to the job's output file, with stdin from
`PipeSource.Create(async (stream, ct) => { started[job].TrySetResult(); await finish[job].Task.WaitAsync(ct); write "x" })`.
So the test knows exactly when a job started running and decides when it ends. Cancelling kills `cat` as it kills
FFmpeg. These tests need no FFmpeg and no user data folder (the test run's own scratch folder is enough), so they run
in CI, where the FFmpeg tests skip.

TranscoderService:
1. Two `StartJob`s of the same output at once (the first held inside `ConfigureCommands` by the gate, the second sent
   meanwhile) return the same job, and `ConfigureCommands` ran once.
2. One worker held by a running blocker; background job A, then background job X; X asked again at playback →
   same job, priority Playback, queue position 1. Free the blocker: X starts before A, and X's command starts once
   (it sits in both lanes).
3. A release races a new owner: owner A holds a queued job; `Release(A)` and `StartJob(same output, owner B)` start
   together (both wait on one gate TCS, then run on the thread pool), 200 rounds. Each round B's job is never
   Cancelled: either it is the old job (not cancelled) or a new one.
4. Cancel while queued: last owner releases → Cancelled, `Completion` cancelled, `QueuePosition` null; after the
   blocker ends, the job's command never starts.
5. Cancel while running: wait for its start, release → `Completion` cancelled, Cancelled, partial file gone.
6. A pinned job keeps running after its last owner releases (exists for FFmpeg; repeated with the fake encoder).
7. A start that throws (`ConfigureCommands` throws once) reaches the caller, and the next `StartJob` still works.
8. After `Dispose`, `StartJob` throws `ObjectDisposedException` and a running job ends Cancelled. (Part 2 behaviour:
   added with the change, since today's `StartJob` after `Dispose` queues a job that never runs.)

ScanReporter (`IHubContext` from NSubstitute, the `ILibraryHubClient` calls counted):
1. The last embedding finishes at the same moment as indexing: `IndexingFinished` and the last
   `ReportEmbeddingCompleted` start together on one gate, 200 rounds; each round exactly one `LibraryScanComplete`.
2. Many embeddings complete at once (64 tasks on one gate): `EmbeddingsCompleted` is exact in the complete event, which
   is sent once.
3. Indexing done with no embeddings queued completes at once; with some queued it waits for the last one.
4. Skip lowers `ExpectedTracks` and counts `TracksSkipped`; Create/Update/Delete count.
5. (After the change) a fail and a complete racing for one scan send one event.

Run: `dotnet test tests/lib/Coral.Services.Tests --filter Transcoder` and `dotnet test tests/lib/Coral.Api.Tests --filter ScanReporter`,
then the full `dotnet test`, and the existing FFmpeg transcoder tests with `CORAL_Paths__Data` set.

## Copy

No user-facing text changes. Server log lines added for a message that throws, in the existing log style
("Transcoder message {Message} failed").

## Open questions

1. Coral.Desktop's `LinuxMediaSession` and Coral.Cli's prototypes also use `lock`, with no `await` inside the blocks.
   I leave them out: the task names two classes, Desktop is outside the area and the Cli prototypes are dead-end
   experiments. Say if they should get their own task.
2. ScanReporter removes the scan before sending its complete or failed event, so one scan sends one end event and is
   gone from the active list when the event arrives. Today a scan can send "complete" then "failed" when the hub send
   throws, and can still be listed when its event arrives. I take this as a fix, not a behaviour change to avoid.
3. Job creation's disk work stays serial in the loop, as under today's lock. Fine for a home server; say if it should
   move out.
4. At shutdown, queued jobs' `Completion` stays open, as today. Cancelling them would end waiting file requests sooner.
   Kept as today unless you want it.
