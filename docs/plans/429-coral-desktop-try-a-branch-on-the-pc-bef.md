# 429: Coral.Desktop, try a branch on the PC before it merges

## Goal

A desktop task's page gets the install button from kiruna #428 (`deploy: desktop`). On saturn, the user's Windows PC,
it builds the task's reviewed commit of Coral.Desktop for win-x64, puts libmpv next to it and starts it. The try copy
runs beside the user's own Coral.Desktop and never touches it, its data or the server on port 5031. Nothing waits for
the user: the task still goes to the PR after review.

## How it fits #428

kiruna's worker (in WSL on saturn) clones the reviewed commit into `<jobsDir>/deploys/<task>/repo`, then runs the
machine.yml script as `<script> check` and `<script> install <clone>`, with `KIRUNA_TASK_ID` and `KIRUNA_COMMIT`. It
shows the script's last lines.

A `.ps1` file is not a program WSL can start, so machine.yml points to a small bash shim. The shim calls Windows
PowerShell 5.1 through interop. All the work is in the `.ps1`.

## What changes

### 1. `.kiruna/areas.yml`
- desktop gets `deploy: desktop` and `qa: false` (written out, so a deploy never turns on a QA hold).
- The header's QA comment and the desktop comment say desktop has a deploy, the install on saturn, and no QA hold.

### 2. `.kiruna/try-desktop.sh` (new, bash, runs in WSL)
- `check`: fails with a line when `powershell.exe` or `wslpath` is missing, else runs `try-desktop.ps1 check` (the one
  next to the shim).
- `install <clone>`: runs the clone's own `.kiruna/try-desktop.ps1`, so a branch's change to the script is what runs.
- **How the path gets across**: `wslpath -w <clone>` gives `\\wsl.localhost\<distro>\…\deploys\<task>\repo`. The shim
  passes it as an argument. `KIRUNA_TASK_ID`, `KIRUNA_COMMIT` and `CORAL_TRY_COMMIT_DATE` (`git log -1 --format=%cI`
  in the clone) go over with `WSLENV`. Interop keeps the exit code and the output.
- Command: `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File <ps1 as a Windows path> …`.

### 3. `.kiruna/try-desktop.ps1` (new, Windows PowerShell 5.1)
Everything lives in `%LOCALAPPDATA%\Coral Try\`, apart from the user's `Coral Desktop` and `Coral` folders:

| Folder | What |
|---|---|
| `src\` | a local copy of the clone (building on the `\\wsl.localhost` share is slow) |
| `builds\<task>-<sha7>\` | the published app, one per install |
| `data\` | `CORAL_DESKTOP_DATA`: session, preferences, logs, downloads, and so its own single-instance lock |
| `data\server\` | `CORAL_Paths__Data`: the built-in server's config and data, once task 419 adds it |
| `libmpv\win-x64\` | `libmpv-2.dll` and `licenses\`, put there once (see open questions) |
| `install.log` | the last install's full output |

`check` exits 0 when: Windows PowerShell runs, `dotnet --list-sdks` has an 11.x SDK, and `libmpv\win-x64\libmpv-2.dll`
exists. Otherwise it prints one line saying what is missing and exits 1.

`install <checkout>`:
1. Checks `KIRUNA_TASK_ID` (digits) and `KIRUNA_COMMIT` (hex).
2. `robocopy <checkout> src /MIR /XD .git bin obj node_modules`. Excluded folders in `src\` stay, so `obj\` keeps the
   restore between installs.
3. `dotnet publish src\src\clients\Coral.Desktop -c Release -r win-x64 --self-contained false -o builds\<task>-<sha7>`
   with `-p:CoralLibmpvDir=<Coral Try>\libmpv/` (a `/` at the end, so no `\"` reaches the command line), `-p:SourceRevisionId=<commit>`, `-p:CoralCommitDate=<date>` (no `.git`
   in the copy) and `-p:CoralTryTask=<task>`, with `--disable-build-servers` so no MSBuild node, VBCSCompiler or Razor server
   outlives the install and holds the script's output. It also passes `-p:SkipEssentiaBuild=true -p:SkipFrontendBuild=true
   -p:SkipSwaggerGen=true`. They do nothing today. Once task 419 makes Coral.Desktop reference Coral.Api, they keep the
   Essentia C++ build, bun and the swagger tool out of the try build. The swagger step only writes openapi.json into
   the throwaway `src\` copy, and nothing is committed from it, so skipping it is safe here. Its output goes to `install.log`. On failure the script prints the last
   30 lines.
4. Closes the last try copy: `Coral.Desktop.exe` processes whose `ExecutablePath` is under `Coral Try\builds\`, matched
   by path prefix with a trailing `\`, case-insensitive. `CloseMainWindow()`, wait 10 s, then `Stop-Process`. The
   user's own Coral has another path, so it is never matched. Nothing touches port 5031.
5. Starts `Coral.Desktop.exe` from the new build with `CORAL_DESKTOP_DATA=<Coral Try>\data` and
   `CORAL_Paths__Data=<Coral Try>\data\server`, set with `$env:` before `Start-Process`. `Start-Process` has no
   `-Redirect` option: with one, the app inherits the script's output handles, and kiruna (through WSL interop) waits
   until the app closes. Without, it returns at once (the user tested this through WSL on saturn). The second one does nothing today. Once task 419
   runs `CoralHost.StartEmbedded` in the app, it gives the try copy's built-in server its own config and data, so
   "Use this computer" can't open the user's library in `%LOCALAPPDATA%\Coral` or share a folder with their 5031 server.
6. Waits up to 15 s for a main window. If the process ended, prints the last 20 lines of
   `data\logs\coral-desktop.log` and exits 1.
7. Removes every folder in `builds\` except the new one. A folder that is still in use stays and is named in the log.
8. Last lines: the build, its time and the started copy.

The sign-in stays between installs because `data\` stays. The user signs in once.

The file ends with `if ($MyInvocation.InvocationName -ne '.') { Main $args }`, so tests can dot-source the functions.
The logic is in small functions with no Windows calls: paths, argument checks, publish arguments, which processes are
try copies, which builds to remove, last lines of a file.

### 4. The window title (Coral.Desktop)
- `Coral.Desktop.csproj`: when `CoralTryTask` is set, an `AssemblyMetadata("CoralTryTask", "<task>")`. It is built in,
  so the title stays right however the copy is started.
- `Services/TryCopy.cs` (new): reads the metadata. `TitleFor(string? task)`.
- `MainWindow` and `MiniPlayerWindow` set `Title` from it. Normal builds keep "Coral". Nothing else changes.
- On Windows the app draws its own caption, so the title shows in the taskbar, Alt-Tab and the taskbar preview.

### 4b. A try build never uses the user's data (the user's addition)
A try build can also be started by hand: a pinned taskbar icon, or the exe in its folder. Then it has no variables.
- `AppData.Override`: a build with a `CoralTryTask` and no `CORAL_DESKTOP_DATA` uses `<local app data>\Coral Try\data`,
  the same folder the script gives it. `CORAL_DESKTOP_DATA`, when set, still wins.
- `TryCopy.KeepServerDataApart()`, first in `Main`: in a try build with no `CORAL_Paths__Data`, it sets it to
  `<AppData.Root>\server`, so task 419's built-in server reads it.
- The log's start says where a try copy keeps its data: `[Coral] try copy of task 429: data in …, server data in …`.
- Normal builds change nothing.

### 5. `.kiruna/README.md`
- "QA: preview and Install on iPhone" becomes "QA: preview and installs". The desktop line says what the button does,
  where the try copy lives, that it closes only the last try copy, and that it keeps its sign-in.
- The machine.yml line, with no personal paths:
  `deploy: { desktop: <a Coral checkout on the machine>/.kiruna/try-desktop.sh }` (the same shape as the ios line;
  the agent that adds it on saturn checks kiruna's machine.yml format).
- One-time setup: the .NET 11 SDK on Windows, and `libmpv-2.dll` with `licenses\` in `%LOCALAPPDATA%\Coral Try\libmpv\win-x64\`.
- **For task 419 (built-in server)**: a try copy must not open the user's real library or server data folder. The
  script already starts it with `CORAL_Paths__Data=<Coral Try>\data\server`, and 419 must keep honouring that
  variable. The built-in server must not use port 5031 or the user's `%LOCALAPPDATA%\Coral` folder. The publish
  already skips the Essentia, frontend and swagger steps that Coral.Api brings in.

## Copy

| Where | Before | After |
|---|---|---|
| Window title, try copy only | Coral | Coral (try 429) |
| Mini player title, try copy only | Coral | Coral (try 429) |
| Script: check fails | — | No .NET 11 SDK on Windows. |
| | — | No libmpv. Put libmpv-2.dll in `<folder>`. |
| Shim | — | powershell.exe is missing. |
| Script: install | — | Building task 429 (abc1234). |
| | — | Build failed. Last lines of the build: |
| | — | Built in 1 min 12 s. |
| | — | Closing the last try copy. |
| | — | The last try copy did not close. |
| | — | Coral (try 429) is open. |
| | — | Coral closed after it started. Last lines of its log: |
| | — | Could not remove `<folder>`. It is in use. |
| | — | No task number. |
| | — | No commit. |
| | — | No checkout at `<folder>`. |
| | — | Could not copy the branch. |
| Script: check passes | — | Ready. |
| Script: wrong call | — | Use: try-desktop.ps1 check \| install `<checkout>` |
| Shim | — | wslpath is missing. |
| | — | No .kiruna/try-desktop.ps1 in `<folder>`. |
| | — | Use: try-desktop.sh check \| install `<checkout>` |

## Files

- `.kiruna/areas.yml`, `.kiruna/README.md`
- `.kiruna/try-desktop.sh`, `.kiruna/try-desktop.ps1` (new)
- `.kiruna/try-desktop.test.ps1`, `.kiruna/try-desktop.test.sh` (new)
- `src/clients/Coral.Desktop/Coral.Desktop.csproj`, `Program.cs`, `Services/AppData.cs`, `Services/TryCopy.cs` (new), `Views/MainWindow.axaml.cs`,
  `Views/MiniPlayerWindow.axaml.cs`
- `tests/clients/Coral.Desktop.Tests/TryCopyTests.cs` (new)

## Tests

- `pwsh -NoProfile -File .kiruna/try-desktop.test.ps1` (pwsh 7 is in the box; no Pester needed): dot-sources the
  script and checks the pure functions. Paths from a given `LOCALAPPDATA`. Task and commit checks. The publish
  arguments, with the three Skip properties. The start environment: `CORAL_DESKTOP_DATA` and `CORAL_Paths__Data`
  under `Coral Try\data`, never the user's `Coral Desktop` or `Coral` folders. Try-copy matching: a try build matches; the user's `Coral Desktop` path, `Coral Try\buildsX\` and a
  different case all behave right. Old builds: all but the new one. Last lines of a short and a long file. The script
  uses only 5.1 syntax; a grep in the test fails on 7-only syntax (`??`, `?.`, ternary, `&&`).
- `bash .kiruna/try-desktop.test.sh`: a fake `powershell.exe` and `wslpath` on PATH check the shim's arguments,
  `WSLENV` and exit codes for `check` and `install`.
- `TryCopyTests`: `TitleFor(null)` is "Coral", `TitleFor("429")` is "Coral (try 429)"; a test build without the
  property has no task. The data folders of a try build and a normal build, with and without `CORAL_DESKTOP_DATA`
  and `CORAL_Paths__Data`. The script's folders match the app's.
- The script test checks there is one `Start-Process` with no `-Redirect`, and the two `$env:` lines.
- A Linux build with `-p:CoralTryTask=429`, started with no variables, with `CORAL_DESKTOP_DATA`, and with both: its
  log lands in the try folder each time.
- A cross-publish in the box (`dotnet publish -r win-x64 -p:CoralTryTask=429`) to check the arguments and the
  metadata. Its time goes in the PR as a reference.

## Must be tried on saturn (listed in the PR)

1. The machine.yml line; `check` exits 0.
2. Install from the task page: the build time, and that the window says "Coral (try 429)".
3. The user's own Coral keeps running and keeps its sign-in while the try copy runs.
4. Sign in once in the try copy, install again: the old copy closes, the new one opens signed in, `builds\` holds one folder.
5. The install ends while the app stays open (the task page shows the result, and the app keeps running). No
   `dotnet` or `VBCSCompiler` process is left from the build.
6. Playback works (libmpv found next to the exe).
7. A failing build shows the build's last lines on the task page.
8. Close the try copy and start its exe by hand from `Coral Try\builds\…`: it opens signed in, with its own data.

## Open questions

1. **libmpv.** Settled: the agent on saturn puts it in place. No release has a libmpv, and building it needs Docker and a long first build. Assumed: the agent puts the
   CI's `libmpv-win-x64` artifact (libmpv.yml on main) in `Coral Try\libmpv\win-x64\` once, when it adds the machine.yml
   line. A branch that changes `src/tools/libmpv-build` still gets that cached library.
2. **The shim.** Settled: the user is fine with it. kiruna starts the machine.yml path as a program, so it needs the `.sh` shim. If the worker
   can run `powershell.exe -File …` itself, the shim can go.
3. **machine.yml format.** I can't read the kiruna repo here. The README line copies the ios shape. The agent on saturn checks it.
4. **Started by hand.** Settled by the user: a try build picks the Coral Try folders by itself (4b).
5. **CI.** The script tests are not in a workflow, since this task changes `.kiruna` only. They could join
   `dotnet.yml` later (GitHub's Ubuntu runners have pwsh).
