# Remote control ("Play on") — API contract, draft 4

Requested by the user on 2026-12-04 ("You may re-introduce the concept of remote control again"), relayed by the
iOS Design Agent. Builds on `remote-playback-system.md` (one active player, many controllers, SignalR), updated
for accounts, native apps and generated clients.

## Model

- **Per user.** Every signed-in client is a *device*: the same Device as its sign-in session (deviceId from the
  token). A user only sees and controls their own devices.
- **Device ids are assigned by the server and kept by the client.** Login, register and local sign-in return
  `deviceId`; the client stores it (iOS keychain, desktop settings, web localStorage per browser profile; never a client-made UUID) and
  sends it back on every later sign-in, which reuses the same Device. Signing out ends the session but keeps the
  Device; deleting it in Settings removes it. So a browser profile stays one device across sign-ins.
- **Names.** The client sends the system default: iOS the model ("iPhone 17 Pro"), desktop the computer's name (macOS: the Computer Name, not the hostname),
  web "<Browser> on <OS>". The user can rename a device (Settings → This device); the server stores the name, and a
  later sign-in no longer overwrites it.
- **One active player per user.** The device playing audio owns the playback state and reports it. Every other
  device of that user is a remote: it shows that state and sends commands.
- **The server relays.** It keeps the last state, stamps it, broadcasts it to the user's devices, and routes
  commands to the active player. It doesn't play anything itself.

## Transport

SignalR hub at `/hubs/playback`, JSON hub protocol (records, string enums; no MessagePack-only), and signed in like the REST API (cookie for web, `access_token` query string for
native WebSockets). Methods and payloads are typed records (no untyped JSON), so the Swift and C# clients can be
written against them. The hub's DTOs are also listed in openapi.json (via a schema-only endpoint) so the
generated clients get the types.

## Types

```
PlaybackDevice {
  id: Guid                  // the sign-in Device id
  name: string              // the user's name for it, else the system default ("iPhone 17 Pro")
  kind: Phone | Tablet | Desktop | Web
  isOnline: bool            // has at least one hub connection now (a browser's tabs each hold one)
  isActive: bool            // the active player
  canPlay: bool             // false for remote-only clients
  supportsVolume: bool      // iOS: false (apps can't set the system volume)
}

// A suspended iOS app has no connection: an iPhone shows offline unless the app is open or playing audio.
// No push wake-up in v1, so "Play on iPhone" needs the app open.

QueueItem {
  itemId: Guid              // one per queue entry, so the same track twice is two items
  trackId: Guid
  auto: bool                // added by autoplay ("More like this"); Up next lists hide these
  playlistId: Guid?         // the playlist it was queued from, for play logging; null for Play next from elsewhere
  track: SimpleTrackDto     // filled in by the server on the way out; players only send the ids above
}

PlaybackState {               // small: sent on every change and every ~10 s
  revision: long            // the server increments it on every change
  activeDeviceId: Guid?     // null: nothing is playing anywhere
  queueRevision: long       // stamped by the server, which ignores the value in ReportState;
                            // QueueChanged carries the new queue
  currentItemId: Guid?
  interlude: QueueItem?     // a track playing outside the queue ("More like this"); the queue resumes after it
  isPlaying: bool
  positionMs: int           // at updatedAt
  updatedAt: DateTimeOffset // server time; position now = positionMs + (now - updatedAt) while playing
  serverTime: DateTimeOffset // when the server sent this, to correct the client's clock
  shuffle: bool
  unshuffledOrder: Guid[]?  // item ids in their order before shuffling; null when shuffle is off
  repeat: Off | All | One
  autoplay: bool            // keep filling the queue with similar tracks when it runs out
  volume: double?           // 0–1, when the active device supports it
  context: { kind: Album | Playlist | Artist | Search | Tracks | Favorites | Discography | Other | None,
             id: Guid?, name: string? }    // for "Playing from …"; name for Other
}

PlaybackQueue {               // sent when the queue changes, in snapshots and in TakeOver
  queueRevision: long
  items: QueueItem[]        // with track details
}

PlaybackCommand              // one record with a kind and the fields that kind uses
  Play | Pause | Next | Previous
  Seek { positionMs }
  JumpTo { itemId }
  PlayTracks { trackIds[], startIndex, context }   // replace the queue ("play this album there")
  PlayNext { trackIds[] } | AddToQueue { trackIds[] }
  Remove { itemIds[] } | Move { itemId, afterItemId? }
  PlayInterlude { trackId }                     // play outside the queue, then carry on with it
  SetShuffle { on } | SetRepeat { mode } | SetAutoplay { on } | SetVolume { volume }   // volume 0–1

PlaybackProblem { deviceId, trackId?, reason: NotDownloaded | UnsupportedFormat | NotFound | NeedsUserGesture | Other, message }
// NeedsUserGesture: a browser tab nobody has clicked since it loaded can't start audio ("Click in the Coral tab")
```

Queue edits address items by `itemId`, not index, so two remotes editing at once never move the wrong entry.
Removing the playing item is refused (the player ignores it); unknown itemIds are ignored.

## Hub methods

Client → server:
- `Register(canPlay, supportsVolume) → PlaybackSnapshot { devices[], state, queue }` — on every (re)connect.
- `ReportState(PlaybackState)` — the active player, on every change (debounced while seeking) and every ~10 s
  while playing. The server ignores reports from devices that aren't active; any connection of the active
  device may report.
- `ReportQueue(QueueItem[] without track)` — the active player, when its queue changes.
- `DeclineTakeOver(reason)` — the transfer target can't start (e.g. NeedsUserGesture).
- `Command(PlaybackCommand, targetRevision?)` — from any device; routed to the active player. If the active player
  isn't online it fails with `NoActivePlayer`.
- `Transfer(deviceId, play: bool)` — "Play on X". Also "This iPhone": Transfer(own id).
- `ReportProblem(PlaybackProblem)` — the player couldn't play a track (it skips on its own).

Server → client:
- `DevicesChanged(devices[])`
- `StateChanged(PlaybackState)`
- `QueueChanged(PlaybackQueue)`
- `ExecuteCommand(PlaybackCommand)` — to the active player only.
- `TakeOver(PlaybackState, PlaybackQueue, play: bool)` — to the transfer target: load this queue, item and position, play if
  asked, then `ReportState` as the new active player.
- `Stop()` — to the previous active player after a transfer: stop without reporting.
- `TransferFailed(deviceId, reason)` and `Problem(PlaybackProblem)` — to every device of the user.

## Rules for the edge cases

- **A device with several connections** (browser tabs): ExecuteCommand, TakeOver and Stop go to every connection
  of the device; the tabs settle among themselves which one acts. Focus never moves playback between tabs. The
  device is online while any of its connections is.
- **The desktop app hosting the server** is an ordinary client of its own hub. If it quits, the server goes too:
  remotes lose their connection ("Coral isn't reachable"), not a device going offline.
- **Transfer:** nobody pauses the old player when a transfer starts: it keeps playing. The target becomes active
  when it sends its first `ReportState`; only then does the old player get `Stop()`. If the target doesn't report
  within 10 s, `TransferFailed(Timeout)`; after `DeclineTakeOver`, `TransferFailed` at once with its reason. Either
  way the old player was never interrupted, so there is nothing to resume.
- **Order of pushes:** for each user the server sends messages in order, and a `QueueChanged` always goes out before
  any `StateChanged` that refers to its items. So a remote never sees a currentItemId it doesn't have.
- **Becoming active by playing:** a device that starts playing on its own (the user taps play on it) reports
  state and becomes active; the previous player gets `Stop()`. Last one to play wins, like Spotify.
- **Active device goes offline:** 20 s of grace for a reconnect (phones switching networks). After that,
  `activeDeviceId` becomes null, but the last queue and position stay, so any device can "Play here" and resume.
  The grace is for lost connections. A page that closes tells the server (`POST /api/remote/leave`), so it leaves at
  once; see "As built".
- **Two remotes at once:** the server forwards commands in arrival order. Each `StateChanged` has a higher
  revision, and clients drop states older than the one they have. A command with `targetRevision` that is already
  stale for a position-relative action (Next, Previous, Seek) still applies; queue edits are safe through itemId.
- **A device can't play a track:** it skips the track and sends `ReportProblem` with that trackId. When nothing in
  a request can play (e.g. none of an album is downloaded), the player sends one problem for the whole request,
  with trackId null ("Nothing here is downloaded on <device>"), and stays stopped.
- **Scrobbling and history:** unchanged. The active player logs plays as today.

## REST additions

- `PATCH /api/devices/{id}` `{ name }`: rename one of the user's devices. Login stops overwriting a renamed name.

## Not in v1

Group playback (several devices at once), guests or other users' devices, and casting to non-Coral speakers.

## As built (2026-12-04)

- Hub `/hubs/playback` (Coral.Api/RemoteControl): `PlaybackHub`, and `PlaybackCoordinator`, which runs
  `PlaybackSessions` (Coral.Services/RemoteControl) one call at a time from a Channel and sends each call's
  messages before the next. State is in memory: a server restart forgets the queue (players re-report).
- Server -> client method names: `PlaybackHubMethods`. Refusals are hub errors whose message ends in a code:
  `NoActivePlayer`, `DeviceOffline`, `CannotPlay`, `NotRegistered`.
- Transfer with an empty queue (2026-12-05, for desktop W9): allowed. The target gets TakeOver with an empty queue and
  play false, and becomes the active player, idle, on its first ReportState. Commands sent while nothing is active
  but a transfer is pending go to the transfer target (after its TakeOver), so "Play on" from a device that can't
  play is: Transfer(target, false), then PlayTracks, with no wait in between.
- Commands that carry trackIds reach the player with `tracks` (SimpleTrackDto[], trackIds order, unknown ids left out).
- Devices: signed-in sessions only, most recently active first, with `lastActiveAt` (the device's last use of the
  server). `Tablet` isn't produced yet: sign-in doesn't say whether an iOS device is a phone or a tablet.
- REST: `GET /api/remote/snapshot` (devices, state, queue without a hub connection), `PATCH /api/devices/{id}`
  `{ name }` (empty: back to the system default), and `GET /api/remote/hub-types`, which only exists to put the
  hub's types into openapi.json.
- Leaving (2026-12-15, #244): on `pagehide` Coral.Web sends `POST /api/remote/leave` `{ connectionId }` with
  `navigator.sendBeacon`. The server drops that connection; if it was the device's last one and the device is the
  active player, playback ends at once (paused, queue kept) without the 20 s grace. If the same device registers
  again within the grace (a reload, a page back from the back/forward cache) and nothing else played meanwhile, it
  is the player again, paused. A page back from the back/forward cache registers again on `pageshow`.
  A connection that only drops (killed browser, lost network) keeps the grace. SignalR's server defaults stay
  (keep-alive 15 s, client timeout 30 s), so a silent client is noticed within 30 s, then gets the 20 s grace.
- Native clients pass the access token as `access_token` in the hub URL's query string; web uses its cookie.
