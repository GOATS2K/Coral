# 490: adding music is a short wizard

Puts the finished design (`design/add-your-music`, 19a64526) on the real server (#489), in Coral.Web and Coral.Desktop.

## In the app now

I ran this branch's server on a copy of the test library (`/music`, 300 tracks), a second server with no data, and the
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
- **"In Coral" and "Added"** compare paths without case. On a Linux server `/Music` and `/music` are two folders.

One gap in the web app: **Home shows no scan.** With an empty library it reads "Add your music" for as long as the scan
has no album. Only Desktop has the scan card. The task says Done opens Home, "where the scan shows".

## Goal

- One wizard for adding music, the same in Settings and in the first setup, on the web and in Desktop.
- Nothing is added to Coral before Done. Then all folders at once, or none.
- A problem shows at its folder, and everything the user picked stays.
- The design's look and behaviour, with nothing made up left in the code.

No server change: #489 has all the endpoints. `openapi.json`, `schema.d.ts`, `Models.g.cs` and `VERSION` stay as they are.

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
  a folder clears these messages, since many are about two folders. The next Done checks again.
- Any other failure: the message goes above the buttons. The list stays.
- A path in the field that was not added is not sent. The design shows this: Add is coral and Done steps back.

**Errors at a folder** (the design has no picture of this). The row grows: the path, and under it the message, 13/18 in
the error colour, wrapped. It takes the count's place. The ✕ stays. The colour is the one "Can’t find this folder" has in
Desktop's rows today.

**"In Coral" and "Added"** compare as the server does: without case on Windows and macOS, with case on Linux (`os` from
`system-info`). A separator at the end does not count. This only helps the user. The server has the last word.

**A click on a row** in Music folders opens "Music folder" with the choice. Save sends `PATCH music-folders/{id}`, the
row then shows the scan, and an error stays in the dialog.

**The GPU offer** comes after Done, once the wizard is closed.

**The server goes away.** In Settings the wizard stays open with the message. In the first setup "Can’t reach Coral" takes
the form's place as today, and the picked folders are there when it is back.

## Web

- `src/lib/addMusic.ts` (new): the wizard's state as a hook (path, choice, picked folders, counts, errors, `done()`), and
  the path helpers (last part, parent, same path) for `/` and `\`.
- `src/ui/AddFolder.tsx` (from the design): the content, `AddFolder` (dialog), `SetupMusic` (page) and `FolderOptions`.
  The made-up counts, the made-up scan, its store and `/api/design/dirs` go.
- `src/index.css`: the design's block, plus the error row. The old add row's rules go (`.set-row.add input`,
  `.auth-row.folder`, `.auth-add`).
- `src/pages/Settings.tsx`: rows are buttons with a chevron, then the row "Add a music folder".
- `src/pages/Auth.tsx`: `AddMusic` keeps "Can’t reach Coral" and owns the wizard's state, so it outlives that screen.
  Its own `GpuOffer` goes: Done opens the app, where `HeldScanOffer` asks, as it does today after a reload.
- `src/ui/ScanCard.tsx` and `src/lib/scans.ts` (new), shown by `src/pages/Home.tsx`: Desktop's scan card, by the rules in
  the README. It sits above the rows from Done until all tracks are in, also when the first albums already show. It goes
  then, and does not wait for the sound analysis.
  - Everyone sees it. The scans come from `/hubs/library`, as on Desktop: `GetProgress` on connect and after a
    reconnect, then the progress, complete and failed events. `src/lib/libraryHub.ts` passes these on.
  - While the library is empty, an admin's Home also reads the folders. That shows a scan held for the GPU answer, which
    no hub event tells of. The hub's news wins.
  - Several folders are added up, and a folder that is done stays in the numbers until the last one is.
  - A rescan shows once it has found files to read. The file watcher's few files show no card.
  - The card and "Add your music" never show together.
  - The rows fill while the scan runs. The app already loads the library again after each saved batch (`scanMoved`).
- `src/api/client.ts`: `APIError` carries the answer's `data` (the batch's problems).
- `src/ui/Dialog.tsx`: the design's `data-no-focus`, so "Music folder" does not put the focus on a radio button. A
  busy wizard can't be closed with Esc or a click outside.
- `src/lib/folders.ts`: `useFolderPlaceholder` goes.
- `SetupDesign.tsx` is not taken over.

## Desktop

- `ViewModels/AddMusic.cs` (new): `AddMusicWizard`, one view model for both places, on the UI thread, no locks. It ends
  its requests with a `CancellationToken` when it closes. `MusicFolderDialog` for the row's choice.
- `Views/AddMusicView.axaml` (new): the wizard's content with native controls. `ModalLayer` shows it as a 540 wide dialog
  with the platform's button order. `SetupView` shows it on the page, in a 480 wide column.
- `Api/CoralApi.cs`: `RootDirectories`, `ListDirectories`, `CountMusic`, `AddMusicFolders`, `ChangeMusicFolder`.
  `CoralApiException` carries the batch's problems. `AddMusicFolder` goes when nothing calls it.
- `ViewModels/Settings.cs`, `SetupViewModel.cs`, `MusicFoldersView`, `SetupView`: the old add row, its placeholder and
  the picker that adds at once go. Rows open the choice.
- `Views/FolderPicker.cs`: picks several folders where the system can.
- Enter adds while the field holds a new folder, else it presses Done. Esc and a click outside close the dialog.

**When the server is this computer** (the rule setup has today: `LocalServer.IsLocalAsync`), the box of the folder list
holds a button "Choose folders", which opens the system's picker.
- One picked folder goes in the field, as a click in the list does.
- Several are listed in the box. The choice for albums without a name is for all of them, and Add puts them all on the
  list.
- `~` in a typed path stays the user's home folder.

**This computer's other ways to add music**, Home's "Add a music folder", the Mac menu's "Add Music Folder…" and the first
start with an empty library, open the wizard. Today they open the picker and add at once, which would be a second way to
add music with other rules. With a server on another machine, Home and the menu open Settings › Music folders as today.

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

Desktop, when the server is this computer:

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
"Music folder" dialog, the scan card on the web, and "This computer". The rule for the path placeholder goes.

## Tests

**Web** (Playwright, phone and desktop size; `mock-api.ts` gets the folder list, count, batch and PATCH):
- `e2e/add-music.spec.ts` (new), in both places: browse down and up (`/music`, `/`, `C:\Music`, `C:`), type, Enter adds,
  "Added" and "In Coral", the choice reaches the batch, counting to the end, ✕, Done off with an empty list.
- Cancel, Esc and "Add music later" send no batch. A double click on Done sends one.
- Done while a folder still counts. The rows show the scan with no reload.
- Two problems show at their two folders, and the list stays. The server gone, then back.
- "Music folder": Save sends the PATCH. Its error stays in the dialog.
- 1280×560: the whole dialog is in the window, and the folder list has shrunk.
- Home: the scan card with an empty library, then still above the rows when the first albums are in and tracks are left,
  then gone when all tracks are in. Two folders added up. A user who is not an admin sees it. A rescan with nothing new
  and the file watcher show no card.
- `folder-scan`, `gpu` and `setup` specs use the wizard.

**Desktop**: view model tests for the same cases, plus one and several picked folders and the picker's Cancel. View
renders in both places. `SetupLiveTests` and `Coral.Desktop.EmbeddedTests` add a folder through the wizard on a real server.

**By hand**, on `.kiruna/scratch-api.sh` and an empty server: two real folders in one go, a folder inside another, a closed
folder, a closed page (no folder added), then the scan on Home.

`bunx eslint .`, `bun run e2e`, and the Desktop test projects.

**Pictures in the pull request:** both places, both apps, dark and light, each empty, counting and with an error. Taken
with the real test library.

## Order

1. Web: the state, the wizard, Settings and setup, with tests.
2. Web: the scan on Home.
3. Desktop: the API calls and view models, then the views, then this computer's ways in.
4. The design rules, then the pictures.

## Open questions

I go on with the first answer unless you say otherwise.

1. **Web Home during the first scan.** Use Desktop's scan card, until all tracks are in. The other way: leave Home as it
   is, and then the scan does not show there.
2. **Several folders from the system's picker.** One choice for all of them, then Add. It can be changed later for each
   folder. The other way: one folder at a time.
3. **Home's button, the Mac menu and the first start on this computer** open the wizard. The other way: they keep the
   picker that adds at once.
4. **A Docker server on this computer** also counts as this computer, as in setup today. The picker then gives a path the
   server may not have. The folder shows "That folder doesn't exist on the server.", and the user can type the path. The
   other way: the picker only with "Use this computer", and the server's list for the rest.

Assumptions:

- The first setup's page scrolls when the window is low, as in the design. "The folder list gives way first" is for the
  dialog.
- #489 also has `album-counts` (how many albums each choice gives). The design does not show it, so it is not used.
- The iPhone app keeps its own way to add a folder.
