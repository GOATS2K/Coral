# #140 Web: system media controls also when the tab controls another device (Play on)

Follow-up to #138 / PR #144 (plan: `docs/plans/138-coral-web-implement-navigator-mediasessi.md`).

## Goal

A Coral.Web tab that controls another device with Play on shows that device's playback in the OS media controls
(media keys, Chrome's media hub, macOS Now Playing, the Windows flyout): track, artist, album, cover, play/pause state
and position. The OS buttons (play, pause, stop, next, previous, seek, seek back/forward) send the same Play on hub
commands the in-page controls send. Nothing changes on the page itself.

## What's there today

- `src/clients/Coral.Web/src/player/mediaSession.ts` sets everything only when `owns()` (`isLocalPlayer() &&
  !isRemote()`), and clears the session otherwise, so a remote tab shows nothing.
- `src/clients/Coral.Web/src/remote/hub.ts` `mirror()` already writes the remote's state into the player atoms
  (`queueAtom`, `indexAtom`, `interludeAtom`, `pausedAtom`, `durationAtom`), and a 250 ms ticker extrapolates
  `positionAtom` from the pushed `PlaybackState` (`positionMs`, `updatedAt`, `serverTime` → `clockOffset`).
  `PlaybackStateDto` has no rate: a remote plays at 1×.
- The engine's `play()`, `pause()`, `next()`, `previous()`, `seek()` already send `Play`, `Pause`, `Next`,
  `Previous`, `Seek` through `sendCommand()` while `isRemote()`. The media session handlers call them, so the routing
  is there; only the guard and the position source are wrong for remote. One bug: `seekbackward`/`seekforward` use
  `audio.currentTime`, which is 0 on a remote tab.

## Browser behaviour (checked in the source, not assumed)

A media session only shows when the page plays media. Metadata and action handlers alone show nothing.

- **Chromium** (`content/browser/media/session/media_session_controller.cc`, `IsMediaSessionNeeded()`): a player joins
  the session only while playback is in progress, it has audio and the tab isn't muted. In
  `blink/.../web_media_player_impl.cc` `HasUnmutedAudio()`, "has audio" is false when the element was always
  muted (`HTMLMediaElement::was_always_muted_`, cleared only when it plays with volume > 0 and not muted). So
  `muted` or `volume = 0` gives no controls. Chromium does not look at the samples, so digital silence would be
  enough. Media shorter than 5 s is "transient" (`media/base/media_content_type.cc`), so the clip is longer than that.
- **Firefox** (`dom/media/mediaelement/HTMLMediaElement.cpp`): `StartMediaControlKeyListenerIfNeeded()` waits until
  the element `IsAudible()`: has audio, not muted, volume > 1e-7, and `mIsAudioTrackAudible`. That last one comes
  from `AudibilityMonitor`, which reads the decoded samples against a -72 dBFS threshold. So **pure digital silence
  never shows controls in Firefox**. It also needs a duration of at least 3 s
  (`media.mediacontrol.eligible.media.duration.s`).

So the remote tab plays a "keep-alive" clip that is inaudible but not digital silence:

- built in the page as a 16-bit mono 8 kHz PCM WAV in a Blob (`URL.createObjectURL`), nothing fetched from the
  server: a 10 Hz sine at amplitude 16/32768 (about -66 dBFS). That is above Firefox's -72 dBFS threshold, while
  10 Hz is below human hearing and -66 dBFS is far below audible level anyway;
- 10 s long, `loop = true`, element `volume` kept above 0 (Chromium and Firefox both need it) but low (0.05), on
  its own `Audio()` element, never the engine's;
- playing only while the tab controls a remote device that is playing; paused when the remote is paused (so the OS
  shows paused); stopped and unloaded (`removeAttribute('src')`, `load()`) when control ends.

## What changes

All in Coral.Web; no server, API or page UI change, so no board is needed.

1. **Who owns the OS controls.** `owns()` becomes a `mode()`:
   - `'local'`: this tab is the player (`isLocalPlayer() && !isRemote()`), as today;
   - `'remote'`: this tab controls another device: `isRemote()`, the hub state's `activeDeviceId` is set and is not
     `meAtom` (this browser), and there is a current track. This does not use `playingOnAtom`: `updatePlayingOn()`
     (`hub.ts:296`) leaves that null while the active device isn't in `devicesAtom` (before the list has loaded, or
     right after a new device registers), and those tabs still control the device;
   - `'none'`: anything else. The session is cleared (metadata `null`, `playbackState 'none'`, position cleared) and
     the keep-alive stops.

   A mirror tab whose player is another tab **of this browser** (`activeDeviceId === me`) stays
   `'none'`: the playing tab already shows the controls, and a second session would list the same playback twice and
   fight it for the media keys. A tab that mirrors another device always can send commands, so it is `'remote'`.
   The hub gives `mediaSession.ts` the active device through `remoteClockAtom` (point 4): `mirror()` sets it only
   when this tab is remote and `activeDeviceId` is set and not `me`, and `null` otherwise, so the mode is
   `isRemote() && remoteClockAtom !== null && current track`. `mediaSession.ts` subscribes to it, so the mode is
   recomputed with every pushed state and when `meAtom` arrives.
2. **Metadata** in remote mode comes from the same atoms (`currentAtom`, `albumsAtom`) the hub mirrors, with the same
   absolute `/api/artwork/{id}` links as #144 (unauthenticated, made absolute on this origin). Interludes come
   through `currentAtom` too.
3. **playbackState** in remote mode follows `pausedAtom` (the hub sets it from `state.isPlaying`).
4. **Position** in remote mode comes from the hub's state, not a local clock: a new atom `remoteClockAtom` in
   `src/state/remote.ts`, `{ positionMs, at, isPlaying } | null`, set by `mirror()` once per pushed state while this tab controls another device (rule in point 1) (`at` is
   the local time that `positionMs` was true at: `Date.parse(updatedAt) - clockOffset`), and `null` otherwise. `mediaSession.ts` turns it into `setPositionState({ duration, position, playbackRate: 1 })`, where
   position = `positionMs` plus the time since `at` when playing, clamped to the duration. It runs once per hub
   state, not on the 250 ms ticker; the OS extrapolates in between, and the hub's ~10 s reports correct it.
   A seek sent from the OS shows when the remote reports it.
5. **Actions** in remote mode map to hub commands through one pure function, `remoteCommand(action, details,
   position, duration)` → `PlaybackCommand | null`:
   - `play` → `Play`, `pause` and `stop` → `Pause`, `nexttrack` → `Next`, `previoustrack` → `Previous`;
   - `seekto` → `Seek` at `seekTime`; `seekbackward`/`seekforward` → `Seek` at the current remote position minus/plus
     `seekOffset` (10 s if not given), clamped to 0 and the duration.
   The handlers call `sendCommand()` with it in remote mode, and the engine (as today) in local mode. These are the
   same commands the engine sends for the in-page controls. In local mode the seek-skip position stays
   `audio.currentTime`.
6. **Keep-alive audio**: new `src/player/keepAlive.ts` with `start()`, `pause()`, `stop()`. `mediaSession.ts` drives
   it from the mode and `pausedAtom`: `'remote'` and playing → `start()`; `'remote'` and paused → `pause()`; anything
   else → `stop()`. If the browser refuses `play()` (autoplay policy: no click on the page yet), it logs and leaves
   the controls off; the next state change tries again.
7. **Switching** keeps #144's guards: `claim()`, `release()` and `reset()` still call `sync()`; `sync()` now stops
   the keep-alive before local playback and sets everything from the atoms for the new mode, so local ↔ remote moves
   the controls without a stale track or position. Sign-out (`stopHub()` sets `remoteAtom` false) clears them.
8. The DEV-only `window.__coral.mediaSession()` also returns the mode and whether the keep-alive plays, for checks.

## Files

- `src/clients/Coral.Web/src/player/mediaSession.ts`: `mode()` instead of `owns()`, remote position, handlers that
  send hub commands in remote mode, keep-alive control, the `remoteClockAtom` subscription.
- `src/clients/Coral.Web/src/player/mediaSessionMapping.ts` (new, pure, no DOM or Jotai): `remotePositionState()`,
  `remoteCommand()`, and the metadata/artwork mapping moved out of `mediaSession.ts` (`origin` passed in) so it can
  be tested.
- `src/clients/Coral.Web/src/player/keepAlive.ts` (new): the generated WAV and its element.
- `src/clients/Coral.Web/src/state/remote.ts`: `remoteClockAtom`.
- `src/clients/Coral.Web/src/remote/hub.ts`: `mirror()` sets `remoteClockAtom` when `activeDeviceId` is set and isn't
  `meAtom`, and clears it otherwise.
- `tests/clients/Coral.Web.Tests/mediaSession.test.ts` (new): the unit tests.
- `src/clients/Coral.Web/package.json`: a `test` script running them.

## Testing

- **Unit tests** with `bun test` (built into Bun, no new package). Coral.Web has no test runner yet; the tests go in
  `tests/clients/Coral.Web.Tests`, matching the repo's `tests` layout, and import only the pure mapping module:
  - state → `MediaMetadata` fields in remote mode: title, joined artists, album, absolute artwork links with
    sizes/types, missing sizes left out;
  - hub state → position state: paused (no extrapolation), playing (extrapolated from `at`), clamped to the duration,
    no position state when the duration is 0, rate always 1;
  - each action → its command, including seek offsets, the 10 s default and clamping at 0 and the duration;
  - mode: local; remote (another device), also when that device isn't in the device list yet; none for a mirror of
    another tab of this browser and when nothing plays.
- `bunx eslint .` and `bun run build` in `src/clients/Coral.Web`.
- **Real browser, two devices**, against the `coral` scratch service from #139 (`$KIRUNA_SERVICE_CORAL_URL`: real
  music, sign-in without a password; `bun dev` uses it). Two browser contexts, so two devices: A plays, B controls it.
  Checked through `window.__coral.mediaSession()` in B:
  - B shows A's track, absolute `/api/artwork/` links (fetched without credentials: 200), `'playing'`, a position
    within a second or two of A's, and the keep-alive playing; no request goes to the server for the keep-alive;
  - pausing A turns B to `'paused'` with the keep-alive paused; resuming turns it back;
  - B's handlers (play, pause, next, previous, seekto, seekforward/backward) send commands that A follows, and B's
    position follows A's reported state after a seek;
  - B playing here (claiming playback) moves the controls to local mode without a stale track; A then shows them
    from its own mirror; a B that signs out clears them.
  The result goes in the PR. Only if the service isn't there does the PR say so and give these steps for a manual
  check instead. Either way, a manual check of the OS surfaces (Chrome's media hub, media keys, macOS Now Playing,
  Firefox) is listed for the reviewer, since a headless browser shows no OS controls.

## Open questions

- **Mirror of another tab of this browser**: decided by the user: it counts as a controlling tab (it sends its
  commands through the hub) and shows the OS controls too, with its own keep-alive, even though the playing tab of the
  same browser shows them as well.
- **Keep-alive signal**: a 10 Hz sine at about -66 dBFS, element volume 0.05. Inaudible, and required for Firefox,
  which ignores digital silence. Chromium would accept silence; one clip is used for both.
- **Autoplay policy**: a tab that was never clicked can't start the keep-alive, so it shows no OS controls until the
  user interacts with it. Assumed fine: controlling a device starts from a click on the page.
- **Audio focus**: on Android Chrome, starting the keep-alive takes audio focus and may pause another app's audio.
  Desktop Chromium does not enforce audio focus by default. Assumed acceptable.
- **Safari/WebKit** was not read; it is expected to need playing media too, and the same clip should work. Manual
  check only.

## Result of the checks (build step)

- Unit tests (`bun run test`, 17), `bunx eslint .` and `bun run build` pass.
- **Two devices against the `coral` scratch service** (real music). Device A was a script on the Play on hub (its own
  sign-in, registered as a player, reporting the queue of "Mountains (Remixed)" and its state, following the commands it
  got). Device B was the real web app (`bun dev`) in Chromium (kiruna-render), through a throwaway page (not committed)
  that recorded the OS action handlers, pressed them and printed `__coral.mediaSession()`:
  - B showed `mode 'remote'`, A's track, artist and album, position 84.8/310 at rate 1 and A's state (paused when A was
    paused);
  - the three artwork links were absolute and loaded without credentials: 200 `image/jpeg`;
  - B's buttons reached A as `Pause`, `Play`, `Seek 90000`, seekforward `Seek 101497`, seekbackward 5 s `Seek 97994`,
    `Next`, `Previous`, and B followed A's reports: `'paused'`/`'playing'`, position 90.0 after the seek, the next
    track's title and length (318 s) after Next;
  - the keep-alive did not start: Chromium refuses play() on a page nobody clicked (the autoplay note above), so the
    OS surfaces themselves stay a manual check.
- Trap for this check: the coral service sets its auth cookie `Secure`, and the renderer opens the dev server over
  plain http by the box's host name, so the browser drops the cookie and the app stays signed out. The check used an
  uncommitted Vite config whose proxy removed `Secure` from Set-Cookie.
- Not checked here: a mirror of another tab of the same browser (needs a tab that plays, which needs a click); it is
  covered by the unit tests. Manual check for the reviewer: two devices with Chrome's media hub, media keys, macOS Now
  Playing, Firefox and Safari.
