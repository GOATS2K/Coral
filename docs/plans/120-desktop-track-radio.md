# 120: Desktop: track radio

## Goal

Bring track radio (#97, merged for server and Coral.Web) to Coral.Desktop with the same API and copy. "Start radio"
in a track's menu replaces the queue with the track and up to 50 similar tracks, plays the track first and turns
shuffle off. The radio is never saved. No server change: `GET /api/tracks/{trackId}/radio` (operation
`RadioForTrack`) is already in `openapi.json`.

## Behaviour (same as web, Round W21)

- **Track menu:** "Start radio" (radio glyph) right after Add to queue. On a queue row, which has no Add to queue,
  it comes after Play next. This is the menu for right-click, Shift+F10 and press-and-hold on every track row (album,
  playlist, search, favourites, Up next, Queue). The player bar ··· (W12) doesn't get it, the same as on web. It is hidden while offline (W7).
- **Start:** `GET api/tracks/{id}/radio`. Then shuffle goes off and the list is played from index 0 with a new
  `PlaybackContextKind.Radio` context (id = the track, name = its title). With Play on another device, the same goes
  to that device (`SetShuffle` off, then `PlayTracks`).
- **Fails:** the queue doesn't change. The W4 toast shows the track's cover with no Undo, for 4 seconds. On 404 it
  reads "No similar tracks yet". On 503 or any other error it reads "Can’t start radio right now". An empty 200
  counts as 404. If the server can't be reached, the app also goes offline as usual (`Failed(e)`).
- **Playing from:** the player bar title tooltip reads "Playing from <title> radio". A radio has no page, so
  clicking the title opens the playing track's album. Album and playlist pages show Play, not Pause, during a radio
  because the context is Radio. This happens on its own.
- **Playback hub:** the hub has no Radio kind. `Player.Hub` sends Radio as `Other` with the seed's id and no name,
  as web does. `FromHub` keeps mapping a nameless `Other` to null, so a radio started on another device shows no
  "Playing from" here. That is the same as web.
- **Unknown hub kinds:** `HubContextKind` uses `JsonStringEnumConverter`, which throws on a value it doesn't know.
  The whole hub message (StateChanged, ExecuteCommand) would then be lost. A small tolerant converter reads unknown
  kinds as `Other`, so a future `Radio` kind on the server can't break Desktop.

## Files

- `src/clients/Coral.Desktop/Api/CoralApi.cs`: `RadioForTrack(Guid id, ct)` on `ICoralApi` and `CoralApi`.
- `src/clients/Coral.Desktop/Api/RemoteModels.cs`: a tolerant `HubContextKindConverter` on `HubContextKind`. It
  writes names as today and reads unknown names as `Other`.
- `src/clients/Coral.Desktop/Playback/Player.cs`: `PlaybackContextKind.Radio`. `Hub()` maps Radio to
  `Other(seedId)`, and `FromHub` doesn't change.
- `src/clients/Coral.Desktop/ViewModels/Menus.cs`: the "Start radio" entry in `TrackMenu`. Also a `StartRadio(track)`
  action that sets shuffle off and plays, or shows the toast. In `PlayingFromPlace`, Radio gives
  `new($"{name} radio", open the playing track's album)`.
- `src/clients/Coral.Desktop/Theme/Icons.cs`: `Radio`, the same path as web's `I.Radio`.
- `tests/clients/Coral.Desktop.Tests/Fakes.cs`: a default `RadioForTrack` stub.
- `tests/clients/Coral.Desktop.Tests/TrackRadioTests.cs`: new tests (below).

## Boards (docs/design/web/boards)

Copied from `AvaTrackMenu` / `AvaTrackMenuLight` at the same size (1520×980, macOS window). The rows have no
hover ···, following the rule "Track rows lose the ···".
- `AvaTrackMenuRadio.dc.html`, `AvaTrackMenuRadioLight.dc.html`: the right-click menu with "Start radio"
  highlighted after Add to queue.
- `AvaPlayingFromRadio.dc.html`, `AvaPlayingFromRadioLight.dc.html`: the underlined player bar title with the
  tooltip "Playing from Lil Souljah (feat. Slay) radio". The album page shows Play, not Pause.
- `AvaRadioNoSimilar.dc.html`, `AvaRadioUnavailable.dc.html` and their Light variants: the W4 toast with the track's
  cover, "No similar tracks yet" / "Can’t start radio right now", with no Undo.
- Listed in `docs/design/web/README.md` under "Round W21 on desktop: track radio".

## Tests

`dotnet test tests/clients/Coral.Desktop.Tests`, with NSubstitute `ICoralApi` as in `PlaylistMoreLikeThisTests`:
- the track menu has "Start radio" right after Add to queue, and after Play next on a queue row;
- Start radio with shuffle on: the queue becomes the returned list, the seed plays, shuffle is off, and the context
  is Radio with the seed id and title;
- 404, 503, another error and an empty list: the queue and context don't change, and the toast shows the right text
  with the track's cover and no Undo;
- `PlayingFromPlace` for a radio: the name is "<title> radio" and it opens the playing track's album.
  `PlayingFromTip` reads "Playing from <title> radio";
- `Player.Hub(Radio)` is `Other(seedId, no name)`, and `FromHub` of that is null;
- hub JSON: `{"kind":"Radio"}` and other unknown kinds read as `Other`, and known kinds still round-trip;
- remote (Play on): Start radio sends `SetShuffle(false)` and `PlayTracks` with the `Other` context.

The UI was checked against the boards with the app's snapshot tests (`Snapshots.cs`), if the menu entry and the
tooltip render there.

## Open questions (my defaults)

1. Should the player bar ··· menu (W12) also get Start radio? Default: no, as on web.
2. When the server can't be reached: the toast "Can’t start radio right now" and the offline state together?
   Default: yes. The task says "any other error" shows the toast.
3. Offline (W7, remote server only): Start radio needs the server. Default: the entry is hidden while offline, as the
   artist menu already hides Merge with… (`Menus.cs`). That needs no new copy and no board. The alternative is a greyed
   entry with a W7 offline toast, which would need new copy.
