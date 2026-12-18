# 326: Coral.Desktop's generate-models.py runs clean, and Models.g.cs matches openapi.json

Fixes the gaps `desktop-models-stale` and `desktop-models-generator-clashes` (notes from #289, #305 and #314).

## Goal

- `python3 -I src/clients/Coral.Desktop/Api/generate-models.py` rewrites `Api/Models.g.cs`, and the Desktop app and
  its tests build and pass with the file exactly as written. No hand picking of records.
- The committed `Models.g.cs` is the script's output for the committed `openapi.json`, and CI fails when it is not.

## What is wrong today

A full run on main adds 548 lines: 134 schemas against the ~100 in the committed file.

1. **Stale**: fields and types the server added since the last full run (`AuthSettings`, `BpmSource`,
   `LocalLoginRequest`, `TrackRatingDto` and friends, `SimpleTrackDto.Bpm/Valence/Energy`, `ScanJobProgress.TracksSkipped`,
   `SystemInfoDto.Os`, `QueueItemDto.SeedTrackId`, ...). These are additive.
2. **Clashes**: the server's DTOs that Desktop wrote by hand before they reached `openapi.json`:
   - `Api/ArtistNames.cs`: `ArtistSpellingGroupDto`, `ArtistCoCreditDto`, `ArtistNameSuggestionsDto`,
     `ArtistNameRuleDto`, `MergeArtistsResultDto`, `NeverSplitResultDto`, `KeepApartResultDto`, `MergePreviewDto`,
     `MergePreviewReleaseDto`, and the enum `ArtistNameRuleKind` (Desktop: Merge/NeverSplit/KeptApart; server:
     Merge/NoSplit/KeptApart).
   - `Api/RemoteModels.cs` (Play on hub): `PlaybackDeviceKind`, `PlaybackCommandKind`, `PlaybackProblemReason`,
     `TransferFailureReason`, `PlaybackDeviceDto`, `PlaybackContextDto`, `QueueItemReportDto`, `QueueItemDto`,
     `PlaybackQueueDto`, `PlaybackStateReportDto`, `PlaybackStateDto`, `PlaybackSnapshotDto`, `PlaybackCommandDto`,
     `TakeOverDto`, `TransferFailedDto`, `PlaybackProblemDto`, `RenameDeviceRequest`.
   - The server's `PlaybackContextKind` and `RepeatMode` are `HubContextKind` and `HubRepeatMode` in Desktop, because
     `Coral.Desktop.Playback` (Player.cs) has its own player enums with those names.

## What changes

The fix moves Desktop onto the generated types. The hand-written copies of server DTOs go away. Desktop-only view
types stay.

### generate-models.py

- `RENAME` gains `PlaybackContextKind → HubContextKind` and `RepeatMode → HubRepeatMode` (the player's own enums keep
  their names).
- New `CONVERTERS` map: `HubContextKind → HubContextKindConverter`. The generator writes that converter in place of
  `JsonStringEnumConverter<...>`, so an unknown context kind from a newer server still reads as `Other` (#120).
- `OPTIONAL` gains the fields the hand-written records treated as optional, so older servers still decode:
  `TakeOverDto.transferId`, `TransferFailedDto.transferId` (old default `Guid.Empty`) and `ArtistCoCreditDto.artists`
  ("when the server sends them").
- Docstring: say to run it after every API change and that CI checks the output.

### Api/Models.g.cs

Regenerated in full. No hand edits.

### Api/RemoteModels.cs

Keeps only `HubContextKindConverter` (and its comment). Every record and enum in it is deleted; they come from
`Models.g.cs` with the same names and JSON names.

### Api/ArtistNames.cs

Keeps the view types `NamedArtist`, `SpellingSuggestion`, `TogetherSuggestion`, `ArtistNameRule`, `ArtistNames`.
The server DTOs below the "server's shapes" comment are deleted. Desktop's own `ArtistNameRuleKind` enum is deleted
and `ArtistNameRule` uses the generated one, so `NeverSplit` becomes `NoSplit` in code (no user-visible text changes).

### Call sites

The generated records are `init`-property records, the hand ones were positional. Every `new X(a, b, ...)` for those
types becomes `new X { A = a, B = b, ... }`:

- `Playback/RemoteControl.cs` (5), `Api/CoralApi.cs` (artist names mapping: `r.Kind` is now an enum, no string switch;
  `ArtistNameRuleDto.Kind`, `c.Artists ?? []` stays).
- Tests: `RemoteControlTests.cs` (25), `PlaylistMoreLikeThisTests.cs`, `MergeOthersTests.cs`, `TrackRadioTests.cs`,
  `ArtistNamesTests.cs`, `HubContextKindTests.cs`, `Fakes.cs`, `Snapshots.cs`, plus the `ArtistNameRuleKind.NeverSplit`
  uses.
- Places that read `TransferId` get `?? Guid.Empty`.

Nothing changes on screen, and no copy changes.

### CI

`.github/workflows/dotnet.yml`, build job, after "Check openapi.json is up to date": a step that runs
`python3 -I src/clients/Coral.Desktop/Api/generate-models.py` and fails on `git diff --exit-code` of `Models.g.cs`
with "Models.g.cs is out of date: run Api/generate-models.py and commit the file". It runs after the build, so it
checks against the `openapi.json` the build wrote.

### Docs

`CLAUDE.md`, Development Workflow step 1: after API changes also run `generate-models.py` for Coral.Desktop.

## Files

- `src/clients/Coral.Desktop/Api/generate-models.py`, `Models.g.cs`, `RemoteModels.cs`, `ArtistNames.cs`, `CoralApi.cs`
- `src/clients/Coral.Desktop/Playback/RemoteControl.cs` (and any other file the build points at)
- `tests/clients/Coral.Desktop.Tests/*` as listed above
- `.github/workflows/dotnet.yml`, `CLAUDE.md`

## How I test it

- Run the generator, then `git diff --exit-code` on `Models.g.cs` after committing: a second run changes nothing.
- `dotnet build` of Coral.Desktop and Coral.Desktop.Tests, then `dotnet test tests/clients/Coral.Desktop.Tests`.
  The Play on tests (`RemoteControlTests`, `HubContextKindTests`) check that hub JSON still reads and writes the same.
- A small JSON round trip test: a `TakeOverDto` and `TransferFailedDto` without `transferId`, and an
  `ArtistCoCreditDto` without `artists`, still decode.
- Before/after PNGs of `HiddenTracksViewTests` and `PlaylistMoreLikeThisViewTests` (the stable ones) are equal.
- Sign in to the coral service with `RealServerViewTests` to check the real server's JSON still decodes.

## Open questions

- An unknown `ArtistNameRuleDto.kind` from a newer server now fails the decode of the rule list (before, it read as
  NeverSplit). I assume that is fine, as for every other generated enum. Otherwise I add it to `CONVERTERS` too.
- I assume older servers matter only for the three fields above. Other required fields older servers miss stay
  required, as today for the rest of `Models.g.cs`.
