# 326: Coral.Desktop's generate-models.py runs clean, and Models.g.cs matches openapi.json

Fixes the gaps `desktop-models-stale` and `desktop-models-generator-clashes` (notes from #289, #305 and #314; #320
hit the same gap).

## Goal

- One run of `python3 -I src/clients/Coral.Desktop/Api/generate-models.py` gives a complete `Api/Models.g.cs`, and
  the Desktop app and its tests build and pass with the file exactly as written. Nobody adds fields to it by hand.
- The committed `Models.g.cs` is the script's output for the committed `openapi.json`. A CI step fails when it is not.
- No UI change.

## What is wrong today

A full run on main adds 548 lines: 134 schemas against about 100 in the committed file.

1. **Stale**: fields and types the server added since the last full run (`AuthSettings`, `BpmSource`,
   `LocalLoginRequest`, `TrackRatingDto` and friends, `SimpleTrackDto.Bpm/BpmSource/Valence/Energy`,
   `ScanJobProgress.TracksSkipped`, `SystemInfoDto.Os`, ...). These are additive.
2. **Clashes**: server DTOs that Desktop wrote by hand before they reached `openapi.json`:
   - `Api/ArtistNames.cs`: `ArtistSpellingGroupDto`, `ArtistCoCreditDto`, `ArtistNameSuggestionsDto`,
     `ArtistNameRuleDto`, `MergeArtistsResultDto`, `NeverSplitResultDto`, `KeepApartResultDto`, `MergePreviewDto`,
     `MergePreviewReleaseDto`, and `ArtistNameRuleKind` (a different enum in Desktop: Merge/NeverSplit/KeptApart).
   - `Api/RemoteModels.cs` (Play on hub): `PlaybackDeviceKind`, `PlaybackCommandKind`, `PlaybackProblemReason`,
     `TransferFailureReason`, `PlaybackDeviceDto`, `PlaybackContextDto`, `QueueItemReportDto`, `QueueItemDto`,
     `PlaybackQueueDto`, `PlaybackStateReportDto`, `PlaybackStateDto`, `PlaybackSnapshotDto`, `PlaybackCommandDto`,
     `TakeOverDto`, `TransferFailedDto`, `PlaybackProblemDto`, `RenameDeviceRequest`.
   - The server's `PlaybackContextKind` and `RepeatMode` are `HubContextKind` (with a tolerant converter, #120) and
     `HubRepeatMode` in `RemoteModels.cs`. `Coral.Desktop.Playback` (Player.cs) already has its own player enums named
     `PlaybackContextKind` and `RepeatMode`, so the generated ones would be ambiguous.

## Approach: the generator skips the hand-written types

Two ways were possible: skip the hand-written types, or move Desktop onto generated types. Skipping is simpler and
keeps the hand-written behaviour exactly: positional constructors, default values (`TransferId = default`,
`Auto = false`, `Artists = null`), the tolerant `HubContextKind` reader and the string `Kind` of `ArtistNameRuleDto`.
Moving would rewrite about 50 constructor calls and change how older servers' JSON decodes. So: skip.

### generate-models.py

- New `HAND_WRITTEN` set with every schema name listed above under "Clashes", plus `PlaybackContextKind` and
  `RepeatMode` (only the skipped Play on records use them; Desktop has `HubContextKind` and `HubRepeatMode`).
  Each entry has a comment with the file that defines it (`Api/ArtistNames.cs` or `Api/RemoteModels.cs`).
- The generator writes no type for a name in the set. Generated types that refer to a skipped name
  (`PlaybackHubTypesDto`) use the hand-written type of the same name.
- The script fails with a clear message when a `HAND_WRITTEN` name is no longer in the spec, so the list can't rot.
- Docstring: run it after every API change, never edit `Models.g.cs` by hand, CI checks the output, and how to add a
  name to `HAND_WRITTEN`.

### Api/Models.g.cs

Regenerated once, in full, with no hand edits. It gains every stale type and field from point 1 above.

### Api/ArtistNames.cs, Api/RemoteModels.cs

No change in behaviour. The header comments say these types are skipped by `generate-models.py` (`HAND_WRITTEN`).

### Unknown artist rule kinds (user decision)

An unknown `ArtistNameRuleDto.kind` from a newer server must still read as NeverSplit and must not fail the rule
list. With the skip approach this stays as today: `ArtistNameRuleDto` stays hand-written with a string `Kind`, and
`CoralApi` maps anything other than "Merge" and "KeptApart" to `NeverSplit`. The generated `ArtistNameRuleKind` enum
is skipped, so no `CONVERTERS` entry is needed. If a later task moves `ArtistNameRuleDto` into the generated file, it
must add a tolerant converter for that enum.

New test in `tests/clients/Coral.Desktop.Tests` (next to `ArtistNamesTests`): `CoralApi.ArtistNames` on a faked
HTTP answer whose rules list has `"kind":"SomethingNew"` next to a Merge rule. The list loads, the unknown rule reads
as `NeverSplit`, and the Merge rule reads as `Merge`.

### Older servers

Only three fields matter for older servers: `TakeOverDto.transferId`, `TransferFailedDto.transferId` and
`ArtistCoCreditDto.artists`. They stay optional, because their hand-written records are kept as they are.

### Check: CI step

`.github/workflows/dotnet.yml`, build job, after "Check openapi.json is up to date": run
`python3 -I src/clients/Coral.Desktop/Api/generate-models.py` and then `git diff --exit-code` on `Models.g.cs`.
On a difference it fails with "Models.g.cs is out of date. Run Api/generate-models.py and commit the file." It runs
after the build, so it checks against the `openapi.json` the build wrote. A CI step is simpler than a .NET test that
starts Python. This step and the error line are CI log text for developers.

### Docs

`CLAUDE.md`, Development Workflow step 1: after API changes also run `generate-models.py` for Coral.Desktop and
commit `Models.g.cs`.

## Overlap with #320

#320 adds `Bpm`, `BpmSource`, `Valence`, `Energy` and the `BpmSource` enum to `Models.g.cs` by hand. After this task
they come from the generator:

- If #320 merges first: this branch rebases on main, takes this branch's side of `Models.g.cs`, and regenerates. The
  hand edits are replaced by the generator's output.
- If this task merges first: #320 rebases, drops its hand edits to `Models.g.cs`, and regenerates.

Either way the final file is the generator's output and the CI step passes on it. The generated members have the
same names and types as #320's (`double? Bpm`, `BpmSource? BpmSource`, `double? Valence`, `double? Energy`), so its
code builds unchanged.

## Files

- `src/clients/Coral.Desktop/Api/generate-models.py`, `Models.g.cs`
- `src/clients/Coral.Desktop/Api/ArtistNames.cs`, `RemoteModels.cs` (comments only)
- `tests/clients/Coral.Desktop.Tests`: the unknown rule kind test (`ArtistNameRuleKindTests.cs`), and `StateTests.cs` sets the newly generated required `ScanJobProgress.TracksSkipped`
- `.github/workflows/dotnet.yml`, `CLAUDE.md`

## How I test it

- Run the generator twice. The second run changes nothing.
- `dotnet build` of Coral.Desktop and Coral.Desktop.Tests, then `dotnet test tests/clients/Coral.Desktop.Tests`,
  with the new unknown rule kind test.
- Run the CI step's commands locally: they pass on the committed file, and fail after I add a field to
  `openapi.json` in a scratch copy (passed as the script's argument) or remove a line from `Models.g.cs`.
- Before/after PNGs of `HiddenTracksViewTests` and `PlaylistMoreLikeThisViewTests` (the stable ones) are equal.
- `RealServerViewTests` against the coral service: the real server's JSON still decodes.

## Open questions

- The skipped hand-written records can still fall behind the spec. For example the server's `QueueItemDto` and
  `QueueItemReportDto` have `seedTrackId`, which `RemoteModels.cs` lacks. Desktop does not use it. I leave them as they
  are. Moving them into the generated file is a later task.
