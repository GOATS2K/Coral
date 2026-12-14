# 121: Track radio (iOS)

## Goal

Bring track radio (#97, server and Coral.Web, Round W21) to Coral.iOS with the same API and copy.
"Start radio" in a track's menu replaces the queue with `GET /api/tracks/{trackId}/radio` (the track, then up to
50 similar tracks, never two from the same album in a row), plays the track first and turns shuffle off.
Nothing is saved. No server change.

## What iOS has today

- `TrackMenuItems` (`Coral/UI/LibraryPages.swift:877`, R34TrackMenu) is the one system `Menu` for a track row:
  search, album, artist, playlist, Tracks, Favourites, Queue and More like this rows all use it.
  Now Playing's More options (`MoreOptionsMenu`, R86NowPlayingMenu) is a separate custom menu.
- `Player.play(tracks:at:from:context:)` replaces the queue; it reshuffles when `shuffle` is on. While another
  device plays (R84), it sends `PlayTracks` with a `HubContext` instead.
- `PlaybackContext` (`Coral/Player/Player.swift:18`) has album, playlist, artist (R68 Play→Pause on pages).
  `Player.hubContext` (`Coral/App/RemoteControl.swift:26`) maps it to the hub; anything else goes as `Other`
  with the source name.
- iOS has no "Playing from" line on screen. The source name (`player.source`) only goes to the hub.
- `QueueNotice` / `QueueNoticeView` (R23PlayingNextAdded): the glass pill with the track's round cover,
  a line, and Undo only when there is something to undo. 4 s, VoiceOver announces it.
- The API middleware (`Coral/API/CoralAPI.swift:182`) turns every non-2xx answer into `APIError.server(message)`,
  so the status code is lost. The radio needs to tell 404 from the rest.
- `HubContextKind` (`Coral/App/PlaybackHub.swift:8`) is a strict `String` enum: an unknown kind from the server
  fails the whole hub message.
- `RadioForTrack` is already in `src/server/Coral.Api/openapi.json`, but not in the iOS generator's filter.

## Changes (src/clients/Coral.iOS)

1. **API**: add `RadioForTrack` to `openapi/openapi-generator-config.yaml` and run `scripts/generate-client.sh`
   (regenerates `Coral/API/Generated`).
2. **404**: `APIError` gains `case notFound(String)` (same text as `.server`); the middleware throws it on 404.
   Nobody matches `.server` today (checked), so other calls behave the same.
3. **Player**: `PlaybackContext.Kind` gains `.radio` (id = the seed track id). It never matches a page, so pages
   show Play while a radio plays, as on the web.
   `Player.startRadio(_ track: Track) async throws`: fetch the radio, then `shuffle = false` and
   `play(tracks:, at: 0, from: "<title> radio", context: .radio(track.id))`. An empty answer counts as 404.
4. **Hub**: `hubContext` sends `.radio` as `HubContext(kind: .Other, id: seedId, name: "<title> radio")`.
   Coming back, `Other` is no context and its name is the source, as today.
   `HubContextKind` gets a tolerant `init(from:)`: an unknown value decodes as `.Other`, so a future Radio kind
   (or any other) can't break hub messages.
5. **Track menu** (`TrackMenuItems`): "Start radio" after Add to queue, SF Symbol
   `dot.radiowaves.left.and.right`. On tap: offline (R82) shows the "Can’t start radio right now" notice at once
   without a request; else it runs `startRadio`. On failure the queue is unchanged and `app.queueNotice` shows
   `QueueNotice(artwork: track's cover, text: …)` with no Undo:
   - 404: "No similar tracks yet"
   - 503 or any other error: "Can’t start radio right now"
6. **Playing from**: the source is "<title> radio" (hub and Play on). iOS has no Playing from on screen, so
   there is nothing to tap and nothing to draw. If one comes later, a radio opens the playing track's album.

Files: `openapi/openapi-generator-config.yaml`, `Coral/API/Generated/*`, `Coral/API/CoralAPI.swift`,
`Coral/Player/Player.swift`, `Coral/App/RemoteControl.swift`, `Coral/App/PlaybackHub.swift`,
`Coral/UI/LibraryPages.swift`, tests in `CoralTests/`.

## Boards (docs/design/ios/boards, 402×874, as task 105's R90 boards)

- `R91TrackMenuRadio.dc.html`, `R91TrackMenuRadioLight.dc.html`: R79SearchTrackMenu with "Start radio"
  after Add to queue.
- `R91RadioNoSimilar.dc.html`, `R91RadioNoSimilarLight.dc.html`: the R23 notice "No similar tracks yet" with
  the track's cover, no Undo, over the album page.
- `R91RadioUnavailable.dc.html`, `R91RadioUnavailableLight.dc.html`: the same with "Can’t start radio right now".
- No Playing from board: iOS shows no Playing from.
- They go into `docs/design/approved-boards.txt` only once the user approves them (that file's rule).
- Not rendered yet: `kiruna-render` (Chrome) can't start inside this sandbox. To check on the next step.

## Tests

- `CoralTests`: `hubContext(.radio)` → `Other` with the seed id and "<title> radio"; `HubContext` with an unknown
  kind ("Radio") decodes as `Other`; `startRadio` with a stub answer puts the seed first, shuffle off and the
  radio context (if the Player can be driven without mpv in tests, as `PlayerQueueTests` does; else the
  mapping tests only).
- Build and unit tests with `kiruna-xcodebuild` on this task's simulator (`xcodegen generate` first).
- Manual: a scratch Coral API on a free port with its own data folder (`CORAL_Paths__Data`), then in the
  simulator: Start radio from a search row and an album row (queue = seed + similar, shuffle off), a track with
  no embeddings (404 notice), and the API without sound analysis (503 notice). Screenshots for the design check.

## Open questions (my defaults)

1. Also in Now Playing's More options? Default: no, the track menu only, as on the web (Find similar tracks
   is there already).
2. Offline: the item stays in the menu and shows "Can’t start radio right now" without a request. The other
   choice is greying it (.4) like Download in Now Playing. Default: the notice.
3. Glyph: `dot.radiowaves.left.and.right` (Apple's radio symbol). Default: this.
4. No loading indicator while the radio loads (the web has none); the request is one call.
