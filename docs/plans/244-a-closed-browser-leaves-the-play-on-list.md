# 244. A closed browser leaves the Play on list right away

## Goal
When a Coral.Web tab closes, its browser stops being the Play on player and leaves the device list within about a
second. A reload, a short network loss and a page that comes back from the back/forward cache keep working as today.
No waits in tests or agent instructions. No UI change.

## What I measured (the `coral` service, main's code, Vite proxy, a SignalR watcher client)
| Case | Device shown offline | Still the active player (pill, remote mode) |
| --- | --- | --- |
| Not playing, page navigated away (pagehide runs) | 20 ms | — |
| Not playing, kiruna-browse run ends (no pagehide) | 20 ms | — |
| Playing, page navigated away (pagehide runs) | 30 ms | 20.5 s |
| Playing, kiruna-browse run ends (no pagehide) | 20 ms | 20.3 s |
| Client frozen, socket left open (SIGSTOP) | 26.8 s | +20 s more if it was the player |

Why it stays:
- **A closed socket**: `PlaybackHub.OnDisconnectedAsync` → `PlaybackSessions.Disconnect` drops the device from the
  online list at once. If it was the active player it stays active for `OfflineGrace` (20 s, plus up to 1 s for the
  coordinator's tick). So a new page sees `activeDeviceId` = the closed browser: remote mode, and the pill names it.
- **A socket nobody closes** (frozen or vanished client, or a host that keeps the connection open): SignalR's server
  defaults apply, `KeepAliveInterval` 15 s and `ClientTimeoutInterval` 30 s (`AddSignalR()` in `CoralServer.cs` sets
  neither). The device stays online for up to 30 s after its last message, then the 20 s grace starts. The "25 to
  30 s, and the menu still shows it" in #229 fits this case: that page's socket stayed open after the run.
- **Coral.Web on pagehide** only clears its "answers TakeOver" mark in localStorage. It tells the server nothing.
- **kiruna-browse** ends a run without closing the page: a `pagehide` sendBeacon set up in the page never arrived at
  run end, and it arrived at once on a normal navigation. That is a fix in kiruna (close the page, so pagehide runs),
  not part of this task. With that fix and this task, a run leaves the list at once.

## What changes
### Server
- `PlaybackSessions.Leave(userId, deviceId, connectionId, now)`: the page says it is going away.
  - It removes that connection, as `Disconnect` does. A later `Disconnect` for it does nothing.
  - When the device has no other connection (no other tab) and is the active player, playback ends now, as the grace
    expiry in `Tick` does today: `activeDeviceId` null, paused at the position of now, queue kept. `DevicesChanged`
    and `StateChanged` go out at once.
  - When `Disconnect` came first (the device is offline and in its grace), it ends the grace now.
  - When the device has other connections, or the connection is unknown and the device is online again (a reload
    that already registered), nothing changes.
  - It remembers which device left and when.
- `Register`: the device that left registers again within `OfflineGrace`, and no device has become active since →
  it is the active player again (paused, same queue and position). This keeps a reload and a back/forward-cache
  return as today: the page's `adoptOrphanedPlayback` picks the queue up, paused.
- The end-of-playback code in `Tick` moves to one helper that `Tick` and `Leave` share.
- `POST /api/remote/leave` in `RemoteControlController`, body `{ connectionId }`, answers 204. For
  `navigator.sendBeacon`, which sends the web cookie and works while a page closes. The user and device come from
  the sign-in, so a connection id of another user's device is never found.
- `OfflineGrace` (20 s) and SignalR's 15 s / 30 s stay. See "Killed browser" below.
- Rebuild writes `openapi.json`; `bun generate-client` updates `src/api/schema.d.ts`.

### Coral.Web
- New `src/remote/pageLifecycle.ts`, with no Jotai, DOM or API client imports, so the bun test runner can load it.
  It takes what it needs as arguments:
  - `onPageHide({ connectionId, connected, sendBeacon })`: when connected and there is a connection id, sends
    `/api/remote/leave` with `{ connectionId }` as JSON through the given `sendBeacon`. Otherwise it sends nothing.
  - `onPageShow({ persisted, register })`: on `persisted` (back from the back/forward cache) it calls `register()`,
    since the server dropped this connection. Otherwise it does nothing; a fresh load registers as today.
- `src/remote/hub.ts` only wires it up: its `pagehide` listener (every tab, `persisted` or not) calls `onPageHide`
  with the hub's `connectionId`, its state and `navigator.sendBeacon`; a new `pageshow` listener calls `onPageShow`
  with `register`. If the socket closed meanwhile, the automatic reconnect registers as today.
- The existing localStorage handling on pagehide stays.

### Docs
- `docs/plans/remote-control-api.md`, "Active device goes offline": add that a page that closes tells the server, so
  it leaves at once; the 20 s grace is for lost connections.

## Killed browser: the time limit
- Socket closed by the OS (process killed): offline at once, active player for 20 s more.
- Socket left open (frozen, network gone): offline after up to 30 s, then 20 s of grace: up to about 51 s.
- Shorter is not clearly safe, so it stays:
  - `ClientTimeoutInterval` must be at least twice the clients' ping interval. Web, iOS and desktop clients ping every
    15 s (SignalR's default), and installed iOS apps can't change at once. A lower server value drops idle clients.
  - The 20 s grace is for phones that switch networks. The web client's reconnect tries at 1, 2, 4, 8 s (15 s in
    total before its 5th try). A shorter grace drops phones that are only changing networks.

## Files
- `src/lib/Coral.Services/RemoteControl/PlaybackSessions.cs`
- `src/server/Coral.Api/Controllers/RemoteControlController.cs`
- `src/server/Coral.Api/openapi.json` (build output), `src/clients/Coral.Web/src/api/schema.d.ts` (generated)
- `src/clients/Coral.Web/src/remote/pageLifecycle.ts` (new), `src/clients/Coral.Web/src/remote/hub.ts`
- `tests/clients/Coral.Web.Tests/pageLifecycle.test.ts` (new)
- `tests/lib/Coral.Services.Tests/PlaybackSessionsTests.cs`
- `tests/lib/Coral.Api.Tests/` (a controller test, if the coordinator can run there with a fake hub context)
- `docs/plans/remote-control-api.md`

## Tests
Server, `PlaybackSessionsTests` (every call takes `now`, so the clock is the test's):
- The active player's only connection leaves: `StateChanged` with no active device and `DevicesChanged` with it
  offline, in the same call; position as of the leave time.
- Leave after Disconnect ends the grace at once; a later `Tick` sends nothing more.
- Disconnect after Leave sends nothing.
- One of two tabs leaves: the device stays online and active.
- A Leave with an unknown connection, after the device registered again: nothing changes.
- The device that left registers again at T+5 s: active again, paused, same queue and position.
- It registers again at T+20 s, or after another device played: not active.
- A device that isn't the player leaves: it goes offline; the player is unchanged.
- Controller: `POST /api/remote/leave` answers 204 and runs Leave for the signed-in user's device.

Web, also end to end with kiruna-browse against my own scratch server (my branch's API, `bun dev` with `CORAL_API`) and the
watcher client, by events, with no sleeps:
- Play, then open another page in the tab: the watcher gets "no active device" and the device offline within 1 s.
- Play, then reload: the device is active again and the queue is shown, paused.
- A page that is not the player closes while the player tab stays: playback is unchanged.
- `bunx eslint .`, `bun run test`, `dotnet test` for the two test projects.

Web, `tests/clients/Coral.Web.Tests/pageLifecycle.test.ts` (`bun run test` in src/clients/Coral.Web), with a
fake `sendBeacon` and `register`:
- pagehide while connected: one beacon to `/api/remote/leave` with the connection id in the body.
- pagehide while disconnected, or with no connection id: no beacon.
- pageshow with `persisted`: `register` runs once. Without `persisted`: it does not run.
Time plays no part on the web side, so these tests need no clock.

## Copy
No new or changed copy. No new log lines.

## Open questions
- During a reload of the player, other devices briefly see no player (the "went offline" strip with Play here) until
  the page registers again, about a second. Today they see the player as still playing. I take this as fine.
- Coral.Desktop and Coral.iOS could call the same Leave when they quit. Not in this task.
- The 30 s / 20 s limits for a vanished client stay, for the reasons above.
