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
- iOS has no "Playing from" line on screen. The source name (`player.source`) only goes to the hub as `Other`'s name.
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
   Offline: #120's rule for both players (the user wants iOS and desktop the same, #98): a tap shows R24's banner
   (`app.toast`, `icloud.slash`) "You’re offline" / "You can start a radio when you’re back online.", with no
   request. This waits for the user's approval of that copy on #120; if it changes there, it changes here.
   One difference from desktop, drawn on `R92TrackMenuRadioOffline`: the item is not greyed. A system `Menu` item
   (a `UIMenu` action) can only be dimmed by disabling it, and a disabled item takes no tap (HIG: disabled menu
   items are dimmed and unavailable). So it looks like the other items and its tap shows the banner, as Download
   in this same menu does offline today. The user approves or changes this with the boards.
   **Shared rule for offline items in `TrackMenuItems`**: this plan owns it, and #119's offline item in the same
   menu follows it, so both look and act alike. Whatever the user decides on these boards applies to both.
   First step of the build, before any other code: check it on the simulator, not from memory. A throwaway
   `Menu` with an item whose label has `.foregroundStyle(.secondary)` / `.opacity(0.4)`, and one with
   `.disabled(true)`: does the label dim, and does the tap still run? If an enabled item can be dimmed, the rule
   becomes "dimmed (.4) and tappable" (as #120 and #119 draw it) and I redraw `R92TrackMenuRadioOffline` to
   match; if not, it stays undimmed as drawn. The result goes into this plan and to #119 either way.
   Online it runs `startRadio`. On failure the queue is unchanged and `app.queueNotice` shows
   `QueueNotice(artwork: track's cover, text: …)` with no Undo:
   - 404: "No similar tracks yet"
   - 503 or any other error: "Can’t start radio right now"
6. **Playing from** (`NowPlayingView`, board `R92NowPlayingRadio`): iOS had no Playing from line, so this adds
   one. While a radio plays, under Now Playing's Up next header: "Playing from <title> radio ›", footnote size in
   the cover's secondary colour, 44pt tap target. A radio has no page, so a tap closes Now Playing and opens the
   playing track's album (the same path as Go to Album). Other queues show no line, as today. VoiceOver:
   "Playing from <title> radio", button, hint "Opens the album". The title comes from `player.source`.

Files: `openapi/openapi-generator-config.yaml`, `Coral/API/Generated/*`, `Coral/API/CoralAPI.swift`,
`Coral/Player/Player.swift`, `Coral/App/RemoteControl.swift`, `Coral/App/PlaybackHub.swift`,
`Coral/UI/LibraryPages.swift`, `Coral/UI/NowPlayingView.swift`, `Coral/UI/QueueView.swift`, tests in `CoralTests/`.

## Boards (docs/design/ios/boards, 402×874, as task 105's R90 boards; round R92, since #119 has R91)

- `R92TrackMenuRadio.dc.html`, `R92TrackMenuRadioLight.dc.html`: R79SearchTrackMenu with "Start radio"
  after Add to queue.
- `R92TrackMenuRadioOffline.dc.html`, `R92TrackMenuRadioOfflineLight.dc.html`: the same menu offline; Start radio
  looks like the other items (a system menu item can't be dimmed and still take a tap).
- `R92NowPlayingRadio.dc.html`, `R92NowPlayingRadioLight.dc.html`: Now Playing during a radio, with the
  "Playing from Dragonforce radio ›" line under Up next.
- `R92RadioOffline.dc.html`, `R92RadioOfflineLight.dc.html`: R24's banner "You’re offline" / "You can start a
  radio when you’re back online." (#120's copy).
- `R92RadioNoSimilar.dc.html`, `R92RadioNoSimilarLight.dc.html`: the R23 notice "No similar tracks yet" with
  the track's cover, no Undo, over the album page.
- `R92RadioUnavailable.dc.html`, `R92RadioUnavailableLight.dc.html`: the same with "Can’t start radio right now".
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
  no embeddings (404 notice), the API without sound analysis (503 notice), offline (banner, no request), the Playing from line and its tap to the album,
  and no Start radio on Queue and Up next rows. Screenshots for the design check.

## Open questions (my defaults)

1. Also in Now Playing's More options? Default: no, the track menu only, as on the web (Find similar tracks
   is there already).
2. Offline: #120's copy ("You’re offline" / "You can start a radio when you’re back online."), with the item not
   greyed on iOS (see step 5). Default: this. The other choice is a disabled, dimmed item with no tap and no banner.
3. Glyph: `dot.radiowaves.left.and.right` (Apple's radio symbol). Default: this.
4. No loading indicator while the radio loads (the web has none); the request is one call.
5. Playing from: a new line on Now Playing under Up next, only while a radio plays (`R92NowPlayingRadio`).
   Default: this. The user can choose to skip it on iOS, or to show the line for every source.
6. Queue and Up next rows: no Start radio, as web and desktop. Default: this.
