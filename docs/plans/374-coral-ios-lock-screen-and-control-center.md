# 374. Coral.iOS: lock screen and Control Center while controlling another device (Play on)

## Goal
While this iPhone controls another device through Play on (`Player.isRemote`), the lock screen, Control Center, the
Dynamic Island, headphone buttons and CarPlay show what the other device plays and control it. Play, pause, next,
previous and seeking become hub commands, as the in-app controls do. Title, artist, album, cover, duration and
position come from the hub state, and the position keeps moving between updates. When remote mode ends, the Now
Playing info goes back to local playback or is cleared. The volume buttons (`VolumeKeys`) keep working.

## What the code does today (read, and tried on the simulator)
- `RemoteControl.stateChanged` → `mirrorNow` → `Player.mirror`, which already calls `updateNowPlaying()`. So the
  Now Playing info is already filled in remote mode: title, artist, album, cover, duration, position and rate 1 while
  the other device plays. iOS moves the position on by itself from the rate, so `tick` does not need to write it.
- The `MPRemoteCommandCenter` handlers call `setPaused`, `toggle`, `next`, `previous` and `seek`. In remote mode each
  of these already sends a hub command (`Player.send`).
- What is missing is on a real iPhone: iOS shows an app's Now Playing info only while that app is the Now Playing
  app, and `enterRemote()` calls `halt()`, which ends Coral's audio session. A suspended app also loses its hub
  socket, so the info freezes and the controls do nothing until the app runs again.

### Simulator test (iPhone simulator, this branch = main)
A fake second device (a Node script on the hub in the task's work folder, signed in as "Studio Mac") played Liquid
Swords. The phone app was started fresh, never played, and went into remote mode. Then a scratch UI test locked the
simulator and took screenshots.
- The lock screen and the Dynamic Island (compact and expanded) showed the cover, "Liquid Swords", "GZA" and a
  moving position (2:02 → 2:42 over 40 s, matching the other device).
- Tapping the lock screen's Pause (found by its accessibility id) sent `Pause` to the fake device at once.
- The app stayed running and on the hub for 45 s while locked.
- The simulator draws no transport buttons (they exist and take taps) and no Control Center media module, also for
  local playback. So the boards show the lock screen and the Dynamic Island, with the buttons drawn in (see
  Designs).

The simulator is more lenient than an iPhone. It made Coral the Now Playing app with no playing session (the only
active session was VolumeKeys' mixable `.ambient` one), and it does not suspend apps the way a phone does. I have no
iPhone here, so the device behaviour below comes from Apple's docs and how other apps behave. The agent can't check it on a phone.
The user checks it on their iPhone after the PR (see Tests).

### What iOS needs on a phone
- Apple ("Becoming a now playable app", `MPNowPlayingInfoCenter`): the app becomes the Now Playing app when it plays
  audio with a non-mixable session category (`.playback` without `.mixWithOthers`), has remote command handlers and
  sets `nowPlayingInfo`. A mixable or inactive session never makes it the Now Playing app.
- After an app stops playing, iOS keeps it as the Now Playing app (paused) until another app plays or the system
  drops it after a while. So a phone that played Coral and then moved the music to the Mac keeps showing Coral's
  info. A phone that never played Coral shows nothing.
- An app that plays no audio is suspended a few seconds after it leaves the screen. Its WebSocket dies. iOS still
  wakes the Now Playing app in the background to deliver a lock screen command, but the info shown until then is
  stale (a track change on the Mac is not seen, the bar runs past the end).
- Other apps: Spotify keeps its lock screen controls while it controls another device (Connect). It is widely
  reported to do this by playing silence on the phone. Google's Cast SDK for iOS suspends the cast session when the
  sender app goes to the background (`suspendSessionsWhenBackgrounded`), because iOS suspends it. I found no public
  API that makes an app the Now Playing app without an active audio session (`MPNowPlayingSession` needs an
  `AVPlayer` that plays).

**So Coral does what Spotify does: it plays silence while it controls another device.** No public API makes an
app the Now Playing app without an active audio session, so this is the approach that works. The user approved it.

## Approach: a silent session while controlling
While this iPhone is in remote mode and the other device plays, Coral holds a `.playback` session and plays digital
silence (no sound). Coral is then the Now Playing app, as Spotify is during Connect.
- Lock screen, Control Center, Island, headphones and CarPlay show the other device and control it at once. Track
  changes on the other device show within the hub's delay.
- It starts only when no other app is playing audio (`isOtherAudioPlaying`), as VolumeKeys does. Opening Coral
  while a podcast plays on the phone does not stop the podcast.
- It stops when: the other device has been paused for 5 minutes, remote mode ends, another app starts playing
  (interruption or `silenceSecondaryAudioHint`), a call starts, or the user signs out. After a call it starts again
  if the other device still plays.
- Another app that starts audio takes over (Coral's session is non-mixable, so the other app interrupts it), and
  Coral lets go.

### In the background
- While the silence plays, iOS keeps Coral running with the screen off or locked. The hub socket stays up, so state
  changes keep coming and commands go out at once.
- After the silence stops (the other device paused for 5 minutes, or another app plays), iOS suspends Coral a few
  seconds later and the socket closes. The lock screen keeps the last track, paused, while Coral stays the Now
  Playing app. A lock screen tap wakes Coral in the background. It reconnects to the hub (about 1 to 2 s) and sends
  the command then (see RemoteControl below). If the other device resumed on its own meanwhile, the phone learns it
  when it reconnects.
- Once another app plays, iOS moves the controls to that app. Coral shows on the lock screen again the next time it
  holds the silence or plays.

### Battery
- The audio hardware stays on and the app wakes for each audio buffer. Coral asks for the largest IO buffer (about
  0.1 s) to wake less. There is no decoding and no audio over the network.
- I expect about the cost of playing a downloaded track with the screen off, roughly 1% an hour, plus the hub's 15 s
  keep-alive. It costs nothing while the other device is paused for over 5 minutes or Coral is not controlling.
- The agent cannot measure it without an iPhone. The PR states the estimate as unmeasured. The user measures it
  on their phone after the PR (see Tests).
- App Store review rule 2.5.4 allows background audio for audible content. Spotify ships this, but a review could
  still question it. Coral is self-hosted and not on the App Store today.

## What changes

### `Coral/Player/NowPlayingInfo.swift` (new)
- `struct NowPlayingInfo: Equatable` (pure): title, artist line, album, duration, elapsed, rate, and paused or
  playing. `static func make(item: QueueItem?, duration:, position:, paused:, buffering:) -> NowPlayingInfo?`.
  Nil clears the info. `var dictionary: [String: Any]` builds the `MPNowPlayingInfoCenter` keys.
- `Player.updateNowPlaying()` uses it; artwork stays in Player. No behaviour change for local playback.

### `Coral/Player/SilentSession.swift` (new)
- `struct SilentSessionRule` (pure, unit-tested): `shouldHold(remote:, remotePlaying:, pausedSince:, otherAudio:,
  interrupted:, now:) -> Bool` with the 5 minute pause limit.
- `protocol SilentOutput` with `start() async` and `stop() async`, so tests run without audio.
- `final class AudioEngineSilence: SilentOutput`: sets `.playback` (non-mixable), a large IO buffer, activates the
  session off the main thread, and runs an `AVAudioEngine` with an `AVAudioSourceNode` that writes zeros. Stop ends
  the engine and the session (`.notifyOthersOnDeactivation`).

### `Coral/Player/Player.swift`
- `Player` owns the silent session (code rule: Player owns the audio session). New `holdSilence(_ on: Bool)` that
  RemoteControl calls; it runs in the same chain as VolumeKeys' session work, so a stop never overtakes a start.
- `load` stops the silence before mpv claims the session (`beforeClaim`), so TakeOver and Play here play as today.
- `halt()` leaves the session alone while the silence should hold.
- `setupRemoteCommands()` calls one `lockScreen(_ command: LockScreenCommand)` method (play, pause, toggle, next,
  previous, seek(to:)), which calls the existing controls. Tests call it directly.
- The interruption handler: in remote mode, a call ends the silence; its end starts it again if the rule says so.
- `clearNowPlaying()`: empties the mirrored queue and clears the info (used on sign out).

### `Coral/App/RemoteControl.swift`
- After each state change, compute the rule and call `player.holdSilence`. Track `pausedSince` from `HubState`.
- `disconnect()` (sign out) calls `player.clearNowPlaying()`. A hub drop (`disconnected()`) keeps today's paused
  mirror, so the lock screen's Play carries on here as the in-app Play does.
- A command sent while the hub is not connected (woken from suspension) waits up to 10 s and goes out after
  `Register`. Older ones are dropped and logged.
- Remote mode ends: TakeOver or Play here → local playback fills the info as today. The other device stops or goes
  offline → the info shows its last track paused (today's mirror), and Play on the lock screen plays it here.

### `Coral/Player/VolumeKeys.swift`
- While the silent session holds, VolumeKeys watches `outputVolume` on that session: it does not switch to
  `.ambient` and does not end the session. When the silence stops while VolumeKeys watches, it starts its own
  `.ambient` session as today. Existing `VolumeButtonTests` keep passing; new cases cover the switch.

### Docs
- `docs/design/ios/README.md`, "Lock screen, Control Center and CarPlay", add: "While another device plays, they show
  its track and control it."
- `src/clients/Coral.iOS/README.md`: how to test Play on with a second device on the lock screen.

## Copy
The user asked to show the other device's name on the lock screen and in Control Center (answer to open question 1).
The system Now Playing view shows only the title and the artist line, so the name follows the artist with the app's
middle dot, as the Live Activity's "Lenzman · 2 more after this" does. Siri and CarPlay read the same line.

- Lock screen, Control Center, Dynamic Island, CarPlay artist line, while another device plays: "<artist>" →
  "<artist> · <device>", for example "GZA · Studio Mac". With no artist: "<device>".
- When remote mode ends (the other device stopped or went offline, or playback moved here) the line is the artist
  alone again.
- Docs line: — → "While another device plays, they show its track and control it. The artist line ends with the
  device: "GZA · Studio Mac"."

## Designs
The lock screen and Control Center are system UI and the plan adds no UI, so the boards are simulator screenshots
with real music from the test server: the lock screen and the expanded Dynamic Island while "Studio Mac" plays
Liquid Swords. The simulator already shows the same on main (it is lenient, see above), so before and after look
the same there. On a phone, before shows nothing.

### The media controls on the boards
The simulator does not draw the Now Playing transport glyphs (previous, play/pause, next), also for local playback,
in both `XCUIScreen` and `simctl io` screenshots. The buttons are there: the accessibility tree lists them, and a tap
on Pause reached the other device. iOS reports these frames (points):
- Lock screen: Previous Track (103.7, 688), Pause (179, 688), Next Track (254.7, 688), Playback Destination
  (330, 688), each 44 × 44.
- Dynamic Island, expanded: Previous Track (108.7, 151), Pause (179, 151), Next Track (249.7, 151), Playback
  Destination (320, 151).

So the boards have the SF Symbols `backward.fill`, `pause.fill` and `forward.fill` drawn in white at those frames.
Everything else on them is the simulator's own render. On a phone iOS draws these buttons itself. Coral does not
change them. The script that draws them is in the task's work folder and is not committed. The simulator also draws
no Control Center media module, so there is no Control Center board. On a phone it shows the same title, artist,
cover, position and buttons as the lock screen.

## Tests
Unit tests (CoralTests, fake data, no server):
- `NowPlayingInfoTests`: hub state → Now Playing. Feed `RemoteControl` a `HubQueue` and `HubState` (playing at
  61 s, an interlude, paused, no current item, no active device) and check `NowPlayingInfo` title, artist, album,
  duration, elapsed and rate. Position brought up to now from `serverTime`/`updatedAt`. Remote mode ends → local
  info or nil. Sign out → nil.
- `LockScreenCommandTests`: in remote mode each `LockScreenCommand` sends the right `HubCommand` through
  `commandSent` (play → Play, pause → Pause, toggle while playing → Pause, next → Next, previous → Previous,
  seek(to: 90) → Seek 90000 ms). In local mode none is sent.
- `SilentSessionRuleTests`: holds while remote and playing; not when other audio plays; stops 5 min after pause;
  stops on interruption and when remote mode ends; a fake `SilentOutput` sees start and stop in order.
- `VolumeButtonTests`: new cases for watching on the silent session.

The PR does not wait for a phone. The agent runs the unit tests and the simulator checks above (lock screen,
Dynamic Island, a lock screen tap reaching the other device). The PR lists these steps for the user to run on their
iPhone after it, with Coral on a Mac or in a browser playing:
1. Start playback on the Mac, open Coral on the phone, lock it. The lock screen shows the Mac's track. Pause, next,
   previous and seek on the lock screen change the Mac's playback.
2. Open Control Center and the Dynamic Island, and press play/pause on AirPods. Each controls the Mac.
3. Leave the phone locked for 10 minutes and skip a track on the Mac. The lock screen shows the new track.
4. Take a call while the Mac plays. After the call, the lock screen shows the Mac again.
5. Play another app's audio on the phone. It plays, and its controls take over the lock screen.
6. Move playback to the phone with Play on. The lock screen shows local playback.
7. Battery: in Settings › Battery, note Coral's share after 30 minutes locked while the Mac plays (or use Xcode's
   energy report). A result far above 1% an hour is a bug to report on the task.

## As built
- `SilentSessionRule.shouldHold` also takes `holding`: another app's audio only blocks a start. While Coral holds its
  non-mixable session, another app that starts playing interrupts it, which ends the silence.
- `SilentSession` keeps `interrupted` until the interruption ends with "resume" (a call), the app is opened again
  with no other audio playing, or remote mode ends. So the next hub update does not take the session back from a
  podcast app.
- The silence runs in VolumeKeys' session chain (`VolumeKeys.chain`), wired in `CoralApp`. VolumeKeys has
  `sessionHeld`, `silenceStopped()`, and `SystemVolume.attach()`/`detach()` (the hidden volume view only).
- `Player(silentOutput:)` takes a fake in tests. `RemoteControl.queueChanged` is no longer private, for the tests.
- A hub drop (`disconnected()`) ends remote mode as before, but a silence that holds stays for 60 s
  (`SilentSessionRule.reconnectLimit`, `RemoteControl.droppedAt`). So a locked iPhone keeps running while the hub
  reconnects (0, 2, 5, then every 10 s), and the next state carries on without a break. Sign out ends it at once.
- When iOS refuses the session (`SilentOutput.start` returns false, for example a start from the background),
  `SilentSession.holding` goes back to false and VolumeKeys takes its own `.ambient` session (`afterStop`). The next
  hub update tries again. `AudioEngineSilence.stop` does nothing when it never claimed the session.
- `Player.interruption(began:resume:)` gives an interruption to the silence while remote, while the silence holds
  (the minute after a hub drop) or while it waits on an interruption. During that minute RemoteControl also keeps
  the interruption and the pause clock, so a call during a hub drop ends the silence and its end starts it again.
- `Player.mirror` loads the cover again when the current item's artwork changes. On a fresh launch the first hub
  state can come before the library loaded, so the lock screen showed the no-cover tile until the track changed
  (main does this too; found in the before and after screenshots). The next hub state with the cover fixes it.
- `AudioEngineSilence` checks the output's format before it connects the engine. With no output (sample rate 0, as on
  CI's simulator without a sound device, or mid route change) `connect` raises an Objective-C exception that ended
  the app (CI's `ui-smoke` crashed in `AudioEngineSilenceTests`). Now the start fails, gives the session back and
  reports it; a rebuild that finds no output tries again on the next route change. The engine restart tests skip
  where there is no output; the no-crash test runs everywhere.
- Only a command that never reached the hub waits (`HubError.lostConnection`, or a socket error). A command the hub
  refused is logged and not sent again. A waiting command keeps the time it first waited, so after 10 s it is
  dropped however often the hub reconnects.
- `AudioEngineSilence` logs a failed session end or buffer size change.
- New log lines use `os.Logger` (subsystem `app.coral.ios`, categories `silence` and `play-on`).
- `AudioEngineSilence` asks for a 0.1 s IO buffer and puts back the buffer size asked for before when it stops.
- `AudioEngineSilence` builds a new engine on `AVAudioEngineConfigurationChange` (a new output such as AirPods or
  CarPlay stops the engine), and claims the session again and builds one on a media services reset. Without it the
  silence would stop, and iOS would suspend Coral.

### Simulator run (this branch)
The probe UI test (in the work folder, not committed) and a fake "Studio Mac" on the hub:
- The phone played an album, then Studio Mac started playing: the app logged `playback hub ← Stop`, `silent session:
  start`, `volume buttons: watching`. The lock screen showed Studio Mac's track. Lock screen Pause and Next reached
  Studio Mac as `Pause` and `Next`.
- The phone opened while Studio Mac played: the same, and Play in the app went out as `PlayTracks`.
- No engine or session errors in the app log.

## Answered questions
1. Name the other device: yes, after the artist (see Copy). Built in `NowPlayingInfo.make(device:)`; `Player.Mirrored`
   carries `device` (RemoteControl fills in `playingOn.name`) and Player shows it only while in remote mode.
2. 5 minutes after the other device pauses (`SilentSessionRule.pauseLimit`): kept.
