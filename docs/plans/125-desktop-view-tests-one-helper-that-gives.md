# 125 Desktop view tests: one helper that gives accent colours and a stubbed api.Me()

## Goal

Coral.Desktop headless view tests build a `ShellViewModel` by hand, each a little differently. Two traps keep
biting (agent notes from tasks 98 and 106):

- **No accent.** `Page.AccentFill` and `Now.AccentFill` (and the other `Page.*` / `Now.*` brushes) are published only by
  `Theme/Lighting.cs`. In the app, `App.OnFrameworkInitializationCompleted` makes one; headless tests that pass `null`
  get none, so primary dialog buttons, ticked checks, the player bar's play button and progress fill draw with no
  colour, and captures can't be judged on colour. Worse, the brushes live in `Application.Current.Resources`, which all
  tests share, so whether a test has them depends on whether an earlier test happened to make a `Lighting`.
- **`api.Me()` not stubbed.** `Make.Api()` (`Fakes.cs`) doesn't stub it. An unstubbed NSubstitute `Task<UserDto>` comes
  back null, so `await api.Me()` in `ShellViewModel.LoadSidebar()` throws a `NullReferenceException` (only
  `CoralApiException` is caught). `PlaylistMoreLikeThisViewTests` works around it by stubbing `Me()` to throw a 404.

One helper fixes both, and the view tests move onto it. Test-only change; no product code, no UI change.

## What changes

1. **`Make.Api()` stubs `Me()`** (`Fakes.cs`): returns a fixed `UserDto` (`Username = "tester"`, `Role = User`), and
   `Playlists()`, `ExcludedTracks()` (#118, now on main) and `Devices()` (Settings) return empty lists, so
   `LoadSidebar()`, `LoadExcludedTracks()` and Settings run clean for every test that uses the fake API, view or
   not. A test that needs other data stubs over the default, as today. An optional `admin` flag (`Make.Api(admin: true)`) sets `Role = Admin` for tests that need admin UI.
2. **New `ViewShell` helper** (`tests/clients/Coral.Desktop.Tests/ViewShell.cs`), one call that gives a ready shell:
   ```csharp
   internal sealed record ViewShell(ShellViewModel Shell, Player Player, ICoralApi Api, Lighting Lighting);
   // ViewShell.Create(ICoralApi? api = null, IAudioEngine? engine = null, string name = "view",
   //                  PreferencesStore? preferences = null, DownloadStore? downloads = null)
   ```
   - `api` defaults to `Make.Api()`; the player's API getter follows `shell.Api` (as in `Snapshots.NewShell`).
   - `engine` defaults to a `FakeEngine`; `Player.Autoplay = false`.
   - Session store under `TestTemp.Root/<name>/<guid>`.
   - Always `new Lighting(Application.Current!)`, so it must run inside an `[AvaloniaFact]`. Its constructor publishes
     the coral default (`CoverColors.None`, hue 5) for `Now.*`, `Page.*` and `SignIn.*`; that is the fixed accent.
     The fake API's server (203.0.113.5) serves no covers, so `SetNow` / `SetPage` fall back to coral too and the
     accent stays fixed while a test plays tracks or opens pages.
   - Sets `shell.Api = api` and awaits `LoadSidebar()` and `LoadExcludedTracks()`, the two loads a real sign-in
     (`ShellViewModel.Open`) starts, so the sidebar, `IsAdmin` and the hidden-track list are in the state the app
     would have. (Not `Open` itself: it also connects the real SignalR hub and starts downloads.)
   - Plus `ViewShell.Window(width = 1440, height = 900)`: a shown `MainWindow` on the shell, which every view test
     builds the same way today.
3. **Move the view tests onto it** (the ones that put a shell in a real window):
   - `BannerMenuTests.cs`: three tests (they keep their `NoAudioEngine`, passed as `engine`).
   - `MergeOthersTests.cs`: the two fake-API tests (`Make.Api(admin: true)` for Manage artists). The live test keeps its
     real `CoralApi` but goes through the helper too, for the `Lighting`.
   - `PlaylistMoreLikeThisViewTests.cs`: drops its own `Me()` 404 stub and its inline `Lighting`.
   - `OfflineViewTests.cs`: two tests (`AlbumView` in a window), passing their `PreferencesStore` and `DownloadStore`.
   - `HiddenTracksViewTests.cs` (from #118): drops its hand-built shell, its own `Lighting` and its `Me()`,
     `Playlists()` and `Devices()` stubs; it keeps its own `ExcludedTracks()` stub (the two hidden tracks), set on the
     API before it is passed to `ViewShell.Create`, and its explicit `LoadExcludedTracks()` call goes (the helper does it).
   - `RemoteControlTests.cs`: `ClickingAMenuRowTransfersAndClosesTheMenu` draws a real `PlayerBar` in a shown window
     with `null` lighting, so its play button and progress fill have no colour. It takes its shell from
     `ViewShell.Create(engine: new FakeEngine { LoadsFiles = true })` and keeps its own 1440×120 window with just the
     bar. It never signed in before (no `Api`), and the helper sets one; the test only drives Play on through the
     `FakeHub`, so that should not change what it checks. If it does, the helper gets a `signedIn: false` option
     rather than the test going back to a hand-built shell.
   View-model-only tests (`StateTests`, `KeyTests`, `MenuTests`, `RulingsTests`, `PlayerBarTests`, `DownloadTests`,
   `CardHoverTests`, `LibraryPageTests`, `HelperTests`, `ArtistNamesTests`, `PlaylistMoreLikeThisTests`) draw nothing
   and stay as they are; they still gain the `Me()` stub through `Make.Api()`.
4. **A note for later tests**: a short doc comment on `ViewShell` saying "view tests start here", so the next task
   doesn't rebuild the shell by hand.

## Files

- `tests/clients/Coral.Desktop.Tests/ViewShell.cs` (new)
- `tests/clients/Coral.Desktop.Tests/ViewShellTests.cs` (new)
- `tests/clients/Coral.Desktop.Tests/Fakes.cs` (`Make.Api` stubs `Me()`, `Playlists()`, `ExcludedTracks()`, `Devices()`)
- `tests/clients/Coral.Desktop.Tests/BannerMenuTests.cs`, `MergeOthersTests.cs`, `PlaylistMoreLikeThisViewTests.cs`,
  `OfflineViewTests.cs`, `RemoteControlTests.cs`, `HiddenTracksViewTests.cs` (use the helper)

## How it is tested

- New `[AvaloniaFact]` in `ViewShellTests.cs`:
  - after `ViewShell.Create()`, `Application.Current.Resources` has `Page.AccentFill` and `Now.AccentFill`, both
    equal to `CoverColors.None.AccentFill(light)` for the current theme;
  - `LoadSidebar()` completes without throwing and `IsAdmin` is false (true with `Make.Api(admin: true)`);
  - in a shown `MainWindow`, the primary (`Button.dlgButton.primary`, `Now.AccentFill`) Save button of a `RenameDeviceDialog` shown as the modal (a `ConfirmDialog`'s button is destructive, so it can't show the accent) has a non-transparent background
    equal to the accent, the case the notes complained about.
- `dotnet test tests/clients/Coral.Desktop.Tests` passes, the moved tests included, and is run twice in a row to make
  sure nothing depends on test order.
- One capture with `CORAL_VIEW_OUT` (the existing `PlaylistMoreLikeThisViewTests` capture) to check the coral fill
  shows, attached to the report.

## Overlap with other open tasks

This task owns `ViewShell` and the default stubs in `Make.Api()`: every API call the shell makes on its own (at
sign-in, in `LoadSidebar()`) gets a harmless default there, so a new one can't bring back the null-`Task` crash.

- **#118 (hidden tracks)** has landed on main and this branch is on top of it, so its part is done here (above):
  the `ExcludedTracks()` default in `Make.Api()` and `HiddenTracksViewTests` on `ViewShell`.
- **#120 (track radio)** adds a default `RadioForTrack` stub to `Fakes.cs` and a headless view test modelled on
  `PlaylistMoreLikeThisViewTests`, with its own `Lighting` and `Me()` 404 workaround. Whichever PR lands second moves
  that radio view test onto `ViewShell` (dropping the workaround) and keeps the `RadioForTrack` stub in `Make.Api()`
  with the others.

If this PR lands after #120, it does that move itself.

## Open questions

- **Snapshots.cs**: its `NewShell` already makes a `Lighting` and talks to a live server; I'll leave it alone rather
  than bend the helper around its live API and output folder. Assumed fine.
- **Accent colour**: I assume coral (the app's own "nothing playing" accent) is the fixed default wanted, rather than
  some other hue. A different hue would need a way into `Lighting` from outside, i.e. a product-code change.
- **Leaking `Lighting`s**: each one subscribes to the app's theme-change event and is never released, as in
  `Snapshots` today. With every one on coral, a theme flip still publishes the same colours, so this is harmless; not
  fixing it here.
