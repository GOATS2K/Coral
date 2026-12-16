# 306. Play on: the volume slider on a controlling device follows the playing device

## Goal
While a device controls another one, its volume slider (player bar and Play on menu) shows the playing device's
volume, moves when that volume changes on the playing device, and sets it. The slider never jumps back while the
user moves it, or just after. A controlling device's own saved volume does not change by mirroring. Mute on either
side shows on the other. Coral.Web and Coral.Desktop, in both roles. No visible change other than the behaviour.

## What I saw (the `coral` service, main's code)
Real clients: Coral.Web pages in Playwright (two browser contexts, so two devices, through `bun dev`), and
Coral.Desktop's `Player` + `RemoteControl` on a real `SignalRPlaybackHub` in a throwaway headless test with the fake
audio engine (not committed). The two sides stepped through a script together.

| Case | Result |
| --- | --- |
| Web controls web: player sets 30%, 0% (mute), 20% (paused) | Controller follows each one. |
| Web controls web: controller sets 90%, 70% (playing and paused) | Player follows; controller stays. |
| Web controls web: controller sets 90% while the player seeks / pauses | Controller slider 90 → 20 → 90 (an old report lands before the command). |
| Web controls desktop: desktop sets 30%, 10% (paused); controller mutes | Each one shows on the other side. |
| Web controls desktop: controller sets 80% while the desktop seeks | Controller slider 80 → 30 → 30 → 80. |
| Desktop controls web: web sets 40%, 0% (paused); desktop sets 90% | Each one shows on the other side. |
| Desktop controls web: desktop drags 10…60 while the web seeks | No jump seen (sampled every 100 ms). The desktop sends every step at once, so the window is small. It is still open in the code: `Mirror` copies every report. |
| Web controller's `coral.volume` after the session | The other device's volume (0 after muting the desktop). A reload starts this browser muted. |
| Desktop controller's saved volume while mirroring | Unchanged (`VolumeSet` never called). |

So the path works. Two bugs remain: the jump back (web for sure, desktop possible), and the web saving the mirrored
volume as its own. Mute is volume 0 in both apps, so it already shows on the other side.

Coral.iOS (read in the code, `NowPlayingView.swift`'s `VolumeSlider`): its Play on slider keeps the finger's value
while dragging and for 1 s after release, then shows the reported volume. Two gaps remain:
- VoiceOver's adjustable action calls `set(x)` with no hold, so a report from before the step can move it back.
- Each release starts its own 1 s `Task.sleep` that is never cancelled. A first drag's timer can clear `dragging`
  during a second quick drag, and the slider jumps to the old reported value under the finger.

## The rule (web, desktop and iOS)
- A change on this device's slider (drag, click, keys, mute button, VoiceOver step) holds the slider for **1 s after the last change**.
  Reports that arrive in that time do not move it. The commands go out as today (web: 150 ms after the last change;
  desktop: every step).
- When the hold ends, the slider shows the volume of the latest report.
- The player accepts: its report has the new value, so nothing moves.
- The player refuses or never answers (offline, a dropped command): after 1 s the slider goes back to the last
  volume the player reported. That is its real volume.
- Leaving remote mode (taking over, sign-out) ends the hold.

## What changes
### Coral.Web
- `src/state/atoms.ts`: `volumeAtom` becomes the shown volume (a plain atom that starts at the saved one). New
  `savedVolumeAtom = atomWithStorage('coral.volume', 0.8)`: this browser's own volume.
- `src/player/engine.ts`:
  - `setVolume` while remote: sets the shown volume, sends as today, and starts the 1 s hold (`volumeHeld()`; a
    listener runs when it ends).
  - `setVolume` here: sets both atoms and `audio.volume`.
- `src/remote/hub.ts`:
  - `mirror()` sets `volumeAtom` from the report only when no hold runs. When the hold ends it shows `state.volume`.
  - `takeOver()` keeps today's rule: the session's volume becomes this browser's (both atoms).
  - The claim listener (playback starts here, for example "Play here" on the went-offline strip): the shown volume is
    saved and played, as `Player.PlayingHere` does on the desktop.
  - `stopHub()` (sign-out) shows the saved volume again.
- `src/ui/Player.tsx` and `src/ui/PlayOn.tsx` keep reading `volumeAtom`. No change there.

### Coral.Desktop
- `Playback/Player.cs`:
  - Takes a `TimeProvider` (default `TimeProvider.System`) for the hold.
  - `OnVolumeChanged` while remote: sends as today and starts the 1 s hold.
  - `Mirror` keeps the reported volume, and sets `Volume` only when no hold runs. When the hold ends, `Volume` shows
    the kept value, without sending.
  - `Reset` (sign-out) shows this computer's own volume again (`_engineVolume`). Today it keeps the mirrored one, and
    the next playback here saves it.
  - `Resume` (take over) and `PlayingHere` stay as they are: the session's volume becomes this computer's. This is
    the web's rule too, so the two apps already agree.

### Coral.iOS
- `Coral/UI/VolumeHold.swift` (new, in the app target): a small value type. `set(x)` keeps `x` as the held value and
  returns a new generation number. `end(generation)` clears the held value only when no later change came.
- `NowPlayingView.swift`'s `VolumeSlider` keeps a `VolumeHold` in `@State` in place of `dragging`. The shown value is
  the held one, else the reported one.
  - Drag: each step calls `hold.set(x)`, sends as today (at most ten a second and on release). Release starts the 1 s
    wait with that step's generation, so only the last change ends the hold.
  - VoiceOver increment / decrement: `hold.set(x)`, `set(x)`, and the same 1 s wait.
- `RemoteControl` and what iOS sends stay as they are. iOS as the player (no volume) does not change.

## Tests (fake clocks, no sleeps)
- Coral.Web, `e2e/playOn.spec.ts` (the fake hub and `page.clock` that are there):
  - Mirrored at 20%. Set 90% here. A report with 20% arrives 300 ms later: the slider stays at 90%. The hub got
    `SetVolume 0.9`. A report with 90% follows: 90%.
  - Set 90% here and the player never answers: after 1 s the slider shows 20%.
  - Saved volume: `coral.volume` is 0.5, a session at 30% shows 30% and leaves `coral.volume` at 0.5. After
    `stopHub()` the slider shows 50%. A TakeOver at 30% saves 0.3 (today's rule).
  - Mute: a report with 0 shows the muted icon ("Unmute"). Mute here sends `SetVolume 0`.
- Coral.Desktop, `RemoteControlTests` (the fake hub, a fake `TimeProvider`):
  - A drag 20 → 60 sends each step. An old report (30) during the hold leaves `Volume` at 60. A report with 60
    after it: 60.
  - No answer: after 1 s `Volume` is the last reported one.
  - Mirroring never calls `VolumeSet`. `Reset` after mirroring shows the computer's own volume.
  - A report with 0 shows 0; the mute button's `Volume = 0` sends `SetVolume 0`.
- Coral.iOS, `CoralTests/VolumeHoldTests.swift`: an `end` with an old generation after a newer `set` keeps the
  held value. An `end` with the latest generation clears it. No clock needed. This box cannot build Swift, so CI's
  iOS job runs these tests.
- `dotnet test tests/clients/Coral.Desktop.Tests`, `bun run e2e`, `bunx eslint .`.
- Then the same real-client check as above, to see the jumps gone and `coral.volume` unchanged.

## One volume slider (asked later by the user)
The Play on menu showed a volume row under the active device, and the player bar has its own slider. That made two
sliders for the same volume. Now there is always one:
- The menu shows the volume row only where the player bar has no volume slider. That is the bar's own breakpoint.
- Coral.Web: from 1024 wide the bar has the slider, so the menu has no row. Below 1024 (tablet, and the phone's
  bottom sheet) the bar has none, so the menu keeps the row. `PlayOn.tsx` reads `(min-width: 1024px)` when the menu
  opens.
- Coral.Desktop: the window is at least 1024 wide and the bar always has the slider, so the menu has no row.
  `PlayOnMenu.axaml` drops it, and `DeviceRow` drops `SupportsVolume` and `ShowsVolume`.
- Coral.iOS keeps its Play on slider: it is the only one there.
- `docs/design/web/README.md` (Play on) says this.
- Tests: `e2e/playOn.spec.ts` opens the menu at 1024, 1023, 834 and 1280 and finds one slider each time.
  `RemoteControlTests` checks that the menu has no slider and that the bar's slider shows at 1024.
- Found, not changed here (on main too): while another device plays, the Play on pill makes the desktop bar's right
  group wider than its 300 px column. The volume slider is then partly cut off at the right edge, and the mini player
  button is pushed out of the window.

## Open questions
- The desktop tests need a fake `TimeProvider`. I plan to add `Microsoft.Extensions.TimeProvider.Testing` 11.0.1 to
  `Coral.Desktop.Tests` (the version `Coral.Api.Tests` and `Coral.Services.Tests` already use). The other way is a
  small hand-written fake in the test project.
- 1 s is iOS's hold today. A slow network where a report takes longer than 1 s could still jump back once. I keep 1 s.
