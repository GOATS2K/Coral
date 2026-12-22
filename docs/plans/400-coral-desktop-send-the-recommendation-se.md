# 400. Coral.Desktop: send the recommendation seed with each play

## Goal
Desktop sends the seed of a recommended play with `POST api/history/plays`, as Coral.Web does after 399 (PR #258),
so the server learns from listened time on Desktop plays too. Listened time is already reported (task 371).

Scope (the user's change): 399 already removed Desktop's Like/Dislike, `Ratings.cs`, the buttons, the menu items and
their tests, and regenerated `Models.g.cs`. `LogPlayRequest` in `Models.g.cs` already has `SeedTrackId` and
`SeedPlaylistId`. This task only sends them. No UI, no copy, no API change.

## Fields (from 399, unchanged)
- `seedTrackId`: the track a play was recommended from: More like this, autoplay or a track radio.
- `seedPlaylistId`: the playlist a track was suggested for (playlist recommendations).
- At most one per play (both: 400 "Send one seed only."). A seed equal to the played track, an unknown track or a
  playlist that is not the user's is dropped by the server.

## Where each play gets its seed today, and what changes
`QueueItem` (Playback/Player.cs) already has `Seed` (`Guid?`, the seed track since 399).

| Start | Today | After |
|---|---|---|
| More like this click (`Player.PlayRecommendation`) | `Seed` = playing track | same; now sent |
| Autoplay item (`Player` autoplay, `Seeded`) | `Seed` = its seed | same; now sent |
| Mirrored / taken-over hub items (`RemoteControl`) | `Seed` = hub `seedTrackId` | same; now sent |
| Track radio (`ShellViewModel.StartRadio`, Menus.cs) | no seed | every item but the first gets `Seed` = the radio's seed track |
| Playlist suggestion row (`PlaylistPageViewModel.Recommendation`) | no seed | the item gets `SeedPlaylist` = the playlist |
| Any other play | no seed | no seed |

1. `QueueItem` gets `Guid? SeedPlaylist = null` (doc: the playlist it was suggested for). It stays on this computer:
   the hub's queue item has no field for it (399 decision 2), so `RemoteControl` leaves it null.
2. Radio: `StartRadio` builds the items itself: `new QueueItem(x, null, Seed: x.Id == t.Id ? null : t.Id)`, and plays
   them with `Player.Play(items, 0, context)`. Radio items then also carry `seedTrackId` in `ReportQueue` to the hub,
   as Web's radio items do after 399.
3. Playlist suggestions: the row plays `Shell.Player.Play([new QueueItem(t, null, SeedPlaylist: Id)], 0, context)`
   with the same `Other` context as today.
4. Sending: `ICoralApi.LogPlay` takes the request record:
   `Task LogPlay(LogPlayRequest play, CancellationToken ct = default)` (no new loose parameters; `LogPlayRequest`
   is the generated model). `PlayReporter.Log` builds it from the queue item: `Id`, `TrackId`, `PlaylistId =
   item.Playlist`, `SeedTrackId = item.Seed` unless it is the played track, `SeedPlaylistId = item.SeedPlaylist` only
   when there is no seed track. So a play never sends two seeds and never fails over its seed.

## Files
- src/clients/Coral.Desktop/Playback/Player.cs: `QueueItem.SeedPlaylist`.
- src/clients/Coral.Desktop/Playback/PlayReporter.cs: `Log` builds the request with the seed.
- src/clients/Coral.Desktop/Api/CoralApi.cs: `ICoralApi.LogPlay` / `CoralApi.LogPlay` take `LogPlayRequest`.
- src/clients/Coral.Desktop/ViewModels/Menus.cs: `StartRadio` seeds the radio's items.
- src/clients/Coral.Desktop/ViewModels/LibraryPages.cs: suggestion rows play with `SeedPlaylist`.
- tests/clients/Coral.Desktop.Tests: Fakes.cs, PlayReportTests.cs, PlayerTests.cs (the new `LogPlay` signature),
  PlayReportTests.cs (new seed tests), PlayReportLiveTests.cs (one opt-in live case).

`Models.g.cs`, `openapi.json` and the server stay as they are.

## How it is tested
1. **Unit tests** (PlayReportTests, fake engine, `Make.Api()`), each reads the `LogPlayRequest` the fake API got:
   - An album play sends no seed.
   - A More like this click while A plays sends `seedTrackId` = A.
   - An autoplay item sends `seedTrackId` = the track it was recommended from.
   - A track radio: the first track (the seed) sends no seed, the next one sends `seedTrackId` = the seed track.
   - A playlist suggestion row (`PlaylistPageViewModel` with stubbed recommendations) sends `seedPlaylistId` = the
     playlist and no `seedTrackId`.
   - An item with both seeds sends only `seedTrackId`.
   - `playlistId` and the listened-time PUT are unchanged (existing tests).
2. **Live check** (opt-in, as PlayReportLiveTests): against the branch's API from `.kiruna/scratch-api.sh` (the
   coral service image was built before #258 merged, so it may not know the fields): a radio play and a suggestion
   play are logged with 200, and the scratch server's `coral.db` `TrackPlays` rows have `SeedTrackId` /
   `SeedPlaylistId` set. The query result goes to the task. The live test deletes its playlist at the end, which
   clears that row's `SeedPlaylistId` (399's SetNull), so the playlist seed is checked once by hand with a kept
   playlist.
3. `dotnet build` and `dotnet test tests/clients/Coral.Desktop.Tests`.

## Copy
None. No line is added or changed.

## Open questions (with the default I will use)
1. Another device that starts a radio on this computer (Play on) sends `PlayTracks` with the hub's `Other` context;
   `FromHub` reads it as no context, so those plays carry no seed. Same when this computer starts a radio on another
   device: the command has only track ids. Default: leave as is (Web behaves the same); a later task can add the
   seed to the hub command.
2. `seedPlaylistId` is lost when a suggestion moves to another device with Play on (399 decision 2). Default: accept.
