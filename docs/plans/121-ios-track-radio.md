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
   This plan owns the 404 case: #119 (Recommend again drops the id locally on a 404) uses this
   `APIError.notFound` rather than adding its own. Whichever PR lands second rebases onto the other.
3. **Player**: `PlaybackContext.Kind` gains `.radio` (id = the seed track id). It never matches a page, so pages
   show Play while a radio plays, as on the web.
   `Player.startRadio(_ track: Track) async throws`: fetch the radio, then `shuffle = false` and
   `play(tracks:, at: 0, from: "<title> radio", context: .radio(track.id))`. An empty answer counts as 404.
4. **Hub**: `hubContext` sends `.radio` as `HubContext(kind: .Other, id: seedId)` with no name, as the web
   (`src/remote/context.ts`) and desktop (#120, which owns the hub mapping) do. Coming back, `Other` is no context, as today.
   `HubContextKind` gets a tolerant `init(from:)`: an unknown value decodes as `.Other`, so a future Radio kind
   (or any other) can't break hub messages.
5. **Track menu** (`TrackMenuItems`): "Start radio" after Add to queue, SF Symbol
   `dot.radiowaves.left.and.right`. `TrackMenuItems` gets a `inQueue` flag; the Queue and Up next rows
   (`QueueView`, Now Playing's Up next) set it and get no Start radio, as the web's `queueMenu` and #120's desktop
   rows. More like this rows keep it.
   Offline: #120's rule for both players (the user wants iOS and desktop the same, #98): the item is greyed and a
   tap shows R24's banner (`app.toast`, `icloud.slash`) "You’re offline" / "You can start a radio when you’re back
   online.", with no request. This waits for the user's approval of that copy on #120; if it changes there, it
   changes here. A system `Menu` can't dim an item and still take its tap: if `.foregroundStyle` on the label
   doesn't dim it, the item stays as the others and the tap shows the banner, as Download does in this menu today.
   Online it runs `startRadio`. On failure the queue is unchanged and `app.queueNotice` shows
   `QueueNotice(artwork: track's cover, text: …)` with no Undo:
   - 404: "No similar tracks yet"
   - 503 or any other error: "Can’t start radio right now"
6. **Playing from**: iOS shows no Playing from line anywhere, so by default this part is skipped: the source is
   "<title> radio" inside the app only, and nothing is drawn. See open question 5.

Files: `openapi/openapi-generator-config.yaml`, `Coral/API/Generated/*`, `Coral/API/CoralAPI.swift`,
`Coral/Player/Player.swift`, `Coral/App/RemoteControl.swift`, `Coral/App/PlaybackHub.swift`,
`Coral/UI/LibraryPages.swift`, tests in `CoralTests/`.

## Boards (docs/design/ios/boards, 402×874, as task 105's R90 boards; round R92, since #119 has R91)

- `R92TrackMenuRadio.dc.html`, `R92TrackMenuRadioLight.dc.html`: R79SearchTrackMenu with "Start radio"
  after Add to queue.
- `R92TrackMenuRadioOffline.dc.html`, `R92TrackMenuRadioOfflineLight.dc.html`: the same menu offline, Start radio
  greyed (.4).
- `R92RadioOffline.dc.html`, `R92RadioOfflineLight.dc.html`: R24's banner "You’re offline" / "You can start a
  radio when you’re back online." (#120's copy).
- `R92RadioNoSimilar.dc.html`, `R92RadioNoSimilarLight.dc.html`: the R23 notice "No similar tracks yet" with
  the track's cover, no Undo, over the album page.
- `R92RadioUnavailable.dc.html`, `R92RadioUnavailableLight.dc.html`: the same with "Can’t start radio right now".
- No Playing from board: iOS shows no Playing from.
- They go into `docs/design/approved-boards.txt` only once the user approves them (that file's rule).
- Not rendered yet: `kiruna-render` (Chrome) can't start inside this sandbox. To check on the next step.

## Tests

- `CoralTests`: `hubContext(.radio)` → `Other` with the seed id and no name; `HubContext` with an unknown
  kind ("Radio") decodes as `Other`; `startRadio` with a stub answer puts the seed first, shuffle off and the
  radio context (if the Player can be driven without mpv in tests, as `PlayerQueueTests` does; else the
  mapping tests only).
- Build and unit tests with `kiruna-xcodebuild` on this task's simulator (`xcodegen generate` first).
- Manual: a scratch Coral API on a free port with its own data folder (`CORAL_Paths__Data`), then in the
  simulator: Start radio from a search row and an album row (queue = seed + similar, shuffle off), a track with
  no embeddings (404 notice), the API without sound analysis (503 notice), offline (greyed, banner, no request),
  and no Start radio on Queue and Up next rows. Screenshots for the design check.

## Open questions (my defaults)

1. Also in Now Playing's More options? Default: no, the track menu only, as on the web (Find similar tracks
   is there already).
2. Offline: #120's rule (greyed, "You’re offline" / "You can start a radio when you’re back online."). Default:
   take it as #120 gets it approved.
3. Glyph: `dot.radiowaves.left.and.right` (Apple's radio symbol). Default: this.
4. No loading indicator while the radio loads (the web has none); the request is one call.
5. Playing from "<title> radio", with a tap opening the playing track's album: iOS has no Playing from line.
   Skip it on iOS, or show the source somewhere such as Now Playing (a new line, which needs its own board)?
   Default: skip it.
6. Queue and Up next rows: no Start radio, as web and desktop. Default: this.
