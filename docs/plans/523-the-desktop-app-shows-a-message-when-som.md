# 523: The desktop app shows a message when something unexpected goes wrong, and keeps running when it can

## In the app now

I ran the unchanged app (debug build, Linux, Xvfb) and made it fail from outside with a .NET startup hook. Each run had its own
data folder. "With a handler" is the same app with a small `Dispatcher.UIThread.UnhandledException` handler added by the hook.

| What I did | Now | With a handler |
|---|---|---|
| Error in a real click | The window is gone, exit 134, stack in the log | Keeps running |
| Error in a posted action | The same | Not run |
| Error in an `async void` | The same | Not run |
| Error in `Render` | The same | Keeps running, the window still draws, one error |
| Error in layout | Not run | Keeps running, two errors |
| Error in a window's resize event | Not run | Keeps running |
| The same exception object thrown twice | Not run | **Ends the app** (exit 134) |
| Error on another thread | Exit 134, stack in the log | No handler can stop it |
| Native fault (`strlen(8)`), `abort()` | Not run | Exit 139 and 134, **nothing in the log** |
| `kill -9` | Not run | Exit 137, nothing in the log. It looks like a native fault from inside |
| `Dispatcher.InvokeAsync` that fails | Keeps running, logged later as "unobserved task" | |
| Error on Avalonia's drawing thread | Keeps running, **nothing in the log** | |
| The data folder can't be made | Exit 134 before the log opens | |
| No display | Exit 134, in the log | |
| `prefs.json` damaged | Starts as new. **The next save overwrites the user's settings** | |

Nothing told the user in any of these.

Avalonia 11.3.23's source explains two of them:
- `Dispatcher.ExceptionFilter` marks an exception in its `Data` and refuses one it has seen. A failed task that is awaited twice
  gives the same object twice. With the mark removed in the handler, the app survived the second throw.
- The drawing thread (`ServerCompositor`, `RenderLoop`) catches its errors and sends them to Avalonia's logger. Coral's
  `LogToTrace()` does not write to coral-desktop.log.

Input reaches the handler on every system (`TopLevel.HandleInput` uses `Dispatcher.Send`). Some other window messages don't
go through the dispatcher. An error there leaves the main loop and ends the app (case 2).

Not run: Windows and macOS. This box has only Linux.

## Goal

1. An error on the window's thread is logged and the app goes on. A toast says so.
2. After a crash, the next start says so once.
3. When Coral can't open its window, the system's message box says so.

Nothing is sent anywhere. No stack traces on screen.

## Design

Drawn on this branch with real music, in dark and light: `ViewModels/Problems.cs`, `ProblemsViewTests` (CORAL_VIEW_OUT).
Nothing calls it in the app yet.

- **Something went wrong:** a 48px toast with the warning glyph and a "Show log" pill in the Pill fill. 4 seconds, longer while hovered.
- **Coral closed unexpectedly**, two options:
  - **A (recommended):** the same toast. It stays until Show log, Esc, or until music plays. It also works on the sign-in and welcome pages.
  - **B:** the 420 dialog with Show log and Continue. It covers the app at each start after a crash, and needs a signed-in user.
  - The build deletes the option that isn't chosen.
- **Settings can't be read:** the same toast with a second line.
- **The toast moves in `MainWindow.axaml`:** it was inside the signed-in frame, so nobody saw it on the sign-in, welcome and setup
  pages. It is now over every page. It keeps its place over the player bar. With a dialog open, a toast is now above the scrim.

### Copy

| Where | Before | After |
|---|---|---|
| Toast, error survived | — | Something went wrong |
| Toast (A) or dialog title (B), next start | — | Coral closed unexpectedly |
| Dialog body (B only) | — | The log has the details. |
| Toast, settings | — | Coral can’t read your settings |
| Its second line | — | Coral now uses the default settings. |
| Pill and button | — | Show log |
| Dialog button (B only) | — | Continue |
| Message box title | — | Coral can’t start |
| Message box, folder | — | Coral can’t write to this folder: \<path> |
| Message box, any other error | — | Something went wrong. The log is here: \<path> |

## What changes

### 1. Errors on the window's thread: `Services/ErrorNet.cs` (new)

- `App.OnFrameworkInitializationCompleted` subscribes it to `Dispatcher.UIThread.UnhandledException`.
- **Log:** the first time, the whole exception with its stack. The same error again (same type and stack) writes only a count, at 10,
  100, 1,000 and so on. Counts are in a `ConcurrentDictionary`, with no locks.
- **Toast:** once per run for the same error. It is posted, and an error while showing it is logged with no second toast.
- **Handled** is set when the window has opened. Before that, case 3.
- It removes Avalonia's mark from the exception's `Data`, so the same object can be caught again. The mark is a plain `object` key that
  Avalonia keeps internal. A test covers it, so an Avalonia update that changes it is seen.
- **Drawing thread:** an Avalonia log sink writes errors to coral-desktop.log, with the same counting. No toast, as Avalonia goes on by itself.
- **Unobserved tasks** stay log only. They come up later, when nobody knows what they belong to. An error the net already logged is not
  logged again (today each is written twice).
- **Player.Run:** one failing engine event ends its loop today, and the next track never starts. Each event gets its own `try`, which gives the
  error to the net. Then the music goes on.

### 2. Coral closed unexpectedly: `Services/RunMark.cs` and `Services/CrashRecords.cs` (new)

`running.json` in the app's data folder holds the process id and the start time. It is written after the single-instance lock.
It is deleted first thing in `desktop.Exit`, and in `Main` after the loop. Every normal close comes by there: the window, Quit, SIGTERM, an update,
the GPU restart. An error while Coral closes is logged only.

At the next start, a mark that is still there says only that Coral didn't close by itself. The message needs proof of a crash:

| How it ended | Proof | Message |
|---|---|---|
| .NET error (any thread) | The `UnhandledException` handler writes `crashed` into the mark | Yes |
| Native fault, Windows | Event log, "Application Error" with this process id, after its start | Yes |
| Native fault, macOS | A new `.ips` report with this process id in `~/Library/Logs/DiagnosticReports` | Yes |
| Native fault, Linux | `coredumpctl` lists this process id | Yes |
| Kill, Task Manager, out of memory, power cut, log out, an installer | None | No |
| A Linux without systemd-coredump, records turned off or unreadable | None | No |

- The lookup runs in the background after the window opens, and once more 10 seconds later, as macOS writes its report late.
- Any error in the lookup is logged and means no message.
- The log gets a line that names the record, since the log itself has nothing about a native fault.
- The event log is read with `System.Diagnostics.EventLog`, which ASP.NET Core already brings. No new package. The first build step checks that
  it is in the Windows package.

### 3. Before there is a window: `Services/MessageBox.cs` (new)

- `Program.Main` subscribes to `UnhandledException` before it opens the log. Today it does so after.
- **Folder can't be written** (the log folder can't be made): the box, then exit code 1.
- **Any other error before the window opens:** log, box, end. The mark is removed when a box was shown, so the next start is quiet.
- Windows: `MessageBoxW`. macOS: `CFUserNotificationDisplayAlert`. Both are `[LibraryImport]`s or `[DllImport]`s in this one wrapper.
  Linux has no system box: `zenity`, else `kdialog`, else stderr.
- No box for `--package-check` and `--update-from`, which CI runs.
- **Damaged settings don't stop Coral**, so the toast says it and no box shows. `PreferencesStore` moves the file to `prefs.broken.json` before
  anything saves, and logs the whole error. When the file is there but can't be opened, Coral saves no settings in that run.

### Rules

`docs/design/web/README.md`: the new toasts under "Toasts and banners" and a short "Errors" part under "Desktop".

## Tests

The net must never hide a bug from the tests: an assembly-wide xunit `BeforeAfterTestAttribute` fails any test in which the net caught
something, in both desktop test projects. The tests of the net say which error they expect.

- **In the headless app** (`ErrorNetTests`): an exception in a real click (`window.MouseDown`), a posted action, an `async void`, a `Render`
  and a layout. Each is in the log once with its stack, one toast shows, and the window still answers a click.
- The same error 1,000 times: one toast, one stack, four log lines. The same object twice. An error on the drawing thread is in the log.
- An engine event that throws: the next event still plays the next track.
- **As child processes** (`CrashTests`, with a small runner, as `Coral.Api.EmbeddedTests.Runner` does):
  - an error on another thread: the mark says `crashed`, and the next start shows the message once, then never again;
  - `abort()`: the message shows with a fake crash record, and not without one;
  - SIGKILL, SIGTERM and a normal close: silent;
  - a data folder that can't be made: exit code 1 and the box's text (the box is replaced in tests).
- `raise(SIGSEGV)` is no use for a native fault: .NET ignored it here. `abort()` ends the process.
- **Crash records:** the parsers on sample texts of the event log's XML, an `.ips` file and `coredumpctl`'s JSON.
- **Settings:** a damaged file becomes `prefs.broken.json` and is unchanged. An unreadable one is not overwritten.
- The startup hook runs again on the finished app, for the table above.

CI runs these on Linux only. The message boxes and real crash records on Windows and macOS need one check by hand with a try copy. I can't do that here.

Already run on this branch: 175 view tests around the toast, zoom, offline, setup and sign-in pages. All passed.

## Open questions

1. Toast (A) or dialog (B) for the next start? I recommend A.
2. On a Linux without systemd-coredump, a native fault stays silent. I assume that is right, by "stay silent when unsure".
