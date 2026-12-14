# 120: Desktop: track radio

## Goal

Bring track radio (#97, merged for server and Coral.Web) to Coral.Desktop with the same API and copy. "Start radio"
in a track's menu replaces the queue with the track and up to 50 similar tracks, plays the track first and turns
shuffle off. The radio is never saved. No server change: `GET /api/tracks/{trackId}/radio` (operation
`RadioForTrack`) is already in `openapi.json`.

## Behaviour (same as web, Round W21)

- **Track menu:** "Start radio" (radio glyph) right after Add to queue. This is the menu for right-click, Shift+F10 and
  press-and-hold on library track rows (album, playlist, search, favourites). Queue and Up next rows don't get it,
  the same as web's `queueMenu` (open question 4). The player bar ··· (W12) doesn't get it, the same as on web.
- **Offline (W7, remote server only):** Start radio needs the server, so it stays in the menu greyed to .4, the same
  as the other server-only actions. Clicking it is never silent ("Shared offline rulings"): the W4 toast with the
  cloud-slash glyph says "You’re offline" / "You can start a radio when you’re back online.", the same pattern as
  Download and New playlist. The toast uses the `OfflineToast` helper that already exists in `Downloading.cs`. #118 owns the `MenuEntry.Greyed` flag (`Menus.cs`/`MenuHost.cs`). This task doesn't wait for #118: if #118 has merged, Start radio uses its flag; if not, this task adds the same flag in the same form, and whichever PR lands second rebases onto the other. This task owns the offline rule for Start radio, as #118 owns the one for hiding tracks. The user asked for the iOS and desktop players to behave the same (#98). iOS radio (#121) adopts this rule (the item greyed with the iOS disabled look, and the offline message on tap)
  only once open question 3 is answered. Until then #121 keeps its own default. The toast's form (one line or two)
  follows #118's answer to its own open question on that toast, so the two desktop offline toasts stay the same.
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
  "Playing from" here. That is the same as web. This task owns this hub mapping for the players: iOS radio (#121)
  must drop the name "<title> radio" it plans to send and send `Other` with the seed's id and no name, like web and
  Desktop.
- **#121 waits on question 3:** the offline rule above uses new copy that needs the user's approval (open question
  3). #121 keeps its offline default until the user answers. Then it takes the approved rule and copy.
- **Unknown hub kinds:** `HubContextKind` uses `JsonStringEnumConverter`, which throws on a value it doesn't know.
  The whole hub message (StateChanged, ExecuteCommand) would then be lost. A small tolerant converter reads unknown
  kinds as `Other`, so a future `Radio` kind on the server can't break Desktop.

## Files

- `src/clients/Coral.Desktop/Api/CoralApi.cs`: `RadioForTrack(Guid id, ct)` on `ICoralApi` and `CoralApi`.
- `src/clients/Coral.Desktop/Api/RemoteModels.cs`: a tolerant `HubContextKindConverter` on `HubContextKind`. It
  writes names as today and reads unknown names as `Other`.
- `src/clients/Coral.Desktop/Playback/Player.cs`: `PlaybackContextKind.Radio`. `Hub()` maps Radio to
  `Other(seedId)`, and `FromHub` doesn't change.
- `src/clients/Coral.Desktop/ViewModels/Menus.cs`: the "Start radio" entry in `TrackMenu`, marked `Greyed` while offline (#118's flag, or the same flag added here if #118 hasn't landed), and its offline toast through the `OfflineToast` helper in `Downloading.cs`. Also a `StartRadio(track)`
  action that sets shuffle off and plays, or shows the toast. In `PlayingFromPlace`, Radio gives
  `new($"{name} radio", open the playing track's album)`.
- `src/clients/Coral.Desktop/Theme/Icons.cs`: `Radio`, the same path as web's `I.Radio`.
- `src/clients/Coral.Desktop/Views/MenuHost.cs`: only if #118 hasn't landed, the .4 opacity for a `Greyed` entry, in #118's form.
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
- `AvaTrackMenuRadioOffline.dc.html`, `AvaTrackMenuRadioOfflineLight.dc.html`: offline (W7) on the album page, the
  right-click menu of a downloaded track with "Start radio" greyed to .4. Copied from `AvaOfflineAlbum`.
- `AvaRadioOffline.dc.html`, `AvaRadioOfflineLight.dc.html`: the cloud-slash toast "You’re offline" / "You can start a
  radio when you’re back online." after clicking it.
- Listed in `docs/design/web/README.md` under "Round W21 on desktop: track radio".

## Tests

`dotnet test tests/clients/Coral.Desktop.Tests`, with NSubstitute `ICoralApi` as in `PlaylistMoreLikeThisTests`:
- the track menu has "Start radio" right after Add to queue, and isn't on queue or Up next rows;
- Start radio with shuffle on: the queue becomes the returned list, the seed plays, shuffle is off, and the context
  is Radio with the seed id and title;
- 404, 503, another error and an empty list: the queue and context don't change, and the toast shows the right text
  with the track's cover and no Undo;
- `PlayingFromPlace` for a radio: the name is "<title> radio" and it opens the playing track's album.
  `PlayingFromTip` reads "Playing from <title> radio";
- `Player.Hub(Radio)` is `Other(seedId, no name)`, and `FromHub` of that is null;
- hub JSON: `{"kind":"Radio"}` and other unknown kinds read as `Other`, and known kinds still round-trip;
- offline: the entry is there and greyed, and clicking it makes no request and shows the offline toast;
- remote (Play on): Start radio sends `SetShuffle(false)` and `PlayTracks` with the `Other` context.

**Required view check:** a headless view test, like `PlaylistMoreLikeThisViewTests` with `CORAL_VIEW_OUT`, renders the
right-click menu with Start radio (online and greyed offline), the No similar / Unavailable / offline toasts and the
"Playing from … radio" tooltip, in dark and light, to PNGs. I compare them with the new Ava boards before the work is
done.

## Open questions (my defaults)

1. Should the player bar ··· menu (W12) also get Start radio? Default: no, as on web.
2. When the server can't be reached: the toast "Can’t start radio right now" and the offline state together?
   Default: yes. The task says "any other error" shows the toast.
3. The offline copy "You can start a radio when you’re back online." is new. It follows the pattern of the
   Download and New playlist toasts. Default: this copy. Its form follows #118's answer: if #118 drops the detail
   line, this toast shows "You’re offline" alone too, and the `AvaRadioOffline` boards are updated to match.
4. Should queue and Up next rows also get Start radio (after Play next)? Default: no, as web's `queueMenu`.
