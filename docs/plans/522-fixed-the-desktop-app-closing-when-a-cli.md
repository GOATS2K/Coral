# Fixed the desktop app closing when a click fails

Every action in the desktop app goes through one place that logs the whole error and tells the user. A message from
another device can't end the app. A test runs every command of every page and finds the next one by itself.

## In the app now

There is no screen in the box, so I ran main's real shell and pages in the headless test app, on a fake API. A trial
test opened all pages with good answers, then made the API fail, and ran 323 commands and menu items, each on a new
shell. A second trial sent hub messages from another thread, as SignalR does.

| What failed | App closes | Errors nobody saw |
| --- | --- | --- |
| The server is gone, 404, broken JSON | 0 commands (#464 fixed the artist page) | Home, a playlist and Playlists each lose one on Try again |
| An unexpected error (`InvalidOperationException`) | 37 commands | about 100 |
| No session any more (`Api` is null) | 35 commands | about 100 |
| Bad hub messages | in 12 places in the code | none |

- The 37 are Try again on almost every page, the hearts, Play and Shuffle on the artist page, Shuffle on Tracks, Scan
  all, Sign out all other sessions, Keep apart, Undo of a merge, Export of a tracklist, and Recommend again.
- **A real case, with no broken message:** another device sends Add to queue or Play next for a track the server doesn't
  have. The server sends the command on with an empty track list, `Player.PlayTracks` calls `Math.Clamp(0, 0, -1)`, and
  the app closes.
- The other hub crashes: the same id twice in the order before shuffle, `StartIndex` below 0, a queue with no items or
  with an empty entry, a track that is null, and each message without its fields.
- **A 404 on a click says nothing:** `Shell.Failed` only writes a log line. The heart jumps back, or Play does nothing.
- A log line often has only the message, with no type and no stack.

The trial did not cover the dialogs, nor four commands that need typed text first. The real test will.

## What changes

### 1. One way to run an action that can fail

A new small class, `Services/Guard.cs`, holds the only general catch:

- `Guard.Run(call, what, tell)`: runs it, logs `[Coral] <what>: <the whole exception>`, then calls `tell` when there is
  someone to tell. A cancelled call runs its rollback and shows nothing.
- `task.Forget(what)`: the same for work nobody waits for. It replaces `_ = Something()`.
- `Guard.Text(e)`: the words for an error, in one place (see "Words").

Who uses it:

- `Shell.Guarded` becomes `Guard.Run` with the toast, and still runs its rollback, now for every exception.
  `PlayFromServer` and `PlayThenFill` use it too. A click uses `Guarded`.
- `PlayFromServer` takes an optional text for its toast, as the web's `playFromServer` does. The Tracks page passes the
  two lines from `docs/design/web/README.md`. The log still gets the whole exception.
- The 32 async commands: the hearts, Retry, Add music folder, the GPU group and the others go through `Guarded`. A
  command that is only a call to `Guarded` or `PlayFromServer` stays as it is.
- Dialogs keep their inline error line. Their `catch (CoralApiException)` becomes `Guard.Run` with "set Error".
- Pages: `EnsureLoaded` and `Refresh` also take an unexpected error. The page shows its error state with Try again.
- Home, Playlist and Playlists start two requests at once. They wait for both, so the second failure is seen.
- The 9 `async void`: `ImageStore` turns every failed or damaged cover into "no cover" with a log line, which covers
  `Lighting`, `Cover`, `CardTile` and the header band's source. `Tick`, `SaveVolume`, the band's `Build` and Downloads'
  Change location use `Guard`.
- `TracklistDialogs.Copy` (a locked clipboard) and `Save` go through `Guarded`.
- What can't fail says so in one line: `// Can't fail: ...`.

`Shell.Failed` stays for work in the background: the offline state or a log line, with no toast.

### 2. A message from another device never ends the app

In `RemoteControl`:

- Messages are checked before they touch anything: a missing list reads as empty, an empty entry is left out, and a
  missing state, queue or command is a bad message. `StartIndex` outside the list starts at 0, as today above the list.
- The same item id twice: the second entry gets its own id, so Next, Move and Remove find the right one.
- `OnUi` runs every message through one catch. A failure logs the whole message as JSON with the exception, puts the
  mirrored state, queue and revisions back, and calls `Register` once to get the state again. A bad answer to that
  `Register` is only logged, so it can't go round in circles.
- The new state is built in full before `Player` changes, so the player stays as it was.
- SignalR drops a message it can't read, and today says nothing because no logger is set. Both hubs get a logger that
  writes warnings and errors to Coral's log.
- `LibraryUpdates.OnUi` (scans, library changes) gets the same catch and log.

In `Player`:

- `Unshuffle` ranks with the first place of an id, with no `ToDictionary`.
- `PlayNext` and `Enqueue` return at once for an empty list, and `PlayTracks` accepts one.
- I read the rest of the queue code for trusted indexes. `_queue[i]` after an await and the engine's `PlaylistPos` get a
  check that the index is still in the queue.

No locks: all of this state stays on the window's thread.

### 3. Tracklists

- `EditTunes`: a save starts whatever the one before did. An unexpected error puts the list back and shows today's
  "Couldn’t save the tracklist. Try again."
- Web, `lib/mixes.ts`: `last.then(run, run)`. The Undo in the same function has the same chain, so it gets the same fix.
  That is two lines, not one.

### 4. The rule in CLAUDE.md, under Code rules

> **Coral.Desktop, actions that can fail:** a click runs through `Shell.Guarded` or `Shell.PlayFromServer`, work nobody
> waits for through `.Forget("what")`. Both log the whole exception. Anything else says `// Can't fail: <why>` in one
> line. No empty catch. `EveryCommandTests` runs every command with a failing API.

## Words

| Case | Before | After |
| --- | --- | --- |
| A click, the server is gone | the Offline pill or card | the same, and the toast "Couldn’t reach the server." |
| A click, the server says no (404, 403 and others) | nothing | a toast with the server's message |
| A click, the server's answer can't be read | nothing | a toast: "Coral couldn’t read the server’s answer. Update the app and the server." |
| Tracks page, Play or a click on a row fails for any reason | nothing, or the Offline pill or card, or the app closes | "Can’t play. Try again." (and the pill or card when the server is gone) |
| Tracks page, Shuffle fails for any reason | the same | "Can’t shuffle. Try again." (and the pill or card when the server is gone) |
| The disk is full | the app closes, or the system's own text | "This computer is out of space." |
| Anything unexpected, on a click, a page or a dialog | the app closes, or nothing | "Something went wrong." |

The two Tracks lines are the design rule for that page and win over the other rows there. All lines are in Coral today.
"Something went wrong." and the two Tracks lines are in the web app, the others in the desktop app. The toast looks as it
does now.

## Files

- New: `src/clients/Coral.Desktop/Services/Guard.cs`
- `ViewModels/`: `Menus.cs` (`Guarded`), `ShellViewModel.cs`, `States.cs`, `PageViewModel.cs`, `Pages.cs`,
  `LibraryPages.cs`, `ArtistDiscography.cs`, `NowPlayingViewModel.cs`, `Dialogs.cs`, `ArtistNames.cs`, `Settings.cs`,
  `SetupViewModel.cs`, `SignInViewModel.cs`, `Gpu.cs`, `Mixes.cs`, `Recommendations.cs`, `LibraryUpdates.cs`,
  `ThisComputerShell.cs`, and one-line changes where a `_ =` stands
- `Playback/`: `RemoteControl.cs`, `Player.cs`, `HubConnections.cs`
- `Services/`: `ImageStore.cs`, `Downloads.cs`
- `Views/`: `TracklistDialogs.axaml.cs`, `DownloadsView.axaml.cs`, `MusicFoldersView.axaml.cs`, `SetupView.axaml.cs`,
  `Decorations.cs`
- `src/clients/Coral.Web/src/lib/mixes.ts`
- `CLAUDE.md`
- Tests: `EveryCommandTests.cs`, `EveryHubMessageTests.cs`, `FailingApi.cs`, `GuardTests.cs`, and cases in
  `RemoteControlTests.cs`, `PlayerTests.cs` and `MixTests.cs`

No page is rewritten. No server, API or iPhone change.

## How I will test it

**`EveryCommandTests`** (nobody adds a page or command by hand):

- It finds every `PageViewModel` in the app by reflection and makes its arguments by type. A page it can't make fails the
  test with its name.
- `FailingApi` stands in for `ICoralApi`. While it works, it builds answers from the return types, so a new endpoint needs
  nothing. When it fails, it calls the real `CoralApi` on a handler that is unreachable, answers 404, or sends broken
  JSON. Two more kinds: an unexpected error, and no session.
- Each page opens twice: with the API failing from the start, and with it failing after the page has loaded. Without the
  second, the lists are empty and Play has nothing to do.
- It runs every command it can reach from the page and the shell, every menu item, and every command of a dialog that
  opens, with its text fields filled. A command that couldn't run fails the test unless it is on a short list with a reason.
- It fails when an exception reaches the dispatcher or a task goes unobserved, and names the command.
- The trial took about 25 s for each kind of failure. I will keep the whole test under 2 minutes.

**A test over the source** looks for what the first one can't reach (code in views). It fails on `async void`, an async
event handler, or `_ = Something()` that has no `Guard`, `Forget` or `Guarded` and no `// Can't fail:` line, and on an
empty general catch.

**`EveryHubMessageTests`**: every method of `IPlaybackHubEvents` and every `PlaybackCommandKind`, found by reflection, in
these cases: a track twice, an item id twice, a track the server doesn't have, an index out of range, an empty queue, and
missing fields. They are sent from another thread. Nothing reaches the dispatcher, the player stays as it was after a bad
message, the state is asked for once, and the right copy of a repeated track plays.

**Others**: the Tracks page's two toasts for each kind of failure, a failed save followed by a good one (`EditTunes`), a locked clipboard, a full disk, and your `CrashProbe`
cases. For the web fix I run lint and the tracklist browser tests, and make one save fail before the next.

**By eye**: the toasts on a real page from the `coral` server, as headless screenshots. Then the whole desktop suite, in
parts, because the box has 3 GB.

## The web player and the iPhone

I read their code for this plan and will run what I can before the PR. I don't change them here.

- **Web:** SignalR's JavaScript client catches an error in a handler and logs it, so the page stays. `setShuffle` uses a
  `Map`, so an id twice is fine. One bug: `PlayTracks` uses `startIndex` on the list after missing tracks were left out,
  so a missing track before the chosen one starts the wrong track.
- **iPhone:** `unshuffle()` in `Player+Engine.swift` builds `Dictionary(uniqueKeysWithValues:)` from another device's
  order. The same id twice ends the app. And `PlayTracks` looks the start track up by id, so the first copy of a repeated
  track plays. Both need a task of their own.

## Decided at approval

1. **"Something went wrong."** is right, in one constant. #523 shows a toast with these words. What the user approves there
   wins.
2. **The toast also shows when the server is gone.** One toast for one click, never two for the same failure. While the
   server restarts on purpose there is no toast.
3. An action with its own failure line keeps it for every kind of error: Start radio, moving in a playlist, the merge
   dialog, the tracklist and the Tracks page.
4. A cancelled call still runs its rollback. A `tell` or a rollback that throws is logged and goes no further.
5. A second entry with the same item id gets a made-up id that stays the same when the same queue comes again. An action
   on it while another device plays does nothing there but a log line.
6. Dialogs keep the longer line for an unreachable server.
7. The two empty catches on Playlists get a log line, and the source test finds those too.
8. This goes in before #524, so `Downloads.cs` changes as little as possible.

## As built

- `ViewModels/Menus.cs` has `ShellViewModel.Tell`, the one toast for a failure. `Guarded` and the actions with their own
  line call it.
- `Playback/HubMessages.cs` holds the checks of a message. A track without a title, an album or artists counts as one the
  server doesn't have.
- The source test is `GuardSourceTests.cs`. It finds every catch that drops its error. `// Can't log: ...` (the log file's own
  errors) and `// Not a failure: ...` say why one may.
- A cancelled Play on call also closed the app: a command throws it on the window's thread. It is logged now.
- Sign out's request to the server could fail with nobody looking. `EveryCommandTests` found it.
- `EveryCommandTests` takes about 1 min 40 s, `EveryHubMessageTests` about 35 s.
- Web: a test in `e2e/mixes.spec.ts` breaks one save and makes the next.
- #524 went in first and split the downloads into a worker, a list and snapshots. Its new files follow the rule here too:
  clicks on a download go through `Guarded`, and its catches log.
