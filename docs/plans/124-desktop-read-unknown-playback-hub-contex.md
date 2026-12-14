# 124 Desktop: read unknown playback hub context kinds safely

## Goal

Desktop reads the playback hub's context kind (`HubContextKind`) with a strict `JsonStringEnumConverter`. When a newer
server sends a kind Desktop doesn't know (e.g. `Radio`), the whole hub message (`StateChanged`, `ExecuteCommand`,
`TakeOver`, the `Register` snapshot) fails to deserialize and is lost. After this change an unknown kind reads as
`Other` and the rest of the message still works. Same behaviour as iOS in task 121 (PR #138), where
`HubContextKind.init(from:)` maps an unknown raw value to `.Other`.

No UI change.

## Update (after the plan was approved)

The branch now sits on a main that has #120 (desktop track radio). #120 already did the converter part of this plan:
`HubContextKindConverter` in `src/clients/Coral.Desktop/Api/RemoteModels.cs` reads unknown kinds as `Other`, and
`TrackRadioTests` checks it on a bare `PlaybackContextDto`. It differs from the plan in one way, kept as is: a known
enum number (`1`) still reads as that kind, as `JsonStringEnumConverter` did; `"42"`, unknown numbers and objects
read as `Other`.

So this task only adds the missing piece: tests that feed whole hub messages.

## What changes

1. `src/clients/Coral.Desktop/Playback/PlaybackHub.cs`: the hub's JSON setup (camelCase) moves into
   `internal static void SignalRPlaybackHub.Json(JsonHubProtocolOptions)`, used by `AddJsonProtocol`, so the tests
   read frames with exactly the app's setup. No behaviour change.
2. No converter change (already on main).

## Files

- `src/clients/Coral.Desktop/Playback/PlaybackHub.cs`
- `tests/clients/Coral.Desktop.Tests/HubContextKindTests.cs` (new)

## Tests

`HubContextKindTests` parses real SignalR frames with `JsonHubProtocol` (options from `SignalRPlaybackHub.Json`) and
a binder for the hub's targets. A failed argument read would come back as `InvocationBindingFailureMessage`, the
message Desktop would drop:
- `StateChanged` with `"kind":"Radio"`: an `InvocationMessage`; the kind is `Other`, the id is kept, revision,
  device, item, playing, position, repeat, autoplay and volume are read; `Player.FromHub` gives `null`.
- `ExecuteCommand` `PlayTracks` with a Radio context: kind, track ids, start index read; context is `Other`.
- `TakeOver` and the `Register` snapshot (a completion message) with a Radio context: state and queue read.
- Writing `Favorites` still gives `"Favorites"`.

Checked that the four frame tests fail with the old `JsonStringEnumConverter<HubContextKind>` and pass with
the current converter.

## Open questions

- Should other hub enums (`PlaybackCommandKind`, `PlaybackProblemReason`, `TransferFailureReason`,
  `PlaybackDeviceKind`) get the same treatment? Assumed no: the task is about context kinds, and an unknown
  command kind has no safe fallback. Can be a follow-up.
- Fallback is `Other` (matches iOS), not a new `Unknown` value, so no switch elsewhere needs a new case.
