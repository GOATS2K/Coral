# 124 Desktop: read unknown playback hub context kinds safely

## Goal

Desktop reads the playback hub's context kind (`HubContextKind`) with a strict `JsonStringEnumConverter`. When a newer
server sends a kind Desktop doesn't know (e.g. `Radio`), the whole hub message (`StateChanged`, `ExecuteCommand`,
`TakeOver`, the `Register` snapshot) fails to deserialize and is lost. After this change an unknown kind reads as
`Other` and the rest of the message still works. Same behaviour as iOS in task 121 (PR #138), where
`HubContextKind.init(from:)` maps an unknown raw value to `.Other`.

No UI change.

## What changes

1. `src/clients/Coral.Desktop/Api/RemoteModels.cs`: `HubContextKind` swaps
   `[JsonConverter(typeof(JsonStringEnumConverter<HubContextKind>))]` for a small `HubContextKindConverter`
   (`JsonConverter<HubContextKind>`, in the same file):
   - Read: a JSON string that matches a defined name (case-insensitive, as `JsonStringEnumConverter` reads today)
     gives that value; any other string gives `Other`. A number or other token type also gives `Other` (the server
     always sends strings; the old converter accepted numbers, but a numeric string such as `"42"` must not
     slip through `Enum.TryParse` as an undefined value, so the check uses the name list).
   - Write: the name, as today (`Album`, `Other`, …), so what Desktop sends is unchanged.
2. Nothing else. `Player.FromHub(PlaybackContextDto?)` (`Playback/Player.cs:938`) already maps `Other` with no name
   to no context and `Other` with a name to an Other context, so an unknown kind lands on that path. For a radio
   (server sends the seed track id, no name) that means "no context", as iOS does.

The attribute sits on the type, so it applies to the SignalR JSON protocol's payload options without touching
`PlaybackHub.cs`.

## Files

- `src/clients/Coral.Desktop/Api/RemoteModels.cs` (converter + attribute)
- `tests/clients/Coral.Desktop.Tests/HubContextKindTests.cs` (new)

## Tests

New `HubContextKindTests` (plain xUnit, no Avalonia), using `JsonSerializerOptions` set up like the hub's
(camelCase, `JsonSerializerDefaults.Web`):
- A `PlaybackStateDto` JSON with `"context": { "kind": "Radio", "id": "…" }` deserializes; `Context.Kind` is
  `Other`, `Context.Id` is kept, and the other fields (revision, isPlaying, positionMs, repeat, …) are read.
- The same for a `PlaybackCommandDto` (`PlayTracks` with a Radio context): kind, track ids and start index read.
- Every known name still reads as itself, and lower-case (`"album"`) still reads as `Album`.
- Writing `HubContextKind.Favorites` gives `"Favorites"` (round trip unchanged).
- `Player.FromHub` on the decoded unknown context gives `null` (no "Playing from" page), as for a nameless Other.

Run with `dotnet test tests/clients/Coral.Desktop.Tests --filter HubContextKindTests` and then the whole
`RemoteControlTests` class to check nothing else moved.

## Open questions

- Should other hub enums (`PlaybackCommandKind`, `PlaybackProblemReason`, `TransferFailureReason`,
  `PlaybackDeviceKind`) get the same treatment? Assumed no: the task is about context kinds, and an unknown
  command kind has no safe fallback. Can be a follow-up.
- Fallback is `Other` (matches iOS), not a new `Unknown` value, so no switch elsewhere needs a new case.
