# 97: Track radio (web)

## Goal

"Start radio" in a track's menu replaces the queue with a radio queue for that track and starts playing it:
the track first, then up to 50 similar tracks. No track twice, and never two tracks from the same album in a row.
The queue is ephemeral: it is never saved as a playlist. Server and Coral.Web only; Desktop and iOS come later.

## What the server has today

`GET /api/tracks/{trackId}/recommendations` (`TracksController.RecommendationsForTrack` →
`LibraryService.GetRecommendationsForTrack`) returns up to ~100 neighbours (DuckDB, max distance 0.2) in
similarity order. It already leaves out the seed, the seed's own album and repeats of the same song on other
releases. It does **not** put the seed first, cap at 50, or keep two tracks from the same album apart. So it is
not quite enough. More like this (`player/engine.ts`) uses it, so I won't change what it returns.

## Changes

### Server
- `LibraryService.GetRadioForTrack(Guid trackId, int limit = 50)`: the seed (`SimpleTrackDto`), then
  `GetRecommendationsForTrack(trackId)` reordered greedily: take the most similar track whose album differs from
  the previous one; stop at `limit`. A track that can't be placed without breaking the album rule is dropped.
  Favourites are already mapped by the reused method; map the seed too.
- `GET /api/tracks/{trackId}/radio` in `TracksController` → `List<SimpleTrackDto>`.
  404 `ApiError("No recommendations for this track.")` when the seed is missing or nothing is similar.
  503 when embeddings are unavailable comes from the existing `EmbeddingsUnavailableFilter`.
- Nothing is stored. No migration.
- Rebuild to refresh `src/server/Coral.Api/openapi.json`, then `bun generate-client`.

### Web (src/clients/Coral.Web)
- `state/atoms.ts`: `PlaybackContext.kind` gains `'radio'` (id = seed track id) and an optional `name` (seed title).
- `lib/menus.tsx`: `trackMenu` gets "Start radio" (radio glyph, new `I.Radio` in `ui/icons`) after Add to queue.
  It fetches `/api/tracks/{id}/radio` and calls `engine.playTracks(tracks, 0, { kind: 'radio', id, name }, false)`,
  so shuffle is off and the seed plays first. If it fails, the queue stays as it was and the W4 toast shows the track's cover, no action, 4 s: on 404 "No similar tracks yet"; on 503 (embeddings unavailable) or any other error "Can’t start radio right now". Boards `WebRadioNoSimilar` and `WebRadioUnavailable`.
- `lib/playingFrom.ts`: `radio` → name `"<seed title> radio"`; the title link opens the playing track's album
  (a radio has no page). The tooltip then reads "Playing from <seed title> radio".
- `remote/context.ts`: the hub has no Radio kind, and adding one would break Desktop and iOS, whose JSON enums
  reject unknown values. So `radio` goes to the hub as `Other` (id = seed). A remote viewer shows no
  "Playing from" for it, the same as today for `Other`.
- Album, playlist and artist pages show Play (not Pause) while a radio plays, because the context is the radio.

## Boards (docs/design/web/boards)

- `WebTrackMenuRadio.dc.html`, `WebTrackMenuRadioLight.dc.html`: the W4 track menu with "Start radio" highlighted
  after Add to queue (copied from `WebTrackMenu`).
- `WebPlayingFromRadio.dc.html`, `WebPlayingFromRadioLight.dc.html`: the player bar title tooltip
  "Playing from Lil Souljah (feat. Slay) radio"; the album page behind shows Play, not Pause
  (copied from `WebPlayerBarTitleHover`).
- `WebRadioNoSimilar.dc.html`, `WebRadioUnavailable.dc.html` and their Light variants: the toast when a radio can't
  start (404 and 503), copied from `WebQueueToast` without Undo.
- Listed in `docs/design/web/README.md` under "Round W21: track radio". Task #98 keeps W20.

## Tests

- `tests/lib/Coral.Services.Tests/LibraryServiceTests.cs`, with the `IEmbeddingService` substitute as in
  `GetRecommendationsForTrack_LeavesOutTheSeedsReleaseAndRepeatsOfTheSameSong`:
  - seed first, no duplicates, at most 50 (61 neighbours in → 51 out);
  - no two neighbours in a row share an album (neighbours sorted so three from one album come first);
  - empty list when nothing is similar, and when the seed doesn't exist.
- `dotnet test tests/lib/Coral.Services.Tests`.
- Web: `bun generate-client`, then `bunx eslint .` in src/clients/Coral.Web.
- Manual: scratch server on a free port with its own data folder, `CORAL_API` pointed at it, start a radio from
  a row and check the queue and the tooltip.

## Open questions (my defaults)

1. Copy: "Start radio" and "Playing from <title> radio". Default: these.
2. Also put "Start radio" in the player bar ··· (W12) and the queue row menu? Default: no, track menu only (rows,
   right-click, Shift+F10, the narrow ··· menu all use `trackMenu`).
3. Radio over Play on: sent to the other device as `Other`. A real `Radio` hub kind waits until Desktop and iOS
   decode unknown kinds safely.
4. Under 50 similar tracks (max distance 0.2) gives a shorter radio. Default: accept it; autoplay (More like this)
   carries on after the queue ends.
