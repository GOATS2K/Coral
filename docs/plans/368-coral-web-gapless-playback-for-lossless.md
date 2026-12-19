# 368: Coral.Web gapless playback for lossless albums

## Goal

Lossless tracks that follow each other in the queue play without a gap in Coral.Web. One audio element, one
MediaSource and one SourceBuffer carry the whole run of lossless tracks. The next track's fMP4 segments go right after
the current track's audio, so the browser plays one continuous stream. Everything `engine.ts` does today keeps working.
No visible UI changes and no copy changes. No server changes.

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

- `codecs`, `qualityFor(track)` and `streamLink(track)`, moved as they are. They return the whole StreamDto (link,
  codec, container), so the engine can choose the path.
- `wantsGapless(track)`: the first guess above.

### `upNext.ts` (new, pure, no Jotai or DOM imports)

`upNext(queue, index, interlude, repeat, count)` returns the entries that will play after the current one, in order.
It follows the same rules as `next(true)`:
- after an interlude: the queue at `index + 1`;
- repeat one: the current entry again;
- repeat all: wraps to the start;
- autoplay: nothing past the end. The recommendations join the queue only when it runs out, as today.

The prefetcher and the gapless pipeline both use it, so both agree on what "next" is.

### `prefetch.ts` (new): the next 2 stream links (the user's decision)

- Subscribes to `queueAtom`, `indexAtom`, `interludeAtom`, `repeatAtom` and `streamQualityAtom`. When
  `upNext(…, 2)` gives a different pair of (item key, quality) than last time, it asks for the stream links of the
  entries that are new in the pair. It calls the same `streamLink(track)` as playback, so the parameters (`delivery`,
  `codecs`, `quality`) are the same and the server starts or reuses the same job.
- It keeps no links. When a track is about to load (the engine's `load`, or the gapless pipeline starting the next
  track), it asks for the link again. That returns the existing job, or a new one if the files were cleaned up.
- It runs only while this tab is the player (`isLocalPlayer`) and the queue is local. Failures are logged with
  `console.info` and ignored.
- No server changes for priority or for `AbandonedStreamSeconds`. A job the server cancelled is started again by the
  next request. If a test shows a real problem there, the PR describes it.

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

### `prefetch.spec.ts` (the user's decision)

- At the start, the links of exactly the next 2 tracks are requested, with the same `delivery`, `codecs` and
  `quality` as the playback request.
- After shuffle on, Play next, a removal and a move, the new next 2 are requested. Tracks that are still in the pair
  are not requested again.
- When a track starts loading, its link is requested again.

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
4. **The prefetch and the server's 60 s abandoned-stream sweep**: a track prepared more than 60 s before it plays may
   have its remux cancelled. Asking for its link again at load time starts it again (your decision). The PR reports
   whether a test showed a real delay there.
