# 518: adding music is a short wizard

This is #490's plan (e46bd21d), taken over with its answers. The three pictures are made. They wait for the user's yes.

Puts the finished design (`design/add-your-music`, 19a64526) on the real server (#489), in Coral.Web and Coral.Desktop.

## In the app now

This was done for #490, on the same code as this branch started from. For #518 I opened Home and Music folders
again on this branch: Home still shows no scan, and Music folders still has the old add row.

I ran the server of #490's branch on a copy of the test library (`/music`, 300 tracks), a second server with no data, and the
design branch beside them. I opened them in a browser, dark and light, at 1280×800, 1280×560 and 390×844. I read
Desktop's code and did not run it.

| I did | I saw |
|---|---|
| Settings › Music folders, typed `/nope` and Add | "That folder doesn't exist on the server." under the card. The path has to be typed from memory |
| Typed `/music` | "That folder has already been added." |
| Typed a folder with 3 files | It is added at once, and its row reads "Scanning · 0 of 3", then "3 tracks". No question about albums without a name |
| Clicked a folder's row | Nothing. The row is no button |
| First setup, step 2 | One field with "/path/to/music", Add and Done. Done works with no folder. No way to look through the server's folders |
| The design, Settings | As described in the task. At 560 px high the folder list shrinks to 76 px, "Your folders" to one row, and the buttons stay in view |
| The design, first setup | The page scrolls when it is taller than the window. At 1280×800 with a picked folder, Done is below the edge |
| #489's API | The folder list, the count and the batch answer as the task says. `/root` gives 400 "Coral can’t open this folder.", a missing folder 404 |

Two gaps in the design that the real server shows:

- **Up one folder** goes from `/music` to the list of drives, which on Linux is the single row `/`. It must go to `/`.
- **After a Done with problems** the first folder with one is in view and has the focus, also with 20 folders and in a low
window. Screen readers say its path and its line once, so "Your folders" is no live region.

**A long path** keeps the folder's own name whole: the start is cut, and a long name wraps. This is for "Your folders", the
folders chosen on this computer, "Music folder" and the rows in Settings, in both apps. The whole path is the tooltip and
what screen readers say. A name in the server's folder list has a tooltip.

**Quotation marks** around a path ("Copy as path" on Windows) come off, also for the list, the count and "In Coral".

**"In Coral" and "Added"** compare paths without case. On a Linux server `/Music` and `/music` are two folders.

One gap in the web app: **Home shows no scan.** With an empty library it reads "Add your music" for as long as the scan
has no album. Only Desktop has the scan card. The task says Done opens Home, "where the scan shows".

## Goal

- One wizard for adding music, the same in Settings and in the first setup, on the web and in Desktop.
- Nothing is added to Coral before Done. Then all folders at once, or none.
- A problem shows at its folder, and everything the user picked stays.
- The design's look and behaviour, with nothing made up left in the code.

One line changes on the server: an empty entry in the batch call answers 400 (500 today). #489 has all the endpoints. `openapi.json`, `schema.d.ts`, `Models.g.cs` and `VERSION` stay as they are.

## The three pictures

Made in code with the real styles and fake data. The code is on this branch and nothing uses it yet.

1. **The error row at a folder** (web, 1280×800 dark and 390×844 light): `src/ui/AddFolder.tsx`. The path, and under it the
   server's line, 13/18 in the error colour, wrapped, in the count's place. The ✕ stays on the path's line. A list with an
   error may grow to 220 px, so three folders fit without scrolling. Without an error it is 176, and 88 in a low window.
2. **Desktop's box with "Use this computer"** (dark and light): `Views/AddMusicView.axaml`, `ViewModels/AddMusic.cs`. Before
   picking, the box holds "Choose folders". After picking several, it lists them with their full paths, and the button is
   under them. Then "Albums without a name", and Add is coral. "Choose folders" again takes the place of the picked ones.
3. **The scan card on the web's Home** (1280×800 dark and 390×844 light): `src/ui/ScanCard.tsx`. Desktop's card, with a
   spinner until the files are counted, then the ring. With an empty library it stands alone under the title.

## How it behaves (both apps)

**The list of the server's folders.** `root-directories` for the empty field, else `list-directories?path=`. While the
user types, Coral asks 250 ms after the last key and drops older answers. A folder that is missing or closed shows the
server's line in the list's place, in the secondary colour. "Up one folder" stays.

**Counting.** Each folder on the list asks `music-folders/count` once a second until `done`. The ✕, Cancel, Done and
closing the page stop the asking, and the server stops its count 10 seconds later. A count that ends with `error` shows
that line at the folder.

**Done.** One `POST music-folders/batch`. The button is busy until the answer, so a double click sends one call.
- 201: the wizard closes. The page gets the new folders from the answer, so their rows show the scan at once.
- 400 with problems: each message goes to its folder, matched by `path` (sent back as we spelled it). Adding or removing
  a folder clears only the messages about two folders (`InsideMusicFolder`, `ContainsMusicFolder`, `Repeated`), since
  they may no longer be true. "Doesn't exist", "can't open" and "already been added" stay at their folder. The next Done
  checks again.
- No answer: Coral may have added the folders all the same. The app reads the music folders again. If all the folders on
  the list are in Coral, the wizard closes as after a 201. If not, or if this read fails too, the message shows and the
  list stays. In the first setup this read runs when the server is back.
- Any other failure: the message goes above the buttons. The list stays.
- A path in the field that was not added is not sent. The design shows this: Add is coral and Done steps back.

**Errors at a folder** (picture 1). The row grows: the path, and under it the message, 13/18 in
the error colour, wrapped. It takes the count's place. The ✕ stays. The colour is the one "Can’t find this folder" has in
Desktop's rows today.

**"In Coral" and "Added"** compare as the server does: without case on Windows and macOS, with case on Linux (`os` from
`system-info`). A separator at the end does not count. This only helps the user. The server has the last word.

**A click on a row** in Music folders opens "Music folder" with the choice. Save sends `PATCH music-folders/{id}`, the
row then shows the scan, and an error stays in the dialog.

**The GPU offer** comes after Done, once the wizard is closed, also when the answer was lost and Coral has the folders.

**The server goes away.** In Settings the wizard stays open with the message. In the first setup "Can’t reach Coral" takes
the form's place as today, and the picked folders are there when it is back.

## Web

- `src/lib/addMusic.ts` (new): the wizard's state as a hook (path, choice, picked folders, counts, errors, `done()`), and
  the path helpers (last part, parent, same path) for `/` and `\`.
- `src/ui/AddFolder.tsx` (started, without the made-up parts): the content, `AddFolder` (dialog), `SetupMusic` (page) and `FolderOptions`.
  `SetupMusic` and `FolderOptions` are still to come. The rest gets its state from the hook.
- `src/index.css`: the design's block and the error row are in. The old add row's rules go (`.set-row.add input`,
  `.auth-row.folder`, `.auth-add`).
- `src/pages/Settings.tsx`: rows are buttons with a chevron, then the row "Add a music folder".
- `src/pages/Auth.tsx`: `AddMusic` keeps "Can’t reach Coral" and owns the wizard's state, so it outlives that screen.
  Its own `GpuOffer` goes: Done opens the app, where `HeldScanOffer` asks, as it does today after a reload.
- `src/ui/ScanCard.tsx` and `src/lib/scans.ts` (new), shown by `src/pages/Home.tsx`: Desktop's scan card, by the rules in
  the README. It sits above the rows from Done until all tracks are in, also when the first albums already show. It goes
  then, and does not wait for the sound analysis.
  - Everyone sees it. The scans come from `/hubs/library`, as on Desktop: `GetProgress` on connect and after a
    reconnect, then the progress, complete and failed events. `src/lib/libraryHub.ts` passes these on. Its
    existing listeners work as before.
  - An admin's Home also reads the folders, with an empty library and with albums in it. That shows "Waiting to scan" for
    a folder held for the GPU answer, also a second large one. No hub event tells of it. It uses `useMusicFolders`, which
    asks every 2 seconds only while a folder scans or waits. The hub's news wins.
  - Several folders are added up, and a folder that is done stays in the numbers until the last one is.
  - A rescan shows once it has found files to read. The file watcher's few files show no card.
  - The card and "Add your music" never show together.
  - The rows fill while the scan runs. The app already loads the library again after each saved batch (`scanMoved`).
- Home's "Add a music folder" (empty library, admins) becomes a button that opens the wizard's dialog over Home. Today
  it is a link to Settings › Music folders. After Done, Home shows the scan card.
- The analysis card on Home waits until the scan card is gone, as on Desktop.
- `src/api/client.ts`: `APIError` carries the answer's `data` (the batch's problems).
- `src/ui/Dialog.tsx`: the design's `data-no-focus` is in, so "Music folder" does not put the focus on a radio button. A
  busy wizard can't be closed with Esc or a click outside: the dialog takes the Esc key before the browser does, and opens
  again when the browser closed it by itself. A click outside closes only when the press began outside. For all dialogs.
- `src/lib/folders.ts`: `useFolderPlaceholder` goes.
- `SetupDesign.tsx` is not taken over.

## Desktop

- `ViewModels/AddMusic.cs` (started): `AddMusicWizard`, one view model for both places, on the UI thread, no locks. It ends
  its requests with a `CancellationToken` when it closes. `MusicFolderDialog` for the row's choice.
- `Views/AddMusicView.axaml` (started, with the box for "Use this computer"): the wizard's content with native controls. `ModalLayer` shows it as a 540 wide dialog
  with the platform's button order. `SetupView` shows it on the page, in a 480 wide column.
- `Api/CoralApi.cs`: `RootDirectories`, `ListDirectories`, `CountMusic`, `AddMusicFolders`, `ChangeMusicFolder`.
  `CoralApiException` carries the batch's problems. `AddMusicFolder` goes: `PackageCheck.cs`, its last
  caller, adds its folder with the batch call.
- `ViewModels/Settings.cs`, `SetupViewModel.cs`, `MusicFoldersView`, `SetupView`: the old add row, its placeholder and
  the picker that adds at once go. Rows open the choice.
- `Views/FolderPicker.cs`: picks several folders where the system can. Downloads keeps its picker for one folder.
- Enter adds while the field holds a new folder. With an "In Coral" or "Added" folder in it, Enter does nothing. Only an
  empty field makes it Done. The web does the same. Esc and a click outside close the dialog.

**#522 is in main** (one way to run actions that can fail in Desktop), and this branch uses it: the wizard's requests, Done and
Save run through `Guard`, "Choose folders" through `Shell.Guarded`, and work nobody waits for through `.Forget()`. An error
Coral has no words for reads "Something went wrong." where the server's line would be.

**With "Use this computer"** (`Shell.UsesThisComputer`, in Settings and in setup), the box of the folder list holds a
button "Choose folders" (picture 2), which opens the system's picker.
- One picked folder goes in the field, as a click in the list does.
- Several are listed in the box. The choice for albums without a name is for all of them, and Add puts them all on the
  list.
- `~` in a typed path stays the user's home folder. It is expanded before the count, the "In Coral" check and the batch.

Every other server gets the server's folder list, also one on the same computer, such as Docker: the list always gives
paths the server has. Setup's own rule for the picker (`LocalServer.IsLocalAsync`) goes. Downloads still use that check.

**The other ways to add music** open the same wizard over the page the user is on, with every server: Home's "Add a music
folder", the Mac menu's "Add Music Folder…", and the first start of "Use this computer" with an empty library. Today
the first two open Settings › Music folders with a server on another machine, and all three add at once with "Use this
computer". After Done, Home shows the scan card. `PickAndAddFolder` and `AddFolderOnThisComputer` go.

## Copy

From the design, new in both apps:

- — → "Add your music" (the dialog's title. Setup has it today)
- — → "Your folders"
- — → "Add another folder"
- — → "Up one folder"
- — → "No folders in here."
- — → "Counting · 3,165"
- — → "Added"
- — → "In Coral"
- — → "Albums without a name"
- — → "Use the folder’s name" / "Such as “Downloads”"
- — → "Unknown Album" / "One for each artist"
- — → "Music folder" (the title of the row's dialog)
- — → "Add music later"
- — → "Add a music folder" (the row in Music folders. Home has it today)
- "C:\Music", "/Users/you/Music", "/srv/music", "~/Music", "/path/to/music" → "Choose a folder, or type its path"

Desktop, with "Use this computer":

- "Choose folder" → "Choose folders" (the button and the picker's title)

Web, the scan card on Home (Desktop has these lines today):

- — → "Waiting to scan"
- — → "Scanning"
- — → "Scanning · 12,400 files found"
- — → "Scanning · 3,240 of 8,300 tracks"

For screen readers: "Folder path" → "Folder", — → "Folders", — → "Remove {path}".

"4,009 tracks", "Add", "Done", "Cancel" and "Save" are in Coral today. Error lines come from the server (#489), and
"Couldn’t reach the server." is the web's own line from today.

`docs/design/web/README.md`: the wizard (sizes, states, small windows, errors), setup step 2, the Music folders page, the
"Music folder" dialog and "This computer". The rule for the path placeholder goes. These lines change:
- Home's "Add a music folder" and the Mac menu's "Add Music Folder…" open the wizard.
- The scan card is for the web too.
- The analysis card never shows with the scan card, on the web as on Desktop.
- "Couldn’t reach the server." may show in the wizard's dialog and in "Music folder", above the buttons. It still never
  shows as a form error on the sign-in and setup pages, where "Can’t reach Coral" takes the form's place.

## Tests

**Web** (Playwright, phone and desktop size; `mock-api.ts` gets the folder list, count, batch and PATCH):
- `e2e/add-music.spec.ts` (new), in both places: browse down and up (`/music`, `/`, `C:\Music`, `C:`), type, Enter adds,
  "Added" and "In Coral", the choice reaches the batch, counting to the end, ✕, Done off with an empty list.
- Cancel, Esc and "Add music later" send no batch. A double click on Done sends one.
- Done while a folder still counts. The rows show the scan with no reload.
- Two problems show at their two folders, and the list stays. Removing a folder clears a message about two folders and
  keeps "doesn't exist" and "can't open".
- Done gets no answer: with the folders in Coral the wizard closes, without them the message shows and the list stays.
  In setup, the server gone and then back, both ways.
- `e2e/setup.spec.ts` has only what the setup page does by itself: Done and "Add music later" open Home, and "Can’t reach
  Coral" and back. The wizard's own tests are in `add-music.spec.ts`. The user wants few tests here, for CI's time.
- `.github/workflows/web-e2e.yml` runs the browser tests in two halves side by side: on a slow runner all of them took over
  15 minutes. Each half has main's limit of 20 minutes, and the check's name `e2e` stays.
- "Music folder": Save sends the PATCH. Its error stays in the dialog.
- 1280×560: the whole dialog is in the window, and the folder list has shrunk.
- Home: the scan card with an empty library, then still above the rows when the first albums are in and tracks are left,
  then gone when all tracks are in. Two folders added up. A user who is not an admin sees it. A rescan with nothing new
  and the file watcher show no card.
- Home with albums and a second folder held for the GPU answer: "Waiting to scan" for an admin.
- Home's "Add a music folder" opens the wizard over Home. Cancel stays on Home, and Done shows the scan card.
- Home while tracks are scanned and analysed: only the scan card. Then the analysis card.
- `folder-scan`, `gpu` and `setup` specs use the wizard.

**Desktop**: view model tests for the same cases, plus one and several picked folders, the picker's Cancel, the
folder list for a server on `localhost`, and Home's button and the Mac menu with both kinds of server. View
renders in both places. `SetupLiveTests` and `Coral.Desktop.EmbeddedTests` add a folder through the wizard on a real server.

**By hand**, on `.kiruna/scratch-api.sh` and an empty server: two real folders in one go, a folder inside another, a closed
folder, a closed page (no folder added), then the scan on Home.

`bunx eslint .`, `bun run e2e`, and the Desktop test projects.

**Pictures in the pull request:** both places, both apps, dark and light, each empty, counting and with an error. Taken
with the real test library.

## Order

1. The three pictures: done. Stop until the user approves them.
2. Web: the state, the wizard, Settings and setup, with tests.
3. Web: the scan on Home.
4. Desktop: the API calls and view models, then the views, then the other ways in.
5. The design rules, then the pictures for the pull request.

The diff stays small: one wizard, no second way for anything. What it replaces is deleted in the same step.

## Decided by the user

1. The scan card comes to the web's Home, if the user approves picture 3.
2. One choice for all folders picked together, then Add.
3. Home's button, the Mac menu and the first start open the wizard, on the web and in Desktop, with every
   server: one way to add music.
4. The system's picker only with "Use this computer", in both places. Every other server gets its own folder list.

No open questions.

Assumptions:

- The first setup's page scrolls when the window is low, as in the design. "The folder list gives way first" is for the
  dialog.
- #489 also has `album-counts` (how many albums each choice gives). The design does not show it, so it is not used.
- "Waiting to scan" for a second held folder is about the new card on the web. Desktop's card stays as it is.
- The iPhone app keeps its own way to add a folder.
