# 307: Coral.iOS, the volume buttons control the playing device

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
4. **Putting the iPhone's volume back needs an undocumented trick.** Apple: "Only the user can directly set the
   system volume. Provide a volume control in your app, using `MPVolumeView`." (outputVolume page). The only known way
   to set it from code is to find the `UISlider` inside an `MPVolumeView` and set its value. Those are public classes,
   but reaching into the view's subviews is undocumented and can break in any iOS release. `MPMusicPlayerController
   .volume` (deprecated) was the other one; reports say iOS 17.6 stopped it working.
5. **Hiding the system volume display.** Long-standing behaviour: while an `MPVolumeView` is in the window, iOS does not
   show its own volume display. Apple's current `MPVolumeView` page does not document it. It is a public class used as
   documented, so it is the safest part.
6. **App Review risk.** Spotify Connect and Sonos lost the volume buttons for their speakers with iOS 17.6 (Spotify:
   "Apple has discontinued the technology that enables Spotify to control volume for connected devices using the
   volume buttons"). Daring Fireball (2024-09-06): "There has never been an API for third-party apps to use the
   hardware volume buttons" for this. Sonos users report Apple threatened to remove an app that played silent audio to
   catch the presses. Coral does not play silent audio, but the user should know this can be refused or broken by Apple.
7. **What can't work.** On the lock screen and with the app in the background the buttons always change the iPhone's
   own volume: the panel needs the app on screen, and Coral only watches while `scenePhase` is `.active`. Control
   Center's slider also changes the iPhone only (the app is inactive while Control Center is open).
8. **I could not try it here.** This run is a Linux box: no Xcode, no simulator, no iPhone. The simulator has no volume
   buttons either. Everything about real presses is in "Checks on the iPhone" below.

The plan of the task "Play on: the volume slider on a controlling device always follows the playing device" is not on
main or on any branch I can read, so I used the rule as the task states it: quick presses add up, and an old report
does not undo them.

## How it works

### Who gets the press

Coral watches the buttons only while all of these hold; otherwise it ends its session and iOS has the buttons:
- `remote.volume != nil` (another device plays and has a volume),
- `scenePhase == .active`,
- `AVAudioSession.isOtherAudioPlaying` is false (another app playing on the iPhone keeps its buttons),
- the iPhone itself does not play (implied by the first point: `playingOn` is nil while this iPhone plays).

### One press

- The KVO gives the old and new `outputVolume`. A press is a change of one iOS step (1/16) up or down; holding the
  button repeats presses, and iOS may join two into one change of 2/16. A change that is not a whole number of
  steps (tolerance 0.01) is not a press and is ignored.
- Ignored too: any change within 1 s after `AVAudioSession.routeChangeNotification` (a headset, CarPlay or AirPlay
  coming or going sets its own volume) and the first value after the session starts.
- Each press moves the target by ±1/16 from `base`, clamped to 0…1, and sends `SetVolume` (the existing
  `RemoteControl.setVolume`). `base` is the last value this iPhone sent while presses are pending, else the reported
  volume.

### Quick presses and late reports

- `pending`: the value this iPhone last sent, and when. While set, the panel and the next press use it.
- A `StateChanged` whose volume equals `pending` (within 0.005) clears it. A different volume is ignored while the
  last send is under 1.5 s old (it is an old report). After 1.5 s with no press, `pending` clears and the reported
  volume wins (someone else changed it).
- Play on's volume row reads the same value, so it agrees with the panel.

### Keeping the buttons working at 0 and 100%

After each press the iPhone's own volume has moved a step. At 0 or 1 the next press in that direction changes
nothing, so no KVO fires and the press is lost. Two ways:
- **A (public API only):** leave the iPhone's volume where the presses take it. At the iPhone's limits, presses in
  that direction stop working; the panel's slider still works. The iPhone's volume is changed when the user plays here
  again.
- **B (recommended, undocumented):** after each press set the hidden `MPVolumeView`'s slider back to the value from
  before the press. Presses then work at every level, and the iPhone's own volume ends where it was. The KVO from that
  reset is ignored (it is the expected value). If the trick stops working, Coral falls back to A by itself (the reset
  value never arrives).

Under B, an iPhone volume of exactly 0 or 1 when watching starts still loses the first press in one direction. B
keeps the iPhone's volume unchanged, so it does not move it away from the limit.

### The session

`VolumeKeys` (new, `Coral/Player/VolumeKeys.swift`) owns the watch:
- start: `setCategory(.ambient)`, `setActive(true)`, KVO on `outputVolume`, an `MPVolumeView` 1×1 at alpha 0.01 in
  the key window.
- end: KVO off, the view removed, `setActive(false)`, `setCategory(.playback)`. It ends before `Player.load` claims
  the session (Player calls `VolumeKeys.end()` first), when the app leaves `.active`, when the remote device stops or
  has no volume, on an interruption, and on sign out.

### Testable core

`VolumeButtonLogic` (pure struct, no AVFoundation) with a small interface:
- `func shouldWatch(remoteVolume: Double?, active: Bool, otherAudio: Bool) -> Bool`
- `mutating func outputChanged(from: Float, to: Float, at: Date) -> Double?` (the volume to send, or nil)
- `mutating func routeChanged(at: Date)`, `mutating func reported(_ v: Double?, at: Date)`, `var shown: Double?`
- `mutating func started(at:)` / `ended()`

`VolumeKeys` wires it to `AVAudioSession`, `RemoteControl` and the panel. A `SystemVolume` protocol (activate,
deactivate, observe, reset) lets the tests run without hardware.

## The panel (design, in this commit)

`Coral/UI/VolumePanel.swift`: `VolumePanelCard` with previews over a library page (Home with rails and the dot grid)
and over Now playing (full-bleed cover, scrim, title), at 0, 50 and 100% and with a long name, each in dark and light.
`VolumeSlider` in `NowPlayingView.swift` becomes shared (internal, with a VoiceOver label).

- The Play on menu's card: radius 16, thin material with #FAFBFC .86 (light) or #1E242C .72 (dark), hairline, the
  menu's shadow. 300pt wide, centred, 8pt under the safe area. On Now playing it sits over the art.
- Line 1 (44pt): device glyph (17pt in a 20pt column), name (callout, one line), percent (footnote, monospaced,
  secondary) at the end.
- Line 2 (40pt): Play on's volume row (speaker glyphs, 4pt track, ink fill, 20pt white knob), lined up under the name.
- Comes: 12pt down and in over 250 ms (default ease). Goes: 2 s after the last press or drag, out over 300 ms. A touch
  keeps it. A swipe up closes it. Reduce Motion: a 200 ms crossfade.
- A drag on its slider sends `SetVolume` like Play on's row.
- It shows over everything, the Play on menu too (where it is the same value).

Copy, before → after (VoiceOver only; nothing new on screen but the percent):
- — → "Volume on <device>, <n> percent" (announced on the first press of a run)
- — → slider label "Volume on <device>", value "<n> percent" (the same words Play on's row uses)
- — → "<n>%" (the percent on the panel)

This plan run was a Linux box with no Xcode or simulator, so its screenshots are HTML stand-ins drawn with the same
values. They are not the board to approve. The first step of the next run (on the Mac) renders every `#Preview` in
`VolumePanel.swift` on the simulator (`kiruna-xcodebuild` builds them, the shots come from the simulator) and adds
them with `add_screenshot`, dark and light. It then stops for the user's approval, and only after that wires
`VolumeKeys`, `RemoteControl` and the overlay. If the user asks for changes, the previews change and are shot again
before any logic.

## Files

- `Coral/UI/VolumePanel.swift` (new): the card (this commit), then the overlay with timing and VoiceOver.
- `Coral/UI/NowPlayingView.swift`: `VolumeSlider` shared (this commit).
- `Coral/Player/VolumeKeys.swift` (new): `VolumeButtonLogic`, `SystemVolume`, `VolumeKeys`.
- `Coral/Player/Player.swift`: end the watch before claiming the session.
- `Coral/App/RemoteControl.swift`: `pending` volume, `shownVolume` for the panel and Play on's row.
- `Coral/App/CoralApp.swift`: the panel overlay at the top; start and end with `scenePhase`.
- `CoralTests/VolumeButtonTests.swift` (new).
- `docs/design/ios/README.md`: a "Volume panel" entry under Play on.

## Tests

`CoralTests/VolumeButtonTests.swift` on `VolumeButtonLogic` with a fake `SystemVolume` and clock:
- steps: 0.5 + up = 0.5625; two joined steps = 2/16; a 0.03 change is ignored.
- limits: 15.5/16 + up = 1; 0.02 + down = 0.
- who gets it: nil volume, inactive app, other audio → not watching.
- quick presses: three ups from 0.5 send 0.5625, 0.625, 0.6875; a late report of 0.5625 does not move the panel back;
  the report of 0.6875 clears pending; after 1.5 s a report of 0.3 wins.
- route change: a change 0.5 s after a route change is ignored; one at 1.2 s counts.
- session: starting activates `.ambient` and observes; ending deactivates and puts back `.playback`; local play ends it
  first; the reset (option B) after a press is not counted as a press.
- Run with `kiruna-xcodebuild test` on the Mac (CI's iOS job runs CoralTests).

### Checks on the iPhone (for the PR)

1. Play on another device with a volume. With Coral open, press up and down: the panel shows, the device's volume
   moves one step per press, and iOS's own volume display does not show.
2. Hold a button: it keeps stepping. Press fast five times: it ends five steps away and does not jump back.
3. Press at the device's 0 and 100%: it stays at the limit. Set the iPhone to 0 or 100% before and try both ways.
4. Play Spotify or a podcast app on the iPhone, then use Coral: the other app keeps playing at full level.
5. Lock the phone or leave the app: the buttons change the iPhone's volume.
6. Plug in or connect headphones while controlling: the device's volume does not change.
7. Play on this iPhone: the buttons change the iPhone's volume as usual.
8. VoiceOver on: the first press is announced and the slider is adjustable.

## Open questions

1. **Option A or B for the iPhone's volume.** B keeps the buttons working at every level but uses an undocumented
   trick that Apple can break or reject. A uses public API only, but presses stop working at the iPhone's 0 and 100%
   and the iPhone's volume moves. I recommend B, with A as its fallback.
2. **App Review.** Apple took this from Spotify and Sonos in iOS 17.6. If the trick is already blocked on current iOS,
   the build will find it on the iPhone (check 1). Default if the user does not answer: when the reset is blocked,
   ship with option A (public API only) and say so in the PR. When the `outputVolume` KVO itself no longer fires for
   button presses, ship no button handling, keep the panel code out of the app, and say so in the PR with the check
   that showed it.
3. **Percent on the panel.** I added it so 0 and 100% read clearly. Drop it if the user prefers the slider alone.
