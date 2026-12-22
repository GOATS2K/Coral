# 411: Coral.Desktop shows when a server update is available

## Goal

Settings › About on Desktop shows the line "Server update available: 1.1.0" under the About card when the newest
Coral release (`latest` from `GET /api/Version`) is newer than the server's version. Same rule and copy as Coral.Web.
Loading, errors, `latest: null` and a version that can't be read show no line. No link, button or notification.

Desktop only. The server, Coral.Web and Coral.iOS don't change.

## What exists

- `ServerVersionDto.Latest` is already in `Api/Models.g.cs`, so no model or server change is needed.
- `SettingsPageViewModel.LoadServerVersion` (`ViewModels/Settings.cs`) reads the endpoint and sets `ServerVersion`.
- `CoralVersion` (`src/lib/Coral.Configuration/CoralVersion.cs`) has `TryParse` and `IsNewerThan`. It uses only
  `System.Globalization`, and its doc says "Coral.Desktop can link this file". Desktop already links `BuildInfo.cs`
  from the same folder the same way.

## Changes

1. `src/clients/Coral.Desktop/Coral.Desktop.csproj`: link `..\..\lib\Coral.Configuration\CoralVersion.cs` as
   `Api\CoralVersion.cs`, next to the `BuildInfo.cs` link. No project reference, nothing else pulled in.
2. `ViewModels/Settings.cs`:
   - `internal static string? UpdateVersion(ServerVersionDto v)`: `v.Latest` when both `v.Latest` and `v.Version`
     parse with `CoralVersion.TryParse` and the latest is newer; otherwise null. The text shown is `Latest` as the
     server sends it (as web does).
   - New `[ObservableProperty] string _serverUpdate = ""` and a `HasServerUpdate` bool. `LoadServerVersion` sets them
     on success. On an error they stay empty.
3. `Views/SettingsView.axaml`: under the About `setCard`, a `TextBlock` with classes `t13`, text
   `Server update available: {latest}`, foreground `BrandNav` (#FF8A7F dark, #7C403C light: the same values as web's
   `--brand-text`), margin 4,-24,0,32 (8 under the card, whose own 32 bottom margin stays, as web's `margin-top: -24px`; the 4 inset the
   Account and Sound analysis footers use),
   `IsVisible="{Binding HasServerUpdate}"`, and the `num` class if the other version text uses it.
4. `docs/design/web/README.md`, Settings › About: drop "Web only for now." from the "Server update available" line.

## Copy

- — → "Server update available: 0.2.1" (Desktop; the same line web shows, the version is the server's `latest`)
- Design rule: "… Loading and error states show no line. Web only for now." → "… Loading and error states show no line."

## Tests

`tests/clients/Coral.Desktop.Tests`:

- `SettingsVersionTests` (view model, fake API), a theory on `Version` / `Latest`:
  - newer: 0.2.0 / 0.3.0 and 0.2.0 / 1.0.0 → "0.3.0", "1.0.0"; also "v0.3.0" and a "-beta" suffix
  - same: 0.2.0 / 0.2.0 → no line
  - older: 0.3.0 / 0.2.0 → no line
  - null: 0.2.0 / null → no line
  - can't be read: 0.2.0 / "next", and server "dev" / 0.3.0 → no line
  - the endpoint fails (404, 500, offline) → no line
- `SettingsAboutViewTests`: a case with `Latest = "0.2.1"` (Coral's real newest release; the fake server is 0.2.0)
  checks the line is drawn under the card, and saves `settings-about-update-light.png` and `-dark.png` with
  `CORAL_VIEW_OUT`. The existing case checks no line is drawn when `Latest` is null.
- Run the whole Desktop test project.

Screenshots: the coral service answers `latest: null` (its update check gives no answer), so the real server can't
draw this state. The view test's fake API with the real release number is used for the dark and light shots, which go
on the task.

## Open questions

- None. Assumed: the line uses `BrandNav` because it has web's `--brand-text` values in both themes.
