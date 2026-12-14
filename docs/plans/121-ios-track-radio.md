# 121: Track radio (iOS)

## Goal

Bring track radio (#97, server and Coral.Web, Round W21) to Coral.iOS with the same API and copy.
"Start radio" in a track's menu replaces the queue with `GET /api/tracks/{trackId}/radio` (the track, then up to
50 similar tracks, never two from the same album in a row), plays the track first and turns shuffle off.
Nothing is saved. No server change.

## What iOS has today

- `TrackMenuItems` (`Coral/UI/LibraryPages.swift:877`, R34TrackMenu) is the one system `Menu` for a track row:
  search, album, artist, playlist, Tracks, Favourites and More like this rows (in Now Playing and the Queue page)
  use it. The user's own Queue and Up next rows have no track menu at all.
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

1. **API**: add `RadioForTrack` to `openapi/openapi-generator-config.yaml`. The checked-in `Coral/API/Generated`
   doesn't match a regeneration from today's spec (other DTOs changed since, e.g. `AlbumDto.genres` became
   required), so only the generated `RadioForTrack` pieces (operation, client method, protocol requirement and
   overload) are added to it, taken verbatim from a run of the pinned generator on today's spec. A full
   regeneration is its own task.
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
   `dot.radiowaves.left.and.right`. Queue and Up next rows have no track menu on iOS, so they get no Start radio
   with no extra flag (as the web's `queueMenu` and #120's desktop rows). More like this rows keep it.
   Offline: #120's rule for both players (the user wants iOS and desktop the same, #98): a tap shows R24's banner
   (`app.toast`, `icloud.slash`) "You’re offline" / "You can start a radio when you’re back online.", with no
   request. This waits for the user's approval of that copy on #120; if it changes there, it changes here.
   Offline look: #119 owns the iOS offline look of `TrackMenuItems` items (it drew this menu first; #118/#120
   own the cross-player rule). This plan follows it: Start radio greyed to .4 and still tappable, as drawn on
   `R92TrackMenuRadioOffline`. If #119's look changes, this item changes with it.
   Open risk, not decided here: a system `Menu` item may only dim when disabled, and then it takes no tap. Before
   other code I check it on the simulator (a throwaway `Menu` with a label under `.foregroundStyle(.secondary)` /
   `.opacity(0.4)`, and one with `.disabled(true)`: does it dim, does the tap still run?) and send the result to
   #119 and #118. Their answer decides this item too.
   Online it runs `startRadio`. On failure the queue is unchanged and `app.queueNotice` shows
   `QueueNotice(artwork: track's cover, text: …)` with no Undo:
   - 404: "No similar tracks yet"
   - 503 or any other error: "Can’t start radio right now"
6. **Playing from** (`NowPlayingView`, board `R92NowPlayingRadio`): iOS had no Playing from line, so this adds
   one. While a radio plays, under Now Playing's Up next header: "Playing from <title> radio ›", footnote size in
   the cover's secondary colour, 44pt tap target. A radio has no page, so a tap closes Now Playing and opens the
   playing track's album (the same path as Go to Album). Other queues show no line, as today. VoiceOver:
   "Playing from <title> radio", button, hint "Opens the album". The title comes from `player.source`.
   While another device plays (R84), the hub's Other context carries no name and maps to no context, so the line
   doesn't show there, as the web shows no Playing from for Other.

Files: `openapi/openapi-generator-config.yaml`, `Coral/API/Generated/*`, `Coral/API/CoralAPI.swift`,
`Coral/Player/Player.swift`, `Coral/App/RemoteControl.swift`, `Coral/App/PlaybackHub.swift`,
`Coral/UI/LibraryPages.swift`, `Coral/UI/NowPlayingView.swift`, tests in `CoralTests/`.

## Boards (docs/design/ios/boards, 402×874, as task 105's R90 boards; round R92, since #119 has R91)

- `R92TrackMenuRadio.dc.html`, `R92TrackMenuRadioLight.dc.html`: R79SearchTrackMenu with "Start radio"
  after Add to queue.
- `R92TrackMenuRadioOffline.dc.html`, `R92TrackMenuRadioOfflineLight.dc.html`: the same menu offline; Start radio
  greyed (.4) and tappable, as #119 draws its item in this menu.
- `R92NowPlayingRadio.dc.html`, `R92NowPlayingRadioLight.dc.html`: Now Playing during a radio, with the
  "Playing from Dragonforce radio ›" line under Up next.
- `R92RadioOffline.dc.html`, `R92RadioOfflineLight.dc.html`: R24's banner "You’re offline" / "You can start a
  radio when you’re back online." (#120's copy).
- `R92RadioNoSimilar.dc.html`, `R92RadioNoSimilarLight.dc.html`: the R23 notice "No similar tracks yet" with
  the track's cover, no Undo, over the album page.
- `R92RadioUnavailable.dc.html`, `R92RadioUnavailableLight.dc.html`: the same with "Can’t start radio right now".
- Approved by the user (2026-12-14). The build adds them to `docs/design/approved-boards.txt` with that date.

### Board review notes for the build

- The glyphs on the boards are stand-ins. Use the real SF Symbols: the offline banner `icloud.slash` (as
  `ToastView` already does), Start radio `dot.radiowaves.left.and.right`, and the other menu items keep their
  existing symbols (rule final40: `text.line.first.and.arrowtriangle.forward`, `text.line.last.and.arrowtriangle.forward`,
  `text.badge.plus`, `arrow.down.to.line`, `heart`, the album glyph `menu-albums`, `person`).
- The open risk in step 5 still holds: if a system `Menu` item only dims when `.disabled`, follow #119's answer
  for the offline item.
- Build status: the item has `.opacity(0.4)` on its label offline. Not yet seen on the simulator (no server
  reachable from the simulator in the agent's sandbox), so whether a system menu honours it is still open; the
  check and #119's answer decide it.

## Tests

- `CoralTests`: `hubContext(.radio)` → `Other` with the seed id and no name; `HubContext` with an unknown
  kind ("Radio") decodes as `Other`; `startRadio` with a stub answer puts the seed first, shuffle off and the
  radio context (`Player.playRadio`, the part of `startRadio` after the fetch, driven as `PlayerQueueTests` does);
  an empty radio leaves the queue as it was.
- Build and unit tests with `kiruna-xcodebuild` on this task's simulator (`xcodegen generate` first).
- UI test `CoralUITests.testTrackRadio` (local, debug session like `testGuardianAlbumHero`): env
  CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN, CORAL_TEST_RADIO_TRACK (a track with similar tracks on other albums),
  CORAL_TEST_RADIO_NONE (one without: 404). It checks the 404 notice with the queue unchanged, Start radio right
  after Add to queue, the Playing from line and its tap to the album, with screenshots.
- Manual: a scratch Coral API on a free port with its own data folder (`CORAL_Paths__Data`), then in the
  simulator: Start radio from a search row and an album row (queue = seed + similar, shuffle off), a track with
  no embeddings (404 notice), the API without sound analysis (503 notice), offline (greyed, banner, no request), the Playing from line and its tap to the album,
  and no Start radio on Queue and Up next rows. Screenshots for the design check.

## Open questions (my defaults)

1. Also in Now Playing's More options? Default: no, the track menu only, as on the web (Find similar tracks
   is there already).
2. Offline: #120's copy ("You’re offline" / "You can start a radio when you’re back online.") and #119's look
   (greyed .4, tappable). Default: follow both; the simulator check goes to #119 and #118.
3. Glyph: `dot.radiowaves.left.and.right` (Apple's radio symbol). Default: this.
4. No loading indicator while the radio loads (the web has none); the request is one call.
5. Playing from: a new line on Now Playing under Up next, only while a radio plays (`R92NowPlayingRadio`).
   Default: this. The user can choose to skip it on iOS, or to show the line for every source.
6. Queue and Up next rows: no Start radio, as web and desktop. Default: this.
