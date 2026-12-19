# 309: Coral.iOS, the volume buttons control the playing device

Takes over #307 (commit f5b647f0): its plan, and `Coral/UI/VolumePanel.swift` with its previews. #307 ran on Linux and
never compiled them. This run is on the Mac: the previews compile, and the shots come from the simulator.

## Goal

While Coral.iOS controls another device that has a volume (`RemoteControl.volume` is not nil) and the app is open, a
press on the iPhone's volume buttons changes that device's volume by one step and shows a panel with the device's
glyph, its name and a slider. The panel goes away by itself. In every other case the buttons do what iOS does.

## What I found (sources)

1. **No public API for button presses.** `AVCaptureEventInteraction` is the only public API that gets the hardware
   buttons, and Apple limits it to capture: "You can only use this API for capture use cases. The system sends capture
   events only to apps that actively use the camera."
   (developer.apple.com/documentation/avkit/avcaptureeventinteraction). So it is out.
2. **The known way: watch `AVAudioSession.outputVolume`.** Apple: "The systemwide output volume set by the user. …
   You can observe changes to the value of this property by using key-value observing."
   (developer.apple.com/documentation/avfaudio/avaudiosession/outputvolume). The KVO only fires while the app's
   audio session is active. Coral's session is active only while the iPhone plays (`Player.load` calls
   `setActive(true)`; `Player.halt` deactivates it).
3. **A session that leaves other apps alone.** Category `.ambient` mixes with other apps and does not duck them
   (ducking is the separate `.duckOthers` option). Coral plays nothing while another device plays, so an active
   `.ambient` session changes nothing the user hears. It ends with `setActive(false)` (no `notifyOthersOnDeactivation`,
   since nobody was interrupted), and the category goes back to `.playback` before the iPhone plays again.
   - Tried on the simulator (iOS 27.2 SDK, a throwaway test in CoralTests, not committed): `setCategory(.ambient)` and
     `setActive(true)` work, `categoryOptions` is 0 (no ducking), `outputVolume` reads 0.6, and going back to
     `.playback` works. `setActive` on the main thread logs "Hang Risk", so the build calls it off the main thread,
     as `Player` already does.
4. **Putting the iPhone's volume back needs an undocumented trick.** Apple: "Only the user can directly set the
   system volume. Provide a volume control in your app, using `MPVolumeView`." (outputVolume page). The only known way
   to set it from code is to find the `UISlider` inside an `MPVolumeView` and set its value. Those are public classes,
   but reaching into the view's subviews is undocumented and can break in any iOS release. `MPMusicPlayerController
   .volume` (deprecated) was the other one; reports say iOS 17.6 stopped it working.
   - Tried on the simulator: its `MPVolumeView` has no `UISlider` at all (only a `UILabel` and an `MPButton`, the
     simulator has no volume). So the trick can't be checked here. Only the iPhone can show whether it still works.
5. **Hiding the system volume display.** Long-standing behaviour: while an `MPVolumeView` is in the window, iOS does not
   show its own volume display. Apple's current `MPVolumeView` page does not document it. It is a public class used as
   documented, so it is the safest part. The simulator has no volume display, so this is an iPhone check too.
6. **App Review risk.** Spotify Connect and Sonos lost the volume buttons for their speakers with iOS 17.6 (Spotify:
   "Apple has discontinued the technology that enables Spotify to control volume for connected devices using the
   volume buttons"). Daring Fireball (2024-09-06): "There has never been an API for third-party apps to use the
   hardware volume buttons" for this. Sonos users report Apple threatened to remove an app that played silent audio to
   catch the presses. Coral does not play silent audio, but Apple can refuse or break this.
7. **What can't work.** On the lock screen and with the app in the background, the buttons always change the iPhone's
   own volume. The panel needs the app on screen, and Coral only watches while `scenePhase` is `.active`. Control
   Center's slider also changes the iPhone only (the app is inactive while Control Center is open).
8. **The simulator has no volume buttons.** Every check of a real press is in "Checks on the iPhone" below.

## The rule for quick presses (from #306)

#306 ("Play on: the volume slider on a controlling device always follows the playing device") is merged on main. It
added `Coral/UI/VolumeHold.swift` and `CoralTests/VolumeHoldTests.swift`: a change on this device holds the shown
volume for **1 s after the last change**, reports in that time do not move it, and when the hold ends the latest
report shows. A generation number makes only the last change end the hold. On main the hold is `@State` in
`VolumeSlider` (`NowPlayingView.swift`).

This task reuses that hold. It adds no second hold and no new type. Main is already merged into this branch
(a021b8bf), and this branch's `VolumeSlider` label change sits on top of #306's slider. The build moves the one
`VolumeHold` from `VolumeSlider`'s `@State` into `RemoteControl`, so a button press, the panel's slider and Play on's
row share it and always agree.
#307 used 1.5 s; this task uses #306's 1 s.

## How it works

### Who gets the press

Coral watches the buttons only while all of these hold. Otherwise it ends its session and iOS has the buttons:
- `remote.volume != nil` (another device plays and has a volume),
- `scenePhase == .active`,
- `AVAudioSession.isOtherAudioPlaying` is false (another app playing on the iPhone keeps its buttons),
- the iPhone itself does not play (follows from the first point: `playingOn` is nil while this iPhone plays).

### One press

- The KVO gives the old and new `outputVolume`. A press is a change of one iOS step (1/16) up or down. Holding the
  button repeats presses, and iOS may join two into one change of 2/16. A change that is not a whole number of steps
  (tolerance 0.01) is not a press and is ignored.
- Ignored too: any change within 1 s after a route change for a new output (`.newDeviceAvailable`,
  `.oldDeviceUnavailable`, `.override`: a headset, CarPlay or AirPlay coming or going sets its own volume). Coral's
  own switch to `.ambient` (`.categoryChange`) does not count, and changes in the first 0.3 s after the session starts (it settling). A
  window keeps the first real press, which "the first value" would have dropped.
- At the iPhone's 0 and 1 iOS stops short of a whole step (0.97 → 1). A smaller change that ends at 0 or 1 counts as
  one press. A change of more than two steps is no press (a new route's volume).
- Each press moves the target by ±1/16 per step, clamped to 0…1, and sends `SetVolume` (the existing
  `RemoteControl.setVolume`). The base comes from `RemoteControl`: `volumeHold.value ?? volume`. The press logic
  keeps no volume of its own.

### Quick presses and late reports

- Each press calls `hold.set` on #306's `VolumeHold`, now kept in `RemoteControl`. The panel, Play on's row and the
  next press read `hold.value ?? volume`.
- A report during the hold does not move them. 1 s after the last press the hold ends and the latest report shows.
- A drag or VoiceOver step on either slider uses the same hold, as #306 does today.

### Keeping the buttons working at 0 and 100%

After each press the iPhone's own volume has moved a step. At 0 or 1 the next press in that direction changes
nothing, so no KVO fires and the press is lost. Two ways (the choice for the user, kept from #307):
- **A (public API only):** leave the iPhone's volume where the presses take it. At the iPhone's limits, presses in
  that direction stop working. The panel's slider still works. The iPhone's volume has moved when the user plays
  here again.
- **B (recommended, undocumented):** after each press set the hidden `MPVolumeView`'s slider back to the value from
  before the press. Presses then work at every level, and the iPhone's own volume ends where it was. The KVO from that
  reset is ignored (it is the expected value). A held button can bring the next press before a reset's KVO, so each
  reset waits until its change comes or 0.5 s pass, and a press during a run goes back to where the run started. If the slider is not there (as on the simulator) or the reset value
  never arrives, Coral falls back to A by itself.

Under B, an iPhone volume of exactly 0 or 1 when watching starts still loses the first press in one direction.

### The session

`VolumeKeys` (new, `Coral/Player/VolumeKeys.swift`) owns the watch:
- start: `setCategory(.ambient)`, `setActive(true)` off the main thread, KVO on `outputVolume`, an `MPVolumeView`
  1×1 at alpha 0.01 in the key window.
- end: KVO off, the view removed, `setActive(false)`, `setCategory(.playback)`. It ends before `Player.load` claims
  the session (Player awaits `VolumeKeys.endNow()` first, through `player.beforeClaim`). `Player.halt` ends its
  session through the same chain (`player.releaseSession` → `VolumeKeys.playerStopped()`), and only when the buttons
  are not watching by then, so a halt just before the watch starts can't end the watch's session, when the app leaves `.active`, when the remote device stops or
  has no volume, on an interruption, when another app starts playing, and on sign out.

### Testable core

`VolumeButtonLogic` (a struct, no AVFoundation) only turns iPhone volume changes into steps. It holds no volume and
knows no reports:
- `func shouldWatch(remoteVolume: Double?, active: Bool, otherAudio: Bool) -> Bool`
- `mutating func outputChanged(from: Float, to: Float, at: Date, base: Double) -> Double?` (the volume to send, or
  nil). `RemoteControl` passes `base` as `volumeHold.value ?? volume`.
- `mutating func routeChanged(at: Date)` (its clock is only for the 1 s after a route change)
- `mutating func started(at:)` / `ended()`

What to show and when a report wins is #306's `VolumeHold` in `RemoteControl`, nothing else.

`VolumeKeys` wires it to `AVAudioSession`, `RemoteControl` and the panel. A `SystemVolume` protocol (activate,
deactivate, observe, reset) lets the tests run without hardware.

## The panel (design, in this commit)

`Coral/UI/VolumePanel.swift`: `VolumePanelCard`, and previews over a library page (Home with rails and the dot grid)
and over Now playing (full-bleed cover, scrim, the Close / Play on / More circles, title), at 0, 50 and 100% and with a
long name, in dark and light. `VolumeSlider` in `NowPlayingView.swift` becomes shared (internal, with a VoiceOver
label). The design follows Play on's menu (`PlayOnMenu` in `NowPlayingView.swift`): the same card and the same volume row.

- The Play on menu's card: radius 16, thin material with #FAFBFC .86 (light) or #1E242C .72 (dark), hairline, the
  menu's shadow. 300pt wide, centred, 8pt under the safe area. On Now playing it covers the top circles while it shows.
- Line 1 (44pt): device glyph (17pt in a 20pt column), name (callout, one line, truncated), percent (footnote,
  monospaced, secondary) at the end.
- Line 2 (40pt): Play on's volume row (speaker glyphs, 4pt track, ink fill, 20pt white knob), lined up under the name.
- Comes: 12pt down and in over 250 ms (default ease). Goes: 2 s after the last press or drag, out over 300 ms. A touch
  keeps it. A swipe up closes it. Reduce Motion: a 200 ms crossfade.
- A drag on its slider sends `SetVolume` like Play on's row.
- It shows over everything, the Play on menu too (where it shows the same value).

The shots: `-design-volume-panel <n>` (DEBUG only, in `CoralApp`) opens case n of `VolumePanelDesign.cases` full screen
on the simulator, `frame<n>` a still of the transition, and `play` the panel coming and going in a loop. The
`#Preview`s use the same cases. It stays in the app for later design shots (DEBUG builds only).

Copy, before → after (VoiceOver and the percent; nothing else new on screen):
- — → "Volume on <device>, <n> percent" (announced on the first press of a run)
- — → slider label "Volume on <device>", value "<n> percent" (the words Play on's row uses)
- — → "<n>%" (the percent on the panel)

## Files

- `Coral/UI/VolumePanel.swift` (new): the card and previews (this commit), then the overlay with timing and VoiceOver.
- `Coral/UI/NowPlayingView.swift`: `VolumeSlider` shared (this commit). The build makes it take its hold from
  `RemoteControl` in place of its own `@State`. Play on's row and the panel pass the same one.
- `Coral/App/CoralApp.swift`: the DEBUG design launch argument (this commit). Then the panel overlay at the top, and
  start / end with `scenePhase`.
- `Coral/Player/VolumeKeys.swift` (new): `VolumeButtonLogic`, `SystemVolume`, `VolumeKeys`.
- `Coral/Player/Player.swift`: end the watch before claiming the session.
- `Coral/App/RemoteControl.swift`: keeps #306's `VolumeHold` (moved from `VolumeSlider`) for presses and both sliders.
- `CoralTests/VolumeButtonTests.swift` (new).
- `CoralTests/SharedVolumeHoldTests.swift` (new): the one hold, shared by presses and both sliders.
- `docs/design/ios/README.md`: a "Volume panel" entry under Play on.

## Tests

`CoralTests/VolumeButtonTests.swift` on `VolumeButtonLogic` with a fake `SystemVolume` and clock (steps only, the
base passed in):
- steps: base 0.5 + up = 0.5625. Two joined steps = 2/16. A 0.03 change is ignored.
- limits: base 15.5/16 + up = 1. Base 0.02 + down = 0.
- who gets it: nil volume, inactive app, other audio → not watching.
- route change: a change 0.5 s after a route change is ignored. One at 1.2 s counts.
- session: starting activates `.ambient` and observes. Ending deactivates and puts back `.playback`. Local play ends
  it first. The reset (option B) after a press is not counted as a press. No slider found → option A.

`VolumeHoldTests` (#306) stay as they are and still pass.

`CoralTests/SharedVolumeHoldTests.swift` checks the reviewer's points: #306's hold is the only one, and presses,
the panel and Play on's row share it. It drives a `RemoteControl` (with `@testable import`, a fake hub and
`StateChanged` reports at 0.5, the device with a volume), and ends holds by generation, as `VolumeHoldTests` do, so it
needs no clock:
- one value: after a press to 0.5625, `remote.volumeHold.value`, the panel's value and Play on's row value are all
  0.5625 (the panel and the row read the same `RemoteControl` property).
- a late report: a `StateChanged` at 0.5 during the hold leaves all three at 0.5625.
- across inputs: a press, then a drag on Play on's row to 0.75, then a press: the second press sends 0.8125 (from the
  drag's value). The first press's wait ending does not end the drag's hold, only the last change's does.
- quick presses: three ups from 0.5 send 0.5625, 0.625, 0.6875 (each from `volumeHold.value`). A late report of
  0.5625 does not move the panel back.
- the end: ending the last generation shows the latest report in all three. After that a report of 0.3 wins.
- one type: `VolumeHold.duration` is #306's 1 s, and `VolumeSlider` has no `VolumeHold` of its own (checked with
  `Mirror` on a slider), so a slider can't hold a value apart from `RemoteControl`.
- Run with `kiruna-xcodebuild test -only-testing:CoralTests` on the Mac (CI's iOS job runs CoralTests).

### Checks on the iPhone (for the PR)

1. Play on another device with a volume. With Coral open, press up and down: the panel shows, the device's volume
   moves one step per press, and iOS's own volume display does not show.
2. Hold a button: it keeps stepping. Press fast five times: it ends five steps away and does not jump back.
3. Press at the device's 0 and 100%: it stays at the limit. Set the iPhone to 0 or 100% before and try both ways.
4. Play Spotify or a podcast app on the iPhone, then open Coral: the other app keeps playing at full level, and the
   buttons change the iPhone's volume.
5. Lock the phone or leave the app: the buttons change the iPhone's volume.
6. Plug in or connect headphones while controlling: the device's volume does not change.
7. Play on this iPhone: the buttons change the iPhone's volume as usual.
8. The lock screen still shows Coral's controls while it controls the other device.
9. VoiceOver on: the first press is announced and the slider is adjustable.

## Open questions

1. **Option A or B for the iPhone's volume.** B keeps the buttons working at every level but uses an undocumented
   trick that Apple can break or reject. A uses public API only, but presses stop working at the iPhone's 0 and 100%,
   and the iPhone's volume moves. I recommend B, with A as its fallback.
2. **App Review.** Apple took this from Spotify and Sonos in iOS 17.6. If the trick is already blocked on current iOS,
   the iPhone shows it (check 1). Default if the user does not answer: when the reset is blocked, ship option A and
   say so in the PR. When the `outputVolume` KVO no longer fires for button presses, ship no button handling, keep
   the panel out of the app, and say so in the PR with the check that showed it.
3. **Percent on the panel.** Added so 0 and 100% read clearly. Drop it if the user prefers the slider alone.
4. **The panel covers Now playing's top circles** (Close, Play on, More) for about 2 s. The other place is under
   them, which moves it over the art's middle. I kept the top, where iOS shows its own banners.

## As built

- `Coral/Player/VolumeKeys.swift`: `VolumeButtonLogic`, the `SystemVolume` protocol, `VolumeKeys` (one chain of
  session work, so an end never overtakes a start) and `AudioSessionVolume` (the real iPhone). Option B with A as the
  fallback, the plan's default: the user approved the plan without picking.
- `RemoteControl`: `volumeHold` (#306's `VolumeHold`, moved from `VolumeSlider`), `shownVolume`, `changeVolume(_:send:)`,
  `pressedVolume(to:)`, and the panel's `volumePanelShown` with its 2 s timer. Another device or none ends the hold
  and the panel. `VolumeSlider` takes `change(value, send)` and draws the value it gets.
- `VolumePanelOverlay` lives in its own window (`VolumePanelWindow`, one level above the app's), so it shows over
  everything: Now playing, the Play on menu, sheets and full-screen covers (Settings). The window covers only the
  top of the screen, so the status bar stays the app's, and takes touches only on the card. A DEBUG launch argument
  (`-volume-panel-live`, with `-volume-panel-over-settings`) shows it for shots while a device with a volume plays.
- The listeners for calls, other apps' audio and route changes stay on for as long as the app runs. While only
  another app's audio keeps the buttons with iOS, Coral looks again every 2 s (iOS tells an app with no active
  session nothing when that audio stops).
- Logging (DEBUG): "volume buttons: watching", "back to iOS", and each change with its result.
- The three waits (the 1 s hold, the panel's 2 s, the 2 s other-audio check) go through a `VolumeTimer`
  (`RemoteControl.volumeTimer`, `VolumeKeys(timer:)`). The app waits in real time; the tests pass a `FakeTimer` that
  keeps each wait until the test fires it, so no test sleeps or polls.
- A real run on the simulator with a pretend "Living room" device (a SignalR client over a WebSocket, outside the
  repo) that plays with a volume: the app mirrors it and logs "volume buttons: watching" with no session error. When
  the device leaves, "back to iOS". The simulator has no buttons, so presses are only in the unit tests and the
  iPhone checks.
