# 368: Coral.Web gapless playback for lossless albums

## Goal

Lossless tracks that follow each other in the queue play without a gap in Coral.Web. One audio element, one
MediaSource and one SourceBuffer carry the whole run of lossless tracks. The next track's fMP4 segments go right after
the current track's audio, so the browser plays one continuous stream. Everything `engine.ts` does today keeps working.
No visible UI changes and no copy changes.

The server also prepares the next 2 tracks while one plays, so upcoming tracks load at once. This applies to every
track type and quality, lossy tracks and today's hls.js path included. The player tells the server which tracks to
prepare. Prepared work never delays a track someone is waiting for. A prepared job stays alive while it is still
coming up, and ends when it is not.

## What I checked

- **The box's browser plays FLAC in MediaSource.** HeadlessChrome 160 (Playwright's headless shell) says yes to
  `audio/mp4; codecs="flac"` and `mp4a.40.2`, no to `audio/mp4; codecs="mp3"`. It has `SourceBuffer.changeType` and
  `AudioWorkletNode`.
- **Gapless works there, with the placement this plan uses.** A probe (`/job/work/probe-src`): one 9 s pink-noise
  recording (fixed seed, low-passed), cut into 3 FLAC tracks at samples 133337 and 270001 (not on a 4096-sample FLAC
  frame or a segment boundary). Each track became fMP4 HLS with the server's ffmpeg arguments (`-c:a copy -f hls
  -hls_playlist_type event -hls_segment_type fmp4 -hls_fmp4_init_filename init.mp4`, with `-hls_time 1` so each track
  has several segments). The probe appended all 3 into one SourceBuffer, setting `timestampOffset` to
  `buffered.end` before each track's init segment. It captured the element's output through
  `createMediaElementSource` into an AudioWorklet (AudioContext at 44100 Hz). Result: one buffered range (0 to
  8.999997 s), and all 396,900 samples match the original within 0.16 of one 16-bit step. So joins are exact, and
  `buffered.end` (rounded to µs) is a correct start for the next track.
- **The server's streams**: `GET /api/stream/tracks/{id}?delivery=hls:fmp4` links to an EVENT playlist with
  `#EXT-X-MAP:URI="init.mp4"` and separate `playlistN.m4s` files (5 s each, no byte ranges). The playlist grows while
  ffmpeg remuxes and ends with `#EXT-X-ENDLIST`. Asking again with the same parameters returns the job it already has
  (`TranscoderService` keys jobs by track, format, output, segment type and bitrate).
- **The transcoder on main** (`src/lib/Coral.Services/TranscoderService.cs`):
  - `TrackDeliveryService.CreateStream` calls `StartJob(request, TranscodePriority.Playback)`. For HLS it returns only
    once the playlist exists.
  - The workers (`MaxConcurrentJobs`) take the playback lane before the background lane. That order only applies to
    queued jobs. A running job keeps its worker until it ends, so with 1 worker, one running prepared job would hold
    up a track someone is waiting for.
  - A queued background job asked for at playback priority moves to the playback lane.
  - `StopAbandonedStreams` cancels a running HLS job whose `LastAccessedAt` is older than `AbandonedStreamSeconds`.
    `LastAccessedAt` is set when a worker claims the job and on every HLS file request. Asking for the link again does
    not set it.
  - `IsReusable` makes a new job when the old one failed, was cancelled, or its playlist file is gone.
  - A cancelled HLS job deletes its folder. `ScheduledTasksWorker` empties the HLS folder when the server stops, and
    a restart forgets every job. After that, a link the player already holds answers 404.
- **hls.js 1.7.4** uses `ManagedMediaSource` when `MediaSource` is missing (`utils/mediasource-helper.ts`), so iPhone
  Safari 17.1+ already plays through hls.js today. Only older iOS uses the native HLS path.
- **The test library on the coral service**: most albums are FLAC 44.1 kHz/16-bit. Others are MP3, AAC, or FLAC
  with WAV (SonoBus). There are no 24-bit or 48 kHz FLAC albums, so the sample-rate change is tested with fixtures only.
- Settings › Streaming quality defaults to `original`. Lossless sources then arrive as FLAC (PCM as FLAC). With an AAC
  quality they arrive as AAC.

## Which tracks go gapless

A track goes on the gapless path when all of these are true:
- the browser has `window.MediaSource`;
- the stream it gets is fMP4 with a lossless codec (`codec` in the StreamDto is `flac` or `alac`) that
  `MediaSource.isTypeSupported` accepts.

The track's format and the quality setting give the first guess, before the link is asked for: a lossless source
with quality `original`. The StreamDto confirms it.

Everything else keeps today's hls.js path, unchanged. That covers MP3 (MPEG-TS), AAC, Opus, and lossless sent as AAC
by the quality setting. Lossy audio is never re-encoded and never trimmed.

Transitions:
- **lossless → lossless**: gapless (appended into the same SourceBuffer).
- **lossless → lossy**: once the lossless track is fully appended and the next is lossy, the pipeline calls
  `endOfStream()`. `ended` fires at the real end, and `next(true)` loads the lossy track with hls.js, as today. A
  small gap stays.
- **lossy → lossless**: hls.js `ended` → `next(true)` starts a new gapless pipeline for that track. A small gap
  stays.
- **Where MediaSource is missing** (older iOS Safari): today's native HLS path, unchanged.

**ManagedMediaSource (iPhone Safari)**: not in this task. iPhone keeps hls.js over ManagedMediaSource, as today.
It would need the `startstreaming`/`endstreaming` events, eviction at any time, and `disableRemotePlayback`. There
is no WebKit in the box to test that. It is worth its own task, tested on a phone.

## Design

Small modules in `src/clients/Coral.Web/src/player/`. `engine.ts` keeps the commands and atoms, and picks a path per
track.

### `stream.ts` (new; moved out of engine.ts)

- `codecs`, `qualityFor(track)` and `streamLink(track, { prepare? })`, moved from engine.ts. The prefetcher and
  playback build the query in this one place. It returns the whole StreamDto (link, codec, container), so the engine
  can choose the path.
- `wantsGapless(track)`: the first guess above.

### `upNext.ts` (new, pure, no Jotai or DOM imports)

`upNext(queue, index, interlude, repeat, count)` returns the entries that will play after the current one, in order.
It follows the same rules as `next(true)`:
- after an interlude: the queue at `index + 1`;
- repeat one: the current entry again;
- repeat all: wraps to the start;
- autoplay: nothing past the end. The recommendations join the queue only when it runs out, as today.

The prefetcher and the gapless pipeline both use it, so both agree on what "next" is.

### `prefetch.ts` (new): prepare the next 2 tracks on the server

- It subscribes to `queueAtom`, `indexAtom`, `interludeAtom`, `repeatAtom`, `shuffleAtom` and `streamQualityAtom`.
  `upNext(…, 2)` gives the next 2 entries that will really play, so shuffle, repeat all and queue edits are followed.
  When the pair of (item key, quality) changes, it asks the server to prepare the entries that are new in the pair.
- **The playing track goes first.** It sends nothing for a newly loaded track until that track's own stream request
  has returned and the element has fired `playing`. When the track was loaded paused (Play on take over paused), it
  waits only for the stream request. A new `load()` resets this, so the prepare requests of the old track stop.
- **Same request as playback**: `streamLink(track, { prepare: true })` sends the same `delivery`, `codecs` and
  `quality` as the later playback request, plus `prepare=true`. The server finds the same `JobKey`, so playback
  later reuses the job and starts no second one.
- **Keep-alive**: while an entry stays in the next 2, it sends the same prepare request again every 20 s. The
  server takes that as a sign of life (below). An entry that leaves the next 2 gets no more requests. Its job then
  ends through the normal 60 s abandoned-stream sweep, if it is still running.
- It keeps no links. When a track is about to load (the engine's `load`, or the gapless pipeline starting the next
  track), the player asks for the link again without `prepare`. That returns the prepared job, or a new one if the
  files were cleaned up.
- **A job that was cleaned up** (server restart, a cancelled job): a 404 on the playlist or a segment makes the
  player ask for the link again and carry on.
  - Gapless path: from the same segment number in the new job's playlist. The pipeline waits for the playlist to
    reach that segment. A remux of the same file gives the same segments.
  - hls.js and native HLS: `load(playing, position)`.
  - After 3 failed new links in a row, the track goes to the "can't play, skipping" path, as today.
- It runs only while this tab is the player (`isLocalPlayer`) and the queue is local. Failures are logged with
  `console.info` and ignored.

### Server: `prepare` on `GET /api/stream/tracks/{trackId}` (smallest change that meets the rules)

Asking for the next links early is most of it. These are the changes it needs on top of that:

- **`StreamController.GetStream`**: a new optional query parameter `prepare` (bool, default false), passed to
  `TrackDeliveryService.CreateStream`.
  - With `prepare=true` it calls `StartJob(request, TranscodePriority.Prepare)` and returns the StreamDto at once,
    without waiting for the playlist. Nobody listens yet, so the request should not sit in the queue.
  - Without it, nothing changes.
  - This is an addition to the API: `openapi.json` (from the build), `schema.d.ts` (`bun generate-client`),
    Desktop's `Models.g.cs` (the generator script, probably no change) and `VERSION` 1.1.0 → 1.2.0.
- **`TranscodePriority.Prepare`** (between `Playback` and `Background`) and a third channel, so the worker order is
  playback, then prepare, then background (offline sync). `QueueSnapshot` already orders by the enum.
- **Promotion**: when a playback request finds its job queued at `Prepare` (or `Background`, as today), the job moves
  to the playback lane. A running prepared job gets `Priority = Playback`, so it can no longer be pre-empted. Either
  way the same job is used, so no second job starts.
- **A track someone is waiting for goes first**, also with `MaxConcurrentJobs` = 1 and several listeners. After a
  playback job is queued, the state loop checks whether all workers are busy and one of them runs a `Prepare` job.
  If so, it cancels the prepared job that started last ("Made way for playback"). It also queues a new job for the
  same key in the prepare lane, so that track is still prepared once a worker is free. The freed worker takes the
  playback job first. Queued prepared jobs never go ahead of playback, because of the lane order. Running background
  jobs are not pre-empted (as today; outside this task).
- **Kept alive while it is still coming up**: `HandleStart` on an existing job sets `LastAccessedAt = now`. The
  prepare request every 20 s keeps a slow prepared encode from being swept. Playback requests do the same, which is
  harmless. A job for a track that is no longer coming up gets no more requests and is swept after
  `AbandonedStreamSeconds`, as today. Finished jobs are never swept.
- Everything stays in the one state loop that owns the job state. There are no locks.

### `playlist.ts` (new, pure)

- A small parser for the server's media playlists: the `EXT-X-MAP` URI, segments (URI, `EXTINF` duration, start
  time from the sum of the earlier durations) and `EXT-X-ENDLIST`. URIs are resolved against the playlist URL.
- `segmentAt(playlist, seconds)` is used only to choose which segment to fetch for a seek. Where the audio goes comes
  from the fMP4's own timestamps (`tfdt`) plus the track's `timestampOffset`, never from these sums.

### `sourceQueue.ts` (new): every SourceBuffer change goes through one queue (fix 1)

- One FIFO of operations: `append(data, offset)`, `remove(start, end)`, `changeType(mime)`. Each runs only when the
  buffer is not `updating` and waits for its `updateend`. Each returns a promise.
- Each `append` sets `timestampOffset` to its own track's offset just before `appendBuffer`, inside the queue. Two
  tracks' appends can never use each other's offset.
- Nothing calls `remove`, `appendBuffer`, `timestampOffset` or `changeType` on the SourceBuffer outside this module.
- `abort` support for a reset: it drops the operations that have not started, and rejects their promises.

### `gapless.ts` (new): the pipeline for a run of lossless tracks

State: a list of loaded entries `{ item, stream, playlist, offset, end, complete, nextSegment }`, starting with the
current one. It is owned by this module and changed only from its own loop: one async loader, woken by events
(`timeupdate`, `seeking`, playlist refresh, `setNext`), so two loads never run at once.

- **Start**: `start(item, stream, at)` makes a new MediaSource on the engine's element (as `detach()` does today
  for hls.js), adds a SourceBuffer for the stream's codec and appends the init segment. It then appends from the
  segment that holds `at`. The first track's offset is 0.
- **Loading the current track**: it fetches segments in order from the first one not yet buffered at or after the
  playhead. While the playlist has no `ENDLIST`, it fetches the playlist again about every 2 s while it needs
  more segments. A track is **complete** when its playlist has ended and its last segment is appended (fix 2).
- **The next track** (fixes 2 and 4): as soon as the current track is complete, it asks for the next entry's link
  again (`upNext(…, 1)`) and loads its playlist. It changes type if the mime differs, and sets the next track's
  `offset` to the end of the buffered range that holds the current track's last appended audio. That is the real
  end of what was appended, never the sum of `EXTINF`s. Then it appends the next track's init segment and segments
  at that offset. When that track is complete, the same happens for the one after it, within the budget below.
- **Budget for the quota** (fix 4): it stops loading ahead when the buffered audio ahead of the playhead passes
  about 8 MB of appended bytes or 120 s, whichever comes first. Before each append it removes audio more than 10 s
  behind the playhead, through the queue. 8 MB stays under Chromium's audio SourceBuffer limit (about 12 MB; I will
  confirm the number in Chromium's source, or measure it in a test, while building). That limit is about 110 s of
  CD-quality FLAC, but only about 25 s of 24-bit/96 kHz, so the byte limit is the one that matters.
- **A failed append is never skipped** (fix 3): on `QuotaExceededError` it removes the played audio (`0` to
  `currentTime − 2`) and appends the same segment again. If there is nothing behind the playhead to remove, it waits
  for the next `timeupdate` and tries again. Failed segment fetches are tried again with backoff (500 ms, doubling,
  up to 3 tries in a row). Then the track goes to the "can't play, skipping" path. Any other append error, or a
  MediaSource `error`, goes to that path too.
- **The next entry changes** (queue edit, shuffle, repeat, quality): the engine calls `setNext(item | null)` when
  `upNext(…, 1)` changes. If audio of the old next track was already appended, the pipeline drops the loaded
  entries after the current one and queues `remove(current.end, Infinity)`. It then loads the new next entry at the
  same offset. If the new next is not gapless (or there is none), it calls `endOfStream()` once the current track is
  complete.
- **Hearing the next track** (heard, not appended): `currentTime` passes the next entry's `offset`. It is checked on
  `timeupdate` and by a timer set to the expected moment while playing. The timer is reset on `ratechange`, pause
  and seek. Then the pipeline calls the engine's `onAdvance(item)` and drops the played entry from its list.
- **Positions stay relative to the track**: `position() = currentTime − current.offset`, clamped to 0 and the
  track's length, so the last moments before a join never show the next track's time.
  `seek(seconds)` sets `currentTime = current.offset + seconds`.
- **Seek past what has loaded**: the loader sees that the playhead is not buffered. It drops what is queued and not
  started, and fetches from `segmentAt(seconds)`. If that segment is not in a growing playlist yet, it keeps
  fetching the playlist until it is (buffering shows from the element's `waiting` event, as today). Seeking inside
  the current track keeps an already appended next track.
- **End of the run**: when the last entry is complete and `upNext` is empty or not gapless, it calls
  `endOfStream()`. The element fires `ended`, and the engine's existing `ended` handler runs `next(true)`: stop,
  autoplay, or the lossy track.
- `destroy()`: abort the queue, stop fetches (an `AbortController` per pipeline), end and revoke the MediaSource.

### `engine.ts` (changed, kept small)

- `load()` chooses: `wantsGapless(track) && stream is lossless fMP4` → `gapless.start(...)`, else hls.js or native
  HLS as today. `detach()` also destroys the gapless pipeline.
- New `advance(item)` for `onAdvance`. It does what `next(true)` plus `load()` do for the state, without loading:
  - `indexAtom` (or clears the interlude), `positionAtom`, `durationAtom`;
  - resets `played` and `logged`, and runs `loadMoreLikeThis`;
  - clears `cantPlay`, and calls `updatePosition()` / `syncMediaSession`. The hub's atom subscriptions then report
    the new current item and position.
  - repeat one: the same item key again, so nothing but the position changes.
- A store subscription (as in `prefetch.ts`) calls `gapless.setNext(upNext(…, 1)[0])` while the gapless path plays.
- `timeupdate`, `seek`, `previous` (restart = seek 0), play logging, `positionAtom` and the media session's
  `position()` use the track-relative position from the path that plays. hls.js and native HLS keep
  `audio.currentTime`.
- `next()`, `previous()`, `playIndex`, interludes, `takeOver(at)`, `release`, `stop`, `reset`: unchanged. A jump the
  user asks for rebuilds the pipeline from that track. Only automatic transitions are gapless.
- `next(true)` with repeat one on the gapless path is never reached by `ended` mid-run. The repeat comes from
  `upNext`.
- Dev hook: `window.__coral` also gets `gapless()` (offsets, buffered ranges, loaded entries) for the tests.

## Files

- `src/clients/Coral.Web/src/player/engine.ts` (changed)
- `src/clients/Coral.Web/src/player/stream.ts`, `upNext.ts`, `prefetch.ts`, `playlist.ts`, `sourceQueue.ts`,
  `gapless.ts` (new)
- `tests/clients/Coral.Web.Tests/upNext.test.ts`, `playlist.test.ts` (new, bun test)
- `src/clients/Coral.Web/e2e/gapless.spec.ts`, `e2e/capture.ts` (output capture and comparison helpers),
  `e2e/fixtures/make-gapless.sh` and `e2e/fixtures/gapless/` (generated fixtures, committed like `stream/`)
- `src/clients/Coral.Web/e2e/mock-api.ts` (lossless tracks, per-track stream links, a growing playlist the test
  controls, request counting for prefetch)
- `src/clients/Coral.Web/e2e/prefetch.spec.ts` (new)
- `src/server/Coral.Api/Controllers/StreamController.cs`, `src/lib/Coral.Services/Delivery/TrackDeliveryService.cs`
  (`prepare`)
- `src/lib/Coral.Encoders/TranscodingJob.cs` (`TranscodePriority.Prepare`), `src/lib/Coral.Services/TranscoderService.cs`
  (the prepare lane, promotion, pre-emption, keep-alive)
- `src/server/Coral.Api/openapi.json` (build output), `src/clients/Coral.Web/src/api/schema.d.ts`,
  `src/clients/Coral.Desktop/Api/Models.g.cs` (if the script changes it), `VERSION`
- `tests/lib/Coral.Services.Tests/TranscoderServiceConcurrencyTests.cs`, `TranscoderServiceTests.cs`,
  and the delivery service tests (`prepare` uses `Prepare` and returns without waiting)
- `/job/work/real-album/` (not in the repo): the script that measures joins on the coral service

## How I will test it

### Fixtures (`make-gapless.sh`, ffmpeg)

- One recording: pink noise from `anoisesrc` with a fixed seed, low-passed at 6 kHz, 16-bit, 44.1 kHz. Mono and
  short, so the committed files stay under about 1 MB. A wrong offset of even one sample shows in noise. A steady
  tone can hide it.
- It is cut into 3 tracks of about 2.5 s at sample positions that are not multiples of 4096 (the FLAC block size)
  and not on a segment boundary. Each track is encoded to FLAC, then made into fMP4 HLS with the server's arguments
  and `-hls_time 1`, so each track has 3 segments.
- A 4th track at 48 kHz/24-bit, cut from the same noise made at that rate, for the sample-rate change.
- `orig.wav` (and the 48 kHz one) is kept as the reference.

### Capture and comparison (`capture.ts`)

- The test connects `window.__coral.audio` through `createMediaElementSource` to an AudioWorklet (AudioContext at
  44100 Hz). The worklet collects Float32 samples until `ended`.
- In Node, it finds where the original starts in the capture (exact match of the first 256 samples). It then
  compares every sample with the expected audio: the tracks that should have played, joined. It reports, per join,
  the offset that matches best within ±2000 samples (missing or extra samples), the longest run of silence, and the
  largest difference.
- Pass: offset 0 at every join, and every sample within one 16-bit step (rounding). The numbers per join go in the
  test output and in the PR.

### `gapless.spec.ts` (mocked API, assertions that retry, no fixed waits, phone and desktop)

1. **Three FLAC tracks in a row**: play the album. Output = t1+t2+t3 exactly. The title and position change only
   when `currentTime` passes each offset: poll the shown title, and at that moment check `audio.currentTime ≥
   offset`. The position shown never passes the track's length.
2. **Seek close to the end, then the transition**: seek track 1 to 0.3 s before its end, before track 1 has fully
   loaded. Output from the seek point matches the original across the join.
3. **The next track changed after it was appended**: wait until `__coral.gapless()` shows t2 appended, then put t3
   next (Play next) and remove t2. Output = t1+t3, and t2's audio is never heard.
4. **A playlist that is still growing**: the mock serves t1's playlist without `ENDLIST` and with 1 segment. It adds
   segments only when the test releases them (the `MockServer` gate used by other specs). The join is still exact,
   and t2 is not appended before t1's playlist has ended. A seek past t1's loaded part while it grows shows
   buffering, then plays from there.
5. **A failed append (quota) is tried again**: an init script wraps `SourceBuffer.prototype.appendBuffer` to throw
   a real `QuotaExceededError` once, on a set call. Output is still exact, and the log shows the removal and the
   retry.
6. **A change to a different sample rate and bit depth** (t2 → the 48 kHz/24-bit track → t3): it plays on to `ended`
   without a stall (no `waiting` that lasts, the title reaches the last track). The gap at each of these joins is
   measured and reported in the PR (it may not be gapless, because the decoder is set up again).
7. **Lossless → lossy → lossless**: a FLAC track, then the existing AAC fixture, then FLAC. It plays through all
   three. The AAC track uses hls.js (`__coral.hls()` is set while it plays).
8. **Repeat one** on a FLAC track plays it again without reloading, and repeat all wraps to the first track.

### `prefetch.spec.ts` (mocked API)

- **Order**: no `prepare=true` request goes out before the current track's own stream request has returned and the
  element has fired `playing`. The mock holds the current track's stream request with the `MockServer` gate and
  checks that no prepare request arrived meanwhile.
- **The next 2 when playback starts**: exactly the next 2 tracks get `prepare=true` requests, with the same
  `delivery`, `codecs` and `quality` as their playback requests later. That covers a FLAC album, an MP3 track
  (`hls:ts`) and an AAC quality setting.
- **After shuffle on, Play next, a removal and a move**: the new next 2 are requested. Tracks still in the pair are
  not requested again, except for the keep-alive. Repeat all at the end of the queue prepares the first tracks.
- **Keep-alive**: with `page.clock` paused and then run forward 20 s, the pair is asked for again. A track that left
  the pair is not.
- **When a prepared track starts loading**, its link is asked for again without `prepare`.
- **A cleaned-up job**: the mock answers 404 once for a segment (gapless path) and for a playlist (hls.js path). The
  player asks for a new link and plays on.

### Server tests (xUnit, the gate encoder in `TranscoderServiceConcurrencyTests`)

- `Prepare` returns before the playlist exists, and runs only after the queued playback jobs.
- **Playing a prepared track starts no second job**: a playback request for a queued prepared job moves that job to
  the playback lane, and one for a running or finished one returns the same job id. One encoder run in all cases.
- **A track someone is waiting for goes first**: with `MaxConcurrentJobs` = 1 and a running prepared job, a playback
  request from another listener pre-empts it and runs at once. The prepared track then runs again after it. Queued
  prepared jobs from 2 listeners never go ahead of a playback job.
- **A prepared job slower than `AbandonedStreamSeconds` stays usable**: `AbandonedStreamSeconds` = 1 and a gated
  encode that runs 3 s. Asking again every 0.5 s keeps it running, and a playback request then gets the same job.
- **A prepared job for a track no longer coming up still ends**: the same set-up with no further requests is
  cancelled by the sweep.
- **A job whose files are gone**: the next request starts a new job (`IsReusable`, already true; one test to pin
  it).
- The delivery service: `prepare=true` calls `StartJob` with `Prepare`. The controller passes the flag through.

### Existing tests

- `bun run e2e` (all specs, mocked), `bun run test`, `bunx eslint .`. The existing specs play the AAC fixture,
  so they use the hls.js path. Play on, media session and playing specs must still pass.
- The unit tests for `upNext` (interlude, repeat one/all, end of queue) and the playlist parser (growing, ended,
  relative URIs).

### Real album on the coral service

- A spec run with `CORAL_E2E=coral`: play a FLAC album (for example "Let Go / One Condition", or 3 tracks of "Lucky
  Guess"), seek each track to a few seconds before its end, and check that two transitions advance the title with no
  lasting `waiting` and no new MediaSource (`__coral.gapless()` keeps the same pipeline).
- A script in `/job/work/real-album/`: it captures the same playback, downloads the tracks' original FLACs from the
  API and decodes them with ffmpeg. It then compares the samples around each join as above. The PR reports the
  numbers.
- The branch's API (`.kiruna/scratch-api.sh`) with `bun dev` pointed at it: play an album, a shuffled queue and an MP3
  track. The server log shows each track transcoded or remuxed once, and the next 2 prepared after the current one
  started. It shows no "Made way for playback" while one person listens on a free worker. `dotnet test` runs the
  server tests.

### Browsers

Only Playwright's headless Chromium 160 is in the box, and no other browser may be installed. The PR says so. Edge,
Firefox and Safari need a manual check. Firefox and Safari desktop have MediaSource with FLAC, so they take the same
path.

## Open questions

1. **Autoplay (∞) at the end of the queue** keeps a gap: the recommendations join the queue only when it runs out,
   as today. Adding them as soon as the last track is fully loaded would make it gapless, but "Up next" would show
   them earlier. I left it out; say if you want it.
2. **ManagedMediaSource on iPhone**: left for its own task (see above).
3. **The sample-rate or bit-depth change** plays on. Whether it is gapless will come from the test (Chromium sets
   the decoder up again on a new init segment).
4. **The keep-alive every 20 s** assumes `AbandonedStreamSeconds` is at least about 40 s (the default is 60). The web
   app cannot read that setting without admin rights. If an admin sets it lower, a slow prepared encode can still be
   cancelled, and it is started again when the track loads.
5. **The coral service runs main's server**, which ignores `prepare`. There a prepare request acts as a normal
   playback request. The server checks use `.kiruna/scratch-api.sh` (the branch's API).
