# 473: Settings in the desktop app when the server can't be reached

## In the app now

I ran the real Coral.Desktop (this branch, Debug build) on an X display in the box, with its own data folder, and
clicked with the mouse only.

1. Signed in to a Coral server on `127.0.0.1:43043` (the branch's API on the test library). Home showed the albums.
2. Stopped the server, clicked Albums: the "Can’t reach 127.0.0.1:43043." card with Try again over the cached albums.
3. Clicked the gear: Settings showed only its h1, "Couldn’t reach the server." and Try again. No Library row, no
   Appearance, no Sign out. The account name at the bottom of the sidebar does nothing. No way back to This computer.
4. Closed the app and opened it again with the server still stopped: Home showed "Couldn’t reach the server." under the
   card, and Settings the same dead end. prefs.json said `"library": 1` (server) and session.json held the server.
5. Closed it, set `"library": 0` in prefs.json by hand and left session.json as it was: the app started the built-in
   server and opened This computer. So on Linux prefs.json alone decides. The user needed to change both files. The
   likely reasons (both in the code):
   - The app writes prefs.json from memory (the window place on close, any setting), so an edit made while Coral is
     open is written over when it closes.
   - Switching to This computer saves `Library = ThisComputer` only after the built-in server started and signed in
     (`SignInThisComputer`). If the app is closed before that, prefs.json still says Server, session.json still holds
     the server, and the next start opens the dead server again.

Cause of the dead end: `SettingsPageViewModel.Load` awaits `LoadAccount` (`Api.Me()`, devices, folders, analysis).
When it throws, `PageViewModel.EnsureLoaded` replaces the whole page with the error.

## Goal

Settings always opens and everything that belongs to this app works without a server. Every "Can’t reach …" card
has a way to Settings. Switching to This computer never waits for the dead server and is saved before anything else,
so a close right after it, or two files that disagree, never bring the dead server back.

## What changes

### 1. Settings never fails as a whole (`ViewModels/Settings.cs`, `Views/SettingsView.axaml`)

- `Load` no longer awaits the server. It starts the server parts (account, sessions, folders, analysis, artist names,
  server version) in the background and returns at once, so the page shows at once with no spinner, also when the
  server hangs for the 15 s timeout.
- A new `ServerRows` state: `Loading`, `Loaded`, `Unavailable`. A failure of the account part sets `Unavailable`,
  logs it, and an unreachable one calls `Shell.Failed(e)` (the card or the Offline pill shows, as on other pages).
- By the design rules ("Offline on desktop": server-only actions dim to .4 and stay in place; "Greyed … and disabled:
  the whole row at .4"), the rows that need the server stay in their place, at .4, disabled:
  - Account row: the initial and the name from the shell (the name is known from the session). The second line is the
    host only (`127.0.0.1:43043`), with no role.
  - Sessions, Hidden from recommendations (already greyed offline), and the Server card (Music folders, Sound
    analysis, Manage artists) when the shell knows the user is an admin (`Shell.IsAdmin`, from the last sign-in
    load). Their values stay empty.
  - About › Server already reads "Offline".
- Works without a server, as now: Library, Appearance, Streaming quality, Now playing, Key and BPM, About › App,
  Updates, Sign out.
- Rows come back by themselves: Settings listens to `Shell.Offline`. When it turns false (the 5 s watch or Try again
  reached the server), the server parts load again and the rows light up. `Online()` today reloads only a page with an
  `Error`; Settings will have none, so it needs this.

### 2. A way out on every "Can’t reach …" card (`Views/MainWindow.axaml`, `ViewModels/States.cs`)

- The card above every page gets a second button left of Try again: **Settings**. It opens Settings and puts the
  keyboard focus on the Library row. It is the same 40px dialog button as Try again.
- The card shows for a server on this computer that stopped (the user's `localhost:5000`), and for a Coral server on
  the library's data folder that stopped ("Can’t reach Coral." / "Can’t reach <host:port>."). Both get the button.
- The Offline pill's popover (a server on another computer) gets the same Settings button beside Try again.
- The built-in server that fails to start covers the window with "Coral can’t start" and already has "Connect to a
  server". No change there.

### 3. Switching works while the server is gone (`ViewModels/ThisComputerShell.cs`, `ViewModels/ShellViewModel.cs`)

- `SwitchToThisComputer` first saves `Library = ThisComputer` to prefs.json, then closes the server library, then
  starts the built-in one. A close of the app at any point after the click opens This computer next time.
- It skips `Player.EndPlay()` (the 2 s wait to report the play) while `Shell.Offline`. No request goes to the old
  server: no logout, and session.json stays as it is, for switching back.
- If the built-in server can't start, its "Coral can’t start" page shows with "Connect to a server", as today.
- A request of the closed library that fails late (a page still loading, Settings' server rows) no longer puts the
  new library offline: `PageViewModel.EnsureLoaded` and Settings ignore a failure when the shell's API changed
  meanwhile, and `Close()` clears Offline only after the API is gone. Found by the embedded switch test: the old
  Settings page reloaded on the dead server and showed the card over This computer for up to 5 s.
- Sign out while offline: no 2 s wait and no logout request. The session file is deleted and the sign-in page opens.
  The server's session ends when its token expires.

### 4. One place decides at start (`ShellViewModel.Start`)

prefs.json's `Library` is the only choice. session.json holds the server's tokens only. Start already follows this;
the plan keeps it and tests every case:

| prefs.json `library` | session.json | Start opens |
|---|---|---|
| ThisComputer (device and owner known) | a server's session | This computer, Home. The session stays for switching back. |
| ThisComputer (no device yet) | any | "Use this computer" starts, as on the first start |
| Server | a server that doesn't answer | Home with the card and its Settings button |
| Server | none | the sign-in page with the saved server and "Use this computer" |
| none (older builds) | a server's session | that server |

A start never waits for the server: Home and the sidebar load in the background, as now.

### Copy (before → after)

- Card above a page: — → "Settings" (button)
- Offline pill popover: — → "Settings" (button)
- Settings account line while the server doesn't answer: "127.0.0.1:43043 · Admin" (never showed, the page failed) →
  "127.0.0.1:43043"

No other new text.

### Design rules (`docs/design/web/README.md`)

Add to "Settings" and "Offline on desktop": the server rows at .4 and disabled while the server can't be reached,
and the Settings button on the card and in the popover.

## Files

- `src/clients/Coral.Desktop/ViewModels/Settings.cs`, `Views/SettingsView.axaml(.cs)`
- `src/clients/Coral.Desktop/ViewModels/States.cs`, `Views/MainWindow.axaml(.cs)`
- `src/clients/Coral.Desktop/ViewModels/ThisComputerShell.cs`, `ViewModels/ShellViewModel.cs`
- `docs/design/web/README.md`
- Tests below.

## Tests

- `tests/clients/Coral.Desktop.Tests` (fake API, `ViewShell.Create`):
  - Settings with `Me()` and the others throwing an unreachable `CoralApiException`: the page shows content (no
    Error), Library, Appearance and Sign out are enabled, Sessions and the Server rows are disabled, the shell is
    Offline.
  - Settings with an API that never answers (a task that never completes): the page shows at once.
  - The real API client on a saved server that refuses the connection, and on one that takes it and never answers:
    the gear opens Settings and its rows (Library, Sessions) are drawn within one second in both cases.
  - The server answers again (`Me()` succeeds, the shell goes online): the rows fill and are enabled.
  - The card's Settings button opens Settings with the focus on Library.
  - A view test that draws Settings offline (PNG with `CORAL_VIEW_OUT`) for the screenshots.
- `tests/clients/Coral.Desktop.EmbeddedTests` (real built-in server):
  - Signed in to a server on a free port with nothing on it: Settings › Library › This computer opens Home on the
    built-in server, with no logout request and session.json unchanged. Then back to the server: the saved session
    opens (and shows the card).
  - prefs.json says ThisComputer right after the click, before the built-in server is up (the close-right-after case).
  - Start with the two files disagreeing: each row of the table above, with a new shell on the same app-data folder.
- The real app at the end, as in "In the app now", mouse only: connect, stop the server, card › Settings › Library ›
  This computer, then close and open the app again, and switch back to the server once it runs again.

## Web and iPhone (checked, not changed)

- Web: Settings renders from the signed-in user in memory; each server part (devices, folders, analysis, versions)
  loads on its own, so with the server gone the page still shows with empty values and the "Can’t reach the server."
  card. The web app is served by the server, so a reload with the server gone gives the browser's own error. I read
  the code; the box has no Coral.Web node_modules (gap desktop-box-no-web-node-modules), so I couldn't run it. I will
  try to run it once more at the end and say what I saw.
- iPhone: Settings is a sheet built from the app's state. It always opens; the server version reads its error, Hidden
  from recommendations is greyed offline, and Sign out opens the sign-in screen. There is no "this computer" choice.

## Open questions

- The button label "Settings": it opens Settings with Library focused. "Library" would be closer to the row but reads
  like the music pages. I chose "Settings".
- Sign out offline sends no logout, so the server keeps that session until its token runs out. The alternative is a
  sign-out that waits for a server that isn't there. I chose not to wait.
