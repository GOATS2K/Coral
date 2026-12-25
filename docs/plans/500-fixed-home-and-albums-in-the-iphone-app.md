# 500: Home, Artists and Albums say when the library is empty

## In the app now

I ran main's app on the simulator, signed in as an admin on a new server with no music. The server answered
`GET /api/albums/all` with `[]`.

- Home, Artists and Albums say "Loading your library…". They still said it more than 15 s later.
- Playlists shows "0 tracks" on the Tracks row.
- I then added a music folder (31 albums, 596 tracks) through the API and left Home open. After 40 s Home still said
  "Loading your library…". The music showed after I left the app and came back.
- The scan stays in `GET /api/scan/active` with the phase `Analysing` after all tracks are in.

Cause, from the code: `LibraryStatus` shows the loading line whenever the album list is empty and there is no error.
Nothing records that the server answered. The library loads at launch, when Coral comes to the front, when the server is
back, and when a tab opens empty. Nothing loads it during a scan.

## Goal

- When the server has answered that there is no music, Home, Artists and Albums say so.
- During the first scan the three pages show the scan, and the music appears by itself.
- Coral never says the library is empty while it loads, or when the server can't be reached.

## The pages

`docs/design/ios/README.md` has the look of empty states (44pt glyph, 22/28 title, one pill). For Home it says only
"First run: Home empty, scanning, and empty for a non-admin user, each with one line and one action", with no words.
So I made pictures first, in a copy outside the repo. They are on the task, for approval with this plan.

What shows while there are no albums, first match wins:

1. Offline: "Nothing downloaded yet" with Try again, as now.
2. The load failed: the server's message with Try again, as now.
3. The server has not answered: the ring and "Loading your library…", as now. A saved empty list from the last launch
   counts as not answered.
4. A scan reads the folder: the ring and the scan's line, in the place of "Loading your library…".
5. The server answered with no albums: the empty page.

The empty page uses the look and position of "Nothing downloaded yet" on Albums.

| Page | Glyph | Admin | Other users |
| --- | --- | --- | --- |
| Home | `music.note` | "Add your music", pill "Add a music folder" | "No music yet" and one line |
| Albums | `square.stack` | "No albums yet", same pill | "No albums yet" and the same line |
| Artists | `person` | "No artists yet", same pill | "No artists yet" and the same line |

The pill opens Settings › Music folders. Other users can't add a folder, so they get a line in the pill's place. Until
the user's role is known, only the glyph and the title show.

### Copy

| Before | After |
| --- | --- |
| Loading your library… (Home, server answered, admin) | Add your music |
| Loading your library… (Home, server answered, other users) | No music yet |
| Loading your library… (Albums, server answered) | No albums yet |
| Loading your library… (Artists, server answered) | No artists yet |
| — | Add a music folder |
| — | Ask the server’s admin to add a music folder. |
| Loading your library… (a scan waits) | Waiting to scan |
| Loading your library… (a scan lists files) | Scanning, then Scanning · 12,400 files found |
| Loading your library… (a scan reads tracks) | Scanning · 3,240 of 8,300 |

"Add your music" and "Add a music folder" are the web app's words. The scan lines are those of Settings › Music
folders. "Loading your library…" stays for a real load.

## How it works

- **`Catalog`** gets `answered`: true after a library load that reached the server, false again on sign out. The saved
  list never sets it.
- **`FirstScan`** (new model) follows the scan with `GET /api/scan/active`, which every user may read. The iPhone app
  has no library hub connection, so it asks, as Settings › Music folders does.
  - It runs only while a library tab is on screen, Coral is in front and the phone is not offline.
  - With no albums it loads the library and reads the scans every 2 s during a scan, every 10 s otherwise.
  - With albums it reads the scans once when the page opens. If a scan is reading tracks, it goes on every 2 s and
    loads the library when tracks were added, at most every 10 s, and once at the end. So a first scan already under way
    at launch is followed too, and a scan with nothing new loads nothing.
  - Waiting, listing and reading count as a scan. Analysing does not: the tracks are in, and it can take hours.
  - Several folders: the numbers are added up.
  - A failed read of the scans keeps the page as it is. Answers after a sign-out are dropped.
- **`FolderScanState`** gets an initialiser from the scans, so its words are used again.
- `Catalog.loadLibrary` already compares with what is shown, so an unchanged answer redraws nothing.

No server or API change. The endpoints and the generated client have what this needs.

One limit: a folder that waits for the admin's answer about the GPU is not in `scan/active`. Home then keeps "Add your
music", and Music folders shows "Waiting to scan".

## Files (in `src/clients/Coral.iOS`)

- `Coral/App/Catalog.swift`: `answered`.
- `Coral/App/FirstScan.swift` (new): when to ask, and the scan's line.
- `Coral/App/FolderScan.swift`: the state of several scans.
- `Coral/App/AppModel.swift`: owns `FirstScan`, resets it on sign out.
- `Coral/App/Navigation.swift`, `Coral/UI/Settings/SettingsSheet.swift`: Settings can open on Music folders, as it
  does on Downloads.
- `Coral/UI/EmptyLibrary.swift` (new): the empty page, and `LibraryStatus` moved here from `HubView.swift`.
- `Coral/UI/OfflineViews.swift`: `DownloadedOnlyEmpty`'s block becomes one shared view for both.
- `Coral/UI/HubView.swift`, `Coral/UI/LibraryTabs.swift`: use it, and start `FirstScan`.
- `Coral/UI/EmptyLibraryDesign.swift` (new) and `CoralTests/Shots/ShotCases.swift`: previews and shot cases.
- `docs/design/ios/README.md`: the pages and words above.

## Tests

- **Unit** (`CatalogAnsweredTests`, `FirstScanTests`, `FolderScanTests`), with fake answers and a fake clock:
  - loading, failed, offline, a saved empty list, and answered empty each give the right page
  - sign out resets it, and a late answer changes nothing
  - the scan's lines, several folders, and Analysing as no scan
  - the library loads when tracks were added and at the end, and not for a scan with nothing new
- **UI** (`EmptyLibraryUITests`, against a server with no music, skipped without one like the Tracks page's test):
  the three empty pages, the pill opens Music folders, then a folder is added and the albums show with no touch.
- **By hand, on the simulator**: an admin and another user on an empty server, a first scan of the test library, the
  server stopped at launch and while the empty page shows, and the empty pages with the largest text and VoiceOver.
- Screenshots before and after, light and dark. `scripts/lint.sh`.

## Open questions

1. Are the pictures and words right? I go on with them if you approve the plan.
2. The design rule wants an action for other users too. I found none that helps them, so they get a line. I assume
   that is fine.

## Size

About 260 lines of app code, without tests, previews and docs.
