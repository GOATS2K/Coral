# 506: Web tests for scrolling, keyboard and dragging also run in Firefox

## In the app now

I used Coral.Web in Firefox 162 (Playwright's build) with the test library: scrolled Tracks with the keys after a click
on a row, tabbed on, played a track, dragged the seek bar, the volume and the sidebar, opened quick search with Ctrl+K,
signed out and in. All of it worked. The #471 fault is gone.

Then I ran every web test in Firefox, not only the six that run there today (221 tests):

| Run | Failed | Why |
|---|---|---|
| The box as it is | 28 | 26 need sound, 2 are drags |
| The 5 failing files again, with a silent sound device | 16 | 13 gapless, 1 prefetch, 2 drags |
| gapless and prefetch again, with the recorder fixed (in a copy) | 1 | the test reads the address too early |

**No failure is a fault in the app.** What was wrong:

1. **No sound device.** Chromium falls back to a silent one. Firefox runs a 2 s clip straight to its end, and an
   `AudioContext` never starts. A PulseAudio null sink fixes it: audio then plays at the right speed.
2. **The recorder in `e2e/capture.ts`** waits for silence after the end. Chromium sends silent samples; Firefox sends
   none, so the test waits for ever. The worklet must send zeros when it gets no input. With that, Firefox plays the
   joins between tracks of the same format with every sample right (max diff 0).
3. **"repeat one and repeat all"** reads `audio.src` once, before it is set (`""`). It must wait for it.
4. **Two volume drags** (`volume.spec.ts`, `playOn.spec.ts`) expect exactly 30% and 0.8. The slider is 96 px wide and
   Firefox gives whole pixels, so it lands on 29% and 0.79. The tests must allow one pixel.

5. **"a seek back into audio that was removed"** passed at first and then failed in some runs (found while building).
   It waited for the shown position to pass 2 s in a 2.27 s track, but that moves about 4 times a second and can miss
   it. It now reads the audio element's own time. It also compares from the track's second start, because Firefox plays
   what it has decoded until the seek lands, which can reach into the next track. The player itself never stopped.

**One real difference, listed and not fixed here:** when the next track has another sample rate (44.1 to 48 kHz),
Firefox plays about 187 ms of silence before it. Chromium plays none (0.02 ms). I measured it once in each browser,
with the 3 s test files, and did not look for the cause. The test allows it.

## What changes

### 1. The tag

One way to mark a test: `{ tag: '@firefox' }` on the test, or on its `describe`. The Firefox project gets
`grep: /@firefox/` in place of `testMatch: 'search-keys.spec.ts'`. It keeps the desktop size. The phone and desktop
projects still run every test.

The tagged tests (39, chosen for where browsers differ):

| Area | Tests |
|---|---|
| Scrolling, row windows | search-pages: on to the last match (3), Back keeps the place. tracks: more rows as it scrolls |
| Keyboard, focus | search-keys (6, as today). quick-search: open and close, focus back to the field and to a card, Tab stays inside |
| Dragging | resizable-bars: both edges, arrow keys, saves once, sidebar beside Up next, closed during a drag. volume. playOn: the two volume drags |
| Audio | app: playing starts. gapless: three tracks, seek near the end, another sample rate, lossy between lossless, seek back. plays: start and pause, seeks |
| Sign-in | card after Sign out, fields and card take turns, typing keeps the fields, filled in by the browser (3), Enter held down |

"repeat one and repeat all" is fixed too, but stays out of the set to keep the time down.

### 2. The silent sound device

- `e2e/silent-sound.ts`, Playwright's `globalSetup`: on Linux in CI or a kiruna box, when the Firefox project is there
  and `pulseaudio` is installed, it starts PulseAudio with a null sink on its own socket in a temporary folder, sets
  `PULSE_SERVER`, and stops it at the end. It never touches a developer's own sound.
- In CI a missing `pulseaudio` stops the run with a clear message, so audio tests can't fail with a riddle.
- In a box with no `pulseaudio` (the image before this change), it prints one line that says what is missing.

### 3. The agent image

- `Dockerfile.agent`: `playwright install --with-deps --only-shell chromium firefox`, and `pulseaudio` from apt.
  `PLAYWRIGHT_VERSION` already sets the version, so Firefox follows the repo.
- `check-playwright.ts`: the test runner and the CLI must use the same Firefox build, as for Chromium (today both have
  1586), and the Dockerfile must install both browsers.
- `smoke-playwright.mjs`: the same checks in Firefox (AAC and FLAC, audio plays with no click), plus that a clip does
  not run ahead of the clock. This runs on amd64 and arm64.
- `playwright-cli open --browser=firefox` already works with the image's CLI config, so QA needs nothing more.

**Size (amd64):** the image is 822 MB packed today.

| Part | On disk | Packed |
|---|---|---|
| Firefox | 322 MB | 121 MB |
| GTK 3 and what it needs | 51 MB | 12 MB |
| PulseAudio and what it needs | 48 MB | 10 MB |
| **Together** | **about 420 MB** | **about 143 MB (17% more)** |

These are the sizes of the downloads. The `agent-image` workflow prints the real numbers for amd64 and arm64 on the
pull request, and I will put them there.

### 4. CI (`web-e2e.yml`)

- It already installs Firefox. New: `pulseaudio` from apt, and `.kiruna/**` paths stay as they are.
- **Time:** the test step takes 353 to 456 s today (last 6 runs), and the slowest whole job was 614 s. The 39 tests
  take 98 s here with 2 workers, the count CI should use on a 4-core runner. About 19 s of that is the six tests that
  run in Firefox already, so the step gets about **80 s longer**, plus an apt install I guess at 10 to 20 s.
- The limit is two minutes. If the pull request's run goes over, I drop tags, the slow audio tests first.
- The runners are free for a public repository, so it costs time only. The job's 15-minute limit stays.

### 5. Docs

- `CLAUDE.md`, "Browser tests": the line about `search-keys.spec.ts` becomes one line: tag a test `@firefox` when it
  is about scrolling, focus, dragging, audio or sign-in; run them with `bun run e2e --project=firefox`; QA of a web
  change also opens the page with `playwright-cli open --browser=firefox`.
- `.kiruna/README.md`: the image also has Firefox and PulseAudio.
- Notes 544 and 552 are in kiruna and I can't see or remove them from the box. The `CLAUDE.md` line replaces them. They
  can go once the new image is out.

## Files

- `src/clients/Coral.Web/playwright.config.ts`
- `src/clients/Coral.Web/e2e/silent-sound.ts` (new), `e2e/capture.ts`
- Tags: `app`, `gapless`, `playOn`, `plays`, `quick-search`, `resizable-bars`, `search-keys`, `search-pages`,
  `sign-in`, `tracks`, `volume` (`.spec.ts`). Fixes in `gapless`, `playOn` and `volume`
- `.kiruna/Dockerfile.agent`, `.kiruna/check-playwright.ts`, `.kiruna/smoke-playwright.mjs`, `.kiruna/README.md`
- `.github/workflows/web-e2e.yml` (sensitive), and the comment in `agent-image.yml`
- `CLAUDE.md`

No app code changes, and no copy changes.

## How I will test it

- The Firefox set three times in a row in the box with 2 workers: no failure, and the time.
- The whole suite on the phone and desktop projects, so the recorder and the wider limits still hold in Chromium. The
  limits stay tight enough to fail when the volume is off by more than a pixel.
- Proof that the set catches the #471 fault: take the focused row out of the page again, and see `search-keys` fail in
  Firefox. (It fails in Chromium too: the test also checks that the row stays.)
- `check-playwright.ts` passes, and fails after changing one version or taking Firefox out of the Dockerfile.
- `smoke-playwright.mjs` in the box, with and without the sound device. `actionlint` and `eslint`.
- The image can't be built in the box (no Docker). The pull request's `agent-image` run builds and smoke-tests it.

## Open questions

None that stop the work. What I assumed:

- PulseAudio in the image is fine (10 MB packed). Without it, tests that play audio can't run in Firefox.
- The new image reaches the boxes only after the merge to main. Until then a box runs the tests as today.
- The 187 ms of silence is a task of its own, if the user wants it.
