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
2. A scan waits, is held or reads a folder: the ring and the scan's line, in the place of "Loading your library…".
3. The library is confirmed empty (below): the empty page.
4. The library or the scans could not be read: the server's message with Try again, as now for the library.
5. Otherwise: the ring and "Loading your library…", as now.

**Confirmed empty** takes two answers in this order: a read of the scans that shows none, then a library load started
after it that has no albums. So:

- An empty album list alone, or a saved empty list from the last launch, never shows the empty page.
- A scan that ends between two requests has its albums in the load that follows.
- When a read of the scans fails, the page never turns to the empty page. A page that was already confirmed empty stays.
- A scan or an album takes the confirmation away. After the last scan ends, both answers are needed again.

The empty page uses the look and position of "Nothing downloaded yet" on Albums.

| Page | Glyph | Admin | Other users |
| --- | --- | --- | --- |
| Home | `music.note` | "Add your music", pill "Add a music folder" | "No music yet" and one line |
| Albums | `square.stack` | "No albums yet", same pill | "No albums yet" and the same line |
| Artists | `person` | "No artists yet", same pill | "No artists yet" and the same line |

The pill opens Settings › Music folders. Other users can't add a folder, so they get a line in the pill's place. The
library is not confirmed empty until the user's role is known, because the role decides which scans can be read.

### Copy

| Before | After |
| --- | --- |
| Loading your library… (Home, server answered, admin) | Add your music |
| Loading your library… (Home, server answered, other users) | No music yet |
| Loading your library… (Albums, server answered) | No albums yet |
| Loading your library… (Artists, server answered) | No artists yet |
| — | Add a music folder |
| — | Ask the server’s admin to add a music folder. |
| Loading your library… (a scan waits or is held) | Waiting to scan |
| Loading your library… (a scan lists files) | Scanning, then Scanning · 12,400 files found |
| Loading your library… (a scan reads tracks) | Scanning · 3,240 of 8,300 |

"Add your music" and "Add a music folder" are the web app's words. The scan lines are those of Settings › Music
folders. "Loading your library…" stays for a real load.

## How it works

- **`FirstScan`** (new model) reads the scans, asks for the library and holds what the page shows (scan line, confirmed
  empty, failed). The iPhone app has no library hub connection, so it asks, as Settings › Music folders does.
  - **Admins**: `GET /api/music-folders`. It has the scans that wait, list or read, and `scanHeld` for a folder that
    waits for the GPU answer. A held folder reads "Waiting to scan", as in Settings › Music folders.
  - **Other users**: `GET /api/scan/active`, because the folders are for admins only. Waiting, listing and reading
    count as a scan. Analysing does not: the tracks are in, and it can take hours.
  - It runs only while a library tab is on screen, Coral is in front and the phone is not offline.
  - With no albums, each round reads the scans and then loads the library. The next round comes after 2 s during a scan
    or while nothing is confirmed, and after 10 s once the library is confirmed empty. Closing Settings starts a round
    at once, so a folder added there shows its scan.
  - With albums it reads the scans once when the page opens. If a scan is reading tracks, it goes on every 2 s and
    loads the library when tracks were added, at most every 10 s, and once after the scan ended. So a first scan already
    under way at launch is followed too, and a scan with nothing new loads nothing.
  - Several folders: the numbers are added up.
  - Answers after a sign-out are dropped, and sign out forgets the confirmation.
- **`AppModel.loadLibrary`** tells whether the load reached the server. A load skipped because another one runs
  confirms nothing: the next round tries again.
- **`FolderScanState`** gets an initialiser from the scans, so its words are used again.
- `Catalog.loadLibrary` already compares with what is shown, so an unchanged answer redraws nothing.

No server or API change. The endpoints and the generated client have what this needs.

One limit: the server tells only admins about a held folder. Until the admin answers the GPU question, other users see
"No music yet".

## Files (in `src/clients/Coral.iOS`)

- `Coral/App/FirstScan.swift` (new): when to ask, the scan's line, and when the library is confirmed empty.
- `Coral/App/FolderScan.swift`: the state of several scans.
- `Coral/App/AppModel.swift`: owns `FirstScan`, resets it on sign out, and `loadLibrary` returns whether it loaded.
- `Coral/App/Navigation.swift`, `Coral/UI/Settings/SettingsSheet.swift`: Settings can open on Music folders, as it
  does on Downloads.
- `Coral/UI/EmptyLibrary.swift` (new): the empty page, and `LibraryStatus` moved here from `HubView.swift`.
- `Coral/UI/OfflineViews.swift`: `DownloadedOnlyEmpty`'s block becomes one shared view for both.
- `Coral/UI/HubView.swift`, `Coral/UI/LibraryTabs.swift`: use it, and start `FirstScan`.
- `Coral/UI/EmptyLibraryDesign.swift` (new) and `CoralTests/Shots/ShotCases.swift`: previews and shot cases.
- `docs/design/ios/README.md`: the pages and words above.

## Tests

- **Unit** (`FirstScanTests`, `FolderScanTests`), with fake answers and a fake clock:
  - loading, failed, offline, a saved empty list, and confirmed empty each give the right page
  - an empty album list with the scans unread, or their read failed, never gives the empty page
  - a scan that ends between the two requests: the music shows, with no empty page before it
  - a held folder gives "Waiting to scan" for an admin, before and after the scan is queued
  - a skipped library load confirms nothing
  - sign out resets it, and a late answer changes nothing
  - the scan's lines, several folders, and Analysing as no scan
  - the library loads when tracks were added and at the end, and not for a scan with nothing new
- **UI** (`EmptyLibraryUITests`, against a server with no music, skipped without one like the Tracks page's test):
  the three empty pages, the pill opens Music folders, then a folder is added and the albums show with no touch.
- **By hand, on the simulator**: an admin and another user on an empty server, a first scan of the test library,
  a launch in the middle of that scan, the server stopped at launch and while the empty page shows, and the empty pages with the largest text and VoiceOver.
- Screenshots before and after, light and dark. `scripts/lint.sh`.

## Open questions

1. Are the pictures and words right? I go on with them if you approve the plan.
2. The design rule wants an action for other users too. I found none that helps them, so they get a line. I assume
   that is fine.

## Size

About 300 lines of app code, without tests, previews and docs.
