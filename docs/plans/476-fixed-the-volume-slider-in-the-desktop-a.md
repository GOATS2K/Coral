# 476: Fixed the volume slider in the desktop app, which only changed the sound when you let go

## In the app now

The box has no libmpv and no sound device, so I drove the real player bar in a headless view test
(`ViewShell.Create()` with the fake engine, mouse down on the volume slider at 90%, drag to 50% and 20%, let go,
then the mouse wheel):

| Step | `Player.Volume` | Sent to mpv |
|---|---|---|
| Start | 100 | 100 |
| Press at 90% | 100 | nothing |
| Drag to 50% | 100 | nothing |
| Drag to 20% | 100 | nothing |
| Let go | 20 | 20 |
| Wheel up over the slider | 20 | nothing |

So the fill moves during the drag and the sound changes only on release, as the tester said. The wheel does nothing.

Coral.Web has the same cause: `Slider.tsx` calls `onChange` only in `onPointerUp`. On top of that, `engine.setVolume`
in Play on mode sends `SetVolume` 150 ms after the last change (a debounce), so a slow drag sends nothing until it stops.

Where the volume can be changed:
- Desktop: only the player bar slider (and the mute button, and ⌘↑/⌘↓ on macOS). The mini player and the Now playing
  panel have no volume control. No new UI, so they stay that way.
- Web: the player bar slider and the device row slider in the Play on menu.

## Goal

- The sound follows the slider while you drag, in Desktop and in Coral.Web (player bar, and the Play on device's
  volume), on this computer and on the Play on device. The user asked for the web fix in this task too.
- Play on sends at most one `SetVolume` every 150 ms during a drag, and always the last value.
- The volume is saved once the slider rests (as now).
- The mouse wheel over the volume slider changes the volume.
- Seeking does not change: the position bars still seek only on release.

## What changes

### 1. Desktop `Bar` follows the drag when asked (`Views/Controls/Bar.cs`)

- New styled property `FollowsDrag` (bool, default false). When true, `Follow` writes `Value` on every press and move,
  so the two-way binding reaches `Player.Volume` at once. Release still sets the value and raises `Committed`.
- When false (the position bars in `PlayerBar.axaml` and `MiniPlayerWindow.axaml`), nothing changes: `Value` is set only
  on release.
- `OnPointerWheelChanged` on a `FollowsDrag` bar: `Value += 0.05 * e.Delta.Y` (one notch is 5%, the same step as the
  arrow keys; a trackpad's small deltas give small steps), clamped to 0...1, `e.Handled = true`. Position bars ignore
  the wheel.
- `PlayerBar.axaml`: `FollowsDrag="True"` on `VolumeSlider`.

### 2. Desktop Play on sends at most one command per 150 ms (`Playback/Player.cs`)

`OnVolumeChanged` now sends every change. With a live slider that is one command per pixel. In its Play on branch:
- If the last `SetVolume` went out 150 ms ago or more, send now.
- Otherwise start one wait (if none is running) until 150 ms after the last send, then send the current `Volume`.
- The hold (`HoldVolume`, 1 s after the last change) stays as it is.
- All on the UI thread with a version number and `_time` (the `TimeProvider`), as `HoldVolume` does. No locks.
- Ending remote mode (`EndVolumeHold` callers) drops a pending send.

Playing here: every change goes to mpv (`ApplyVolume`), which only sets a property. `VolumeSet` → `ShellViewModel.SaveVolume`
already saves 400 ms after the last change, so the save still happens once the slider rests.

### 3. Web follows the drag too (`src/clients/Coral.Web`)

- `src/ui/Slider.tsx`: new prop `live`. With it, pointer down and move call `onChange` as well as drawing. Seek sliders
  don't pass it.
- `src/ui/Player.tsx` (player bar) and `src/ui/PlayOn.tsx` (device row): `live` on the volume sliders.
- `src/player/engine.ts` `setVolume` in Play on mode: the debounce becomes the same throttle as Desktop (send at once if
  150 ms have passed, else one send of the latest value at the 150 ms mark). The 1 s hold stays.
- Playing in the browser: `audio.volume` follows each move. `savedVolumeAtom` writes localStorage on each move. That is
  cheap, so I keep it.

### 4. mpv's `audio-buffer` (`Playback/MpvEngine.cs`), only if the measurement says so

What I found:
- History: `audio-buffer=1.0` came with the Electron client's mpv player (55aeaea4, under a comment "Configure for
  gapless playback"), then was copied to the iOS app and to Desktop (c38dadae) with "set up like the iOS app and the
  Electron client". No commit or doc says it fixed a measured problem.
- Gapless comes from `gapless-audio=yes` and `prefetch-playlist=yes`. Slow drives and networks are covered by
  `cache=yes` and `demuxer-max-bytes=64MiB`, which buffer the file before decoding. `audio-buffer` is decoded sound
  after the decoder.
- mpv v0.42.0's source (the tag `versions.sh` pins): soft volume is `ao_set_gain`, an atomic the audio output reads in
  `ao_post_process_data` when it takes samples out of its soft buffer (`audio/out/buffer.c` `read_buffer`,
  `audio/out/ao.c` `process_plane`). So the gain is applied after the soft buffer, and the 1.0 s should not delay
  volume. The manual's sentence looks older than this code. The device's own buffer still adds its delay.

Plan: measure first (see Testing). If 1.0 and 0.2 give the same delay, `audio-buffer` stays 1.0 and the plan records the
numbers. If 1.0 adds a delay you can hear (more than about 50 ms over 0.2), go to mpv's default 0.2 and run the gapless
checks below.

Result: the delay does not depend on `audio-buffer`, so it stays 1.0 and `MpvEngine.cs` does not change. Linux, Ubuntu
26.04's libmpv 0.41.0 (its `audio/out/buffer.c` and `ao.c` apply the gain as in 0.42.0), PulseAudio 17 null sink,
`ao=pulse`, a 1 kHz tone, 20 steps down (100 → 10) and 20 up per run, from the `SetVolume` call to the first 5 ms block
past half way in the sink's monitor (`parec --latency-msec=5`, so it includes the capture's own delay):

| `audio-buffer` | Down: median (min to max) | Up: median (min to max) |
|---|---|---|
| 0.2 | 96 ms (85 to 100) | 97 ms (85 to 105) |
| 1.0 | 92 ms (86 to 104) | 98 ms (82 to 106) |
| 3.0 | 96 ms (87 to 104) | 96 ms (84 to 104) |

About 95 ms each time, which is mpv's PulseAudio stream buffer (`pulse-buffer`, 100 ms by default) plus the capture.

## Files

- `src/clients/Coral.Desktop/Views/Controls/Bar.cs`
- `src/clients/Coral.Desktop/Views/PlayerBar.axaml`
- `src/clients/Coral.Desktop/Playback/Player.cs`
- `src/clients/Coral.Desktop/Playback/MpvEngine.cs` (only if the measurement says so)
- `src/clients/Coral.Web/src/ui/Slider.tsx`, `src/ui/Player.tsx`, `src/ui/PlayOn.tsx`, `src/player/engine.ts`
- Tests: `tests/clients/Coral.Desktop.Tests` (new `VolumeSliderTests.cs`, `RemoteControlTests.cs`),
  `src/clients/Coral.Web/e2e/playOn.spec.ts` and a volume test for the local slider

## Testing

Desktop, headless view tests (`ViewShell.Create()` with `FakeEngine`):
- Dragging the volume slider: `engine.Calls` gets a `volume` call at each move, and `Player.Volume` follows.
- The wheel over the volume slider moves it 5% a notch, up and down, and stops at 0 and 100.
- The position bar: a drag seeks once, on release (`FakeEngine` sees one `seek`). The wheel does not seek.
- Click and arrow keys still work on both.
- Saving: many moves, then a rest, write the preferences once (a `PreferencesStore` in a temp folder).

Desktop Play on (`RemoteControlTests`, `FakeTimeProvider`):
- 20 changes 10 ms apart send the first at once, then about one per 150 ms, and the last value always arrives.
- `AReportFromBeforeADragDoesNotMoveTheSliderBack` sets four values at once. It now expects the first and the last
  only.

Web (Playwright, `bun run e2e`, phone and desktop sizes):
- `playOn.spec.ts`: a slow drag on the player bar slider and on the device row slider sends `SetVolume` during the drag,
  no closer than 150 ms apart, and the last one is the release value.
- Local: during a drag `audio.volume` follows.
- The seek slider still seeks only on release.
- `bunx eslint .`

Volume delay (measured, Linux in this box):
- The box has no libmpv for arm64 and no sound server. I will fetch Ubuntu's arm64 `libmpv2` and `pulseaudio` packages
  from ports.ubuntu.com and unpack them in `/job/work` (no root needed), start PulseAudio with a null sink, and play a
  steady tone (made with ffmpeg) through `MpvEngine` with `CORAL_MPV_AO=pulse`.
- Record the sink's monitor with `parec`, call `SetVolume(10)` from 100, and time from the call to the level drop in
  the recording. 20 runs each with `audio-buffer` 1.0 and 0.2. Results go into this plan.
- Ubuntu's mpv is a different version than Coral's v0.42.0 build. I'll note its version next to the numbers.
- If the packages can't be made to run, I say so and the decision rests on the source reading above.

If `audio-buffer` changes: `PlayerTests` gapless tests, `CORAL_MPV_SMOKE=1` tests where libmpv runs, and a track change
in the recording above with no gap or click.

## Open questions

- Windows and macOS: I can't run them here, so their delay is not measured. Since the gain is applied in mpv's own code
  for every output, I expect the same result. Is that enough, or do you want to try it with `try-desktop` on Windows?
- The wheel step: 5% a notch, the same as the arrow keys. macOS ⌘↑/⌘↓ use 10%.
- Throttle interval: 150 ms, the web app's number. During a drag the other device changes in steps of up to 150 ms.
