# Remote control ("Play on") — API contract, draft 1

Requested by the user on 2026-12-04 ("You may re-introduce the concept of remote control again"), relayed by the
iOS Design Agent. Builds on `remote-playback-system.md` (one active player, many controllers, SignalR), updated
for accounts, native apps and generated clients.

## Model

- **Per user.** Every signed-in client is a *device*: the same Device as its sign-in session (deviceId from the
  token). A user only sees and controls their own devices.
- **One active player per user.** The device playing audio owns the playback state and reports it. Every other
  device of that user is a remote: it shows that state and sends commands.
- **The server relays.** It keeps the last state, stamps it, broadcasts it to the user's devices, and routes
  commands to the active player. It doesn't play anything itself.

## Transport

SignalR hub at `/hubs/playback`, signed in like the REST API (cookie for web, `access_token` query string for
native WebSockets). Methods and payloads are typed records (no untyped JSON), so the Swift and C# clients can be
written against them. The hub's DTOs are also listed in openapi.json (via a schema-only endpoint) so the
generated clients get the types.

## Types

```
PlaybackDevice {
  id: Guid                  // the sign-in Device id
  name: string              // "Jacob's iPhone"; rename via the existing sessions settings
  kind: Phone | Tablet | Desktop | Web
  isOnline: bool            // has a hub connection now
  isActive: bool            // the active player
  canPlay: bool             // false for remote-only clients
  supportsVolume: bool      // iOS: false (apps can't set the system volume)
}

QueueItem {
  itemId: Guid              // one per queue entry, so the same track twice is two items
  trackId: Guid
}

PlaybackState {
  revision: long            // the server increments it on every change
  activeDeviceId: Guid?     // null: nothing is playing anywhere
  queue: QueueItem[]
  currentItemId: Guid?
  isPlaying: bool
  positionMs: int           // at updatedAt
  updatedAt: DateTimeOffset // server time; position now = positionMs + (now - updatedAt) while playing
  serverTime: DateTimeOffset // when the server sent this, to correct the client's clock
  shuffle: bool
  repeat: Off | All | One
  volume: double?           // 0–1, when the active device supports it
  context: { kind: Album | Playlist | Artist | Search | None, id: Guid? }  // for "Playing from …"
}

PlaybackCommand              // one record with a kind and the fields that kind uses
  Play | Pause | Next | Previous
  Seek { positionMs }
  JumpTo { itemId }
  PlayTracks { trackIds[], startIndex, context }   // replace the queue ("play this album there")
  PlayNext { trackIds[] } | AddToQueue { trackIds[] }
  Remove { itemIds[] } | Move { itemId, afterItemId? }
  SetShuffle { on } | SetRepeat { mode } | SetVolume { volume }

PlaybackProblem { deviceId, trackId?, reason: NotDownloaded | UnsupportedFormat | NotFound | Other, message }
```

Queue edits address items by `itemId`, not index, so two remotes editing at once never move the wrong entry.

## Hub methods

Client → server:
- `Register(canPlay, supportsVolume) → PlaybackSnapshot { devices[], state }` — on every (re)connect.
- `ReportState(PlaybackState)` — the active player, on every change (debounced while seeking) and every ~10 s
  while playing. The server ignores reports from devices that aren't active.
- `Command(PlaybackCommand, targetRevision?)` — from any device; routed to the active player. If the active player
  isn't online it fails with `NoActivePlayer`.
- `Transfer(deviceId, play: bool)` — "Play on X". Also "This iPhone": Transfer(own id).
- `ReportProblem(PlaybackProblem)` — the player couldn't play a track (it skips on its own).

Server → client:
- `DevicesChanged(devices[])`
- `StateChanged(PlaybackState)`
- `ExecuteCommand(PlaybackCommand)` — to the active player only.
- `TakeOver(PlaybackState, play: bool)` — to the transfer target: load this queue, item and position, play if
  asked, then `ReportState` as the new active player.
- `Stop()` — to the previous active player after a transfer: stop without reporting.
- `TransferFailed(deviceId, reason)` and `Problem(PlaybackProblem)` — to every device of the user.

## Rules for the edge cases

- **Transfer:** the server marks the target active as soon as it reports state. If it doesn't within 10 s,
  `TransferFailed(Timeout)`, and the old player (only paused, not stopped, until then) stays active.
- **Becoming active by playing:** a device that starts playing on its own (the user taps play on it) reports
  state and becomes active; the previous player gets `Stop()`. Last one to play wins, like Spotify.
- **Active device goes offline:** 20 s of grace for a reconnect (phones switching networks). After that,
  `activeDeviceId` becomes null, but the last queue and position stay, so any device can "Play here" and resume.
- **Two remotes at once:** the server forwards commands in arrival order. Each `StateChanged` has a higher
  revision, and clients drop states older than the one they have. A command with `targetRevision` that is already
  stale for a position-relative action (Next, Previous, Seek) still applies; queue edits are safe through itemId.
- **A device can't play a track:** it skips the track, then sends `ReportProblem`. Every remote shows it.
- **Scrobbling and history:** unchanged. The active player logs plays as today.

## Not in draft 1

Group playback (several devices at once), guests or other users' devices, and casting to non-Coral speakers.
