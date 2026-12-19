# 368: Coral.Web gapless playback for lossless albums

## Goal

Lossless tracks that follow each other in the queue play without a gap in Coral.Web. One audio element, one
MediaSource and one SourceBuffer carry the whole run of lossless tracks. The next track's fMP4 segments go right after
the current track's audio, so the browser plays one continuous stream. Everything `engine.ts` does today keeps working.
No visible UI changes and no copy changes.

The server prepares the next 2 tracks while one plays, so upcoming tracks load at once. This applies to every track
type and quality, lossy tracks and today's hls.js path included. The player asks for their stream links early, with
the same `GET /api/stream/tracks/{trackId}` parameters it uses for playback. The server then starts the job, or
returns the job it already has. No server changes: no new endpoint or parameter, and no queue logic, priority or
`AbandonedStreamSeconds` changes (the user's decision).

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
- **The transcoder on main** (`src/lib/Coral.Services/TranscoderService.cs`). Nothing here changes. These facts
  are what the player relies on, or what the PR watches for:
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

- `codecs`, `qualityFor(track)` and `streamLink(track)`, moved from engine.ts. The prefetcher and playback build
  the query in this one place. It returns the whole StreamDto (link, codec, container), so the engine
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

### `prefetch.ts` (new): ask for the next 2 stream links early

- It subscribes to `queueAtom`, `indexAtom`, `interludeAtom`, `repeatAtom`, `shuffleAtom` and `streamQualityAtom`.
  `upNext(…, 2)` gives the next 2 entries that will really play, so shuffle, repeat all and queue edits are followed.
  When the pair of (track, quality) changes, it asks for the stream links of the tracks that are new in the pair.
  It counts by track and not by queue entry: the same track queued twice shares one job on the server.
- **The playing track goes first.** It sends nothing for a newly loaded track until that track's own stream request
  has returned and the element has fired `playing`. When the track was loaded paused (Play on take over paused), it
  waits only for the stream request. A new `load()` resets this, and it drops the pending early requests of the old
  pair. The "ready" mark belongs to one entry: a jump or a track change sets the queue's atoms before `load()` runs,
  so nothing goes out until the new current entry is ready. These requests use playback priority on the server, like any stream request, so this order is what keeps
  them behind the track someone is waiting for.
- **The same request as playback**: it calls the same `streamLink(track)` as playback, so `delivery`, `codecs` and
  `quality` are the same. The server finds the same `JobKey`, so playback later reuses that job and starts no second
  one. Each request returns once its playlist exists, and the answer is not used.
- It keeps no links. When a track is about to load (the engine's `load`, or the gapless pipeline starting the next
  track), the player asks for its link again. That returns the prepared job, or a new one if the files were
  cleaned up or the job was cancelled (for example by the 60 s abandoned-stream sweep).
- **A link that stopped working** (server restart, a cancelled job): a 404 on the playlist or a segment makes the
  player ask for the link again and carry on.
  - Gapless path: from the same segment number in the new job's playlist. The pipeline waits for the playlist to
    reach that segment. A remux of the same file gives the same segments.
  - hls.js and native HLS: `load(playing, position)`.
  - After 3 failed new links in a row, the track goes to the "can't play, skipping" path, as today. A new link that
    works resets the count: on the gapless path when a segment appends, on hls.js and native HLS on `playing`. A 404 on
    a track's init segment gets a new link too.
- It runs only while this tab is the player (`isLocalPlayer`) and the queue is local. Failures are logged with
  `console.info` and ignored.
- If a test shows a real problem with the server's priority or the 60 s sweep (a prepared job that delays a playing
  track, or one cancelled before it plays), the PR describes it. Nothing is built for it in this task.

### `playlist.ts` (new, pure)

- A small parser for the server's media playlists: the `EXT-X-MAP` URI, segments (URI, `EXTINF` duration, start
  time from the sum of the earlier durations) and `EXT-X-ENDLIST`. URIs are resolved against the playlist URL.
- `segmentAt(playlist, seconds)` is used only to choose which segment to fetch for a seek. Where the audio goes comes
  from the fMP4's own timestamps (`tfdt`) plus the track's `timestampOffset`, never from these sums.

### `sourceQueue.ts` (new): every SourceBuffer change goes through one queue (fix 1)

- One FIFO of operations: `append(data, offset)`, `remove(start, end)`, `changeType(mime)`, and the MediaSource's
  `duration` and `endOfStream()`, which also must not run while the buffer updates. Each runs only when the buffer is
  not `updating` and waits for its `updateend`. Each returns a promise.
- An append also carries a check that runs when the append runs: a track dropped from the run (a queue edit) after
  its append was queued is skipped. Without it, that append landed after the removal of the dropped track's audio
  and overwrote the end of the new next track (found by the queue-edit test: 722 samples short in 2 of 4 runs).
- Each `append` sets `timestampOffset` to its own track's offset just before `appendBuffer`, inside the queue. Two
  tracks' appends can never use each other's offset.
- Nothing calls `remove`, `appendBuffer`, `timestampOffset` or `changeType` on the SourceBuffer outside this module.
- `abort` support for a reset: it drops the operations that have not started, and rejects their promises.

### `gapless.ts` (new): the pipeline for a run of lossless tracks

State: a list of loaded entries `{ item, stream, playlist, offset, end, complete, nextSegment }`, starting with the
current one. It is owned by this module and changed only from its own loop: one async loader, woken by events
(`timeupdate`, `seeking`, `playing`, `pause`, playlist refresh, `setNext`), so two loads never run at once.
`timeupdate` must wake it: as the playhead moves, the budget frees up and played audio can go.

- **Start**: `start(item, stream, at)` makes a new MediaSource on the engine's element (as `detach()` does today
  for hls.js), adds a SourceBuffer for the stream's codec and appends the init segment. It then appends from the
  segment that holds `at`. The first track's offset is 0.
- **Loading the current track**: it fetches segments in order from the first one not yet buffered at or after the
  playhead. While the playlist has no `ENDLIST`, it fetches the playlist again every 1 s while it needs
  more segments. A track is **complete** when its playlist has ended and its last segment is appended (fix 2).
- **The next track** (fixes 2 and 4): as soon as the current track is complete and has started to play (so the
  playing track's request goes first, as in `prefetch.ts`), it asks for the next entry's link
  again (`upNext(…, 1)`) and loads its playlist. It changes type if the mime differs, and sets the next track's
  `offset` to the end of the buffered range that holds the current track's last appended audio. That is the real
  end of what was appended, never the sum of `EXTINF`s. Then it appends the next track's init segment and segments
  at that offset. When that track is complete, the same happens for the one after it, within the budget below.
- **Budget for the quota** (fix 4): it stops loading ahead when the buffered audio ahead of the playhead passes
  about 8 MB of appended bytes or 120 s, whichever comes first, but it always keeps at least 10 s ahead. Below that,
  Chromium can run dry: in a test with about 1 s ahead it stopped at the end of the buffer and did not start
  again after one more segment. Before each append it removes audio more than 10 s
  behind the playhead, through the queue. 8 MB stays under Chromium's audio SourceBuffer limit: measured in the box's
  Chromium 160, appends failed with `QuotaExceededError` after 11.77 MiB of FLAC. That limit is about 110 s of
  CD-quality stereo FLAC, but only about 25 s of 24-bit/96 kHz, so the byte limit is the one that matters.
- **Removing played audio** takes whole segments only, up to 1 ms before the first segment that stays. A segment
  that was partly removed would still count as loaded, and a seek back into it (Previous) would wait for ever.
- **A failed append is never skipped** (fix 3): on `QuotaExceededError` it removes the played audio (`0` to
  `currentTime − 2`) and appends the same segment again. If there is nothing behind the playhead to remove, it waits
  for the next `timeupdate` and tries again. Failed fetches (a dropped connection or a server error) are tried again
  with backoff (500 ms, doubling, up to 3 tries in a row). Then the current track goes to the "can't play, skipping"
  path. Any other append error, or a MediaSource `error`, goes to that path too.
- **A later track that fails** (its fetches, its new links or its appends) never marks the playing track: it is
  dropped from the run and won't join again. The run ends after the playing track, and the failing track loads on its
  own when it plays (where the normal paths handle it).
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
  `endOfStream()`. It decides from the MediaSource's own `readyState`, every time: in Chromium a removal of played
  audio (or an append) after `endOfStream()` opens the stream again (checked in a test), and then it must end again. The element fires `ended`, and the engine's existing `ended` handler runs `next(true)`: stop,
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
  It waits a microtask, so it sees a finished edit: `removeFromQueue`, `moveInQueue` and `insertInQueue` set the
  queue and then the index, and in between the next track looks different. It is skipped when the run's current
  track is no longer the queue's current entry (a new load is on its way).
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
- `src/clients/Coral.Web/e2e/gapless-real.spec.ts` (new; runs only with `CORAL_E2E=coral`): the real album check

## How I will test it

### Fixtures (`make-gapless.sh`, ffmpeg)

- One recording: pink noise from `anoisesrc` with a fixed seed, low-passed at 6 kHz, 16-bit, 44.1 kHz. Mono and
  short: the committed files (segments and the reference `.flac` files) are 1.3 MB. A wrong offset of even one sample shows in noise. A steady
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
9. **Play on: taking over part-way in** (1.5 s into t1, playing): the rest of t1 and all of t2 match exactly.
10. **A small budget** (`limits` in gapless.ts set to 40 KB and 2 s ahead, 1 s behind): it loads as it plays,
    removes played audio, ends after removals, and matches exactly.
11. **Fetch failures**: one server error on a segment is tried again and the output is exact; 4 in a row on the
    current track mean it can't play. A next track whose segment fails 4 times leaves the playing track alone (no
    "can't play"); it plays on its own afterwards.
12. **A seek back into removed audio** (played audio removed 1.5 s behind, so part-way through a segment; then a
    seek to the track's start): the whole track plays again, then the next one, sample for sample.
13. **Queue edits before the playing track** (remove, insert and a move across it): the appended next track stays
    (no drop, no new link), and the join is exact.
14. **New links that work don't add up**: 4 separate 404s on one track (a segment, the init segment and two more
    segments), each fixed by a new link: no "can't play", and the output is exact.

### `prefetch.spec.ts` (mocked API)

- **Order**: no early request for the next tracks goes out before the current track's own stream request has
  returned and the element has fired `playing`. The mock holds the current track's stream request with the
  `MockServer` gate and checks that no other stream request arrived meanwhile.
- **After a track change** (Next): the new next track waits until the new current track's request has returned.
- **The next 2 when playback starts**: exactly the next 2 tracks' links are asked for, with the same `delivery`,
  `codecs` and `quality` as their playback requests later. That covers a FLAC album, an MP3 track (`hls:ts`) and an
  AAC quality setting.
- **After shuffle on, Play next, a removal and a move**: the new next 2 are asked for. Tracks still in the pair are
  not asked for again. Repeat all at the end of the queue asks for the first tracks.
- **Before a prepared track plays**, its link is asked for again.
- **A link that stopped working**: the mock answers 404 once for a segment (gapless path) and for a playlist (hls.js
  path). The player asks for a new link and plays on.

### Existing tests

- `bun run e2e` (all specs, mocked), `bun run test`, `bunx eslint .`. The existing specs play the AAC fixture,
  so they use the hls.js path. Play on, media session and playing specs must still pass.
- The unit tests for `upNext` (interlude, repeat one/all, end of queue) and the playlist parser (growing, ended,
  relative URIs).

### Real album on the coral service

- `e2e/gapless-real.spec.ts`, run with `CORAL_E2E=coral`: it plays 3 FLAC tracks of the first album that has them at
  44.1 kHz. It seeks each to 4 s before its end and checks that both transitions happen in the same MediaSource.
- It captures the output and compares the samples around each join with the tracks' original files
  (`/api/stream/tracks/{id}/file?quality=original`, decoded in the browser). The PR reports the numbers.
- It also checks that each upcoming track's early request and its request when it joined the run name the same
  server job (the job id in the link), so playing a prepared track starts no second remux.
- `.kiruna/scratch-api.sh` needs the coral-lib test data, which this box doesn't have. The job ids above replace the
  server-log check.

### Browsers

Only Playwright's headless Chromium 160 is in the box, and no other browser may be installed. The PR says so. Edge,
Firefox and Safari need a manual check. Firefox and Safari desktop have MediaSource with FLAC, so they take the same
path.

## Open questions

1. **Autoplay (∞) at the end of the queue** keeps a gap: the recommendations join the queue only when it runs out,
   as today. Adding them as soon as the last track is fully loaded would make it gapless, but "Up next" would show
   them earlier. I left it out; say if you want it.
2. **ManagedMediaSource on iPhone**: left for its own task (see above).
3. **The sample-rate or bit-depth change** (44.1 kHz/16-bit → 48 kHz/24-bit → 44.1 kHz/16-bit) plays on, and it was
   gapless in Chromium 160: the 48 kHz track spans 101,079 samples at 44.1 kHz against 101,078.1 expected (0.02 ms),
   with no silence at either join.
