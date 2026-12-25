# 511: A Library page in the iPhone app

The design is `design/ios-library` at 93a5ff91, made in the real app and approved. This plan builds it on main with the
endpoints of #510.

**One part is missing on the server: Mixes.** #510 (PR #368) left out the list of mixes and "Remove from Mixes", and no
branch has them yet. So this ships first without Mixes, as the user decided. Mixes comes after its server task (see
"Next tasks"). The pull request title and the release note leave Mixes out.

Write as little code as possible to solve the problem.

## In the app now

I ran main's app and the design branch on the simulator, against the coral test server (31 albums, 596 tracks).

Main:

- The tabs are Home, Artists, Albums, Playlists and Search. Tracks is the third row in Playlists.
- Nothing lists labels, genres or years. Searching "Hyperdub" finds the label's tracks, and the label has no page.
- With the largest text, the account circle is drawn as two broken pieces. 513 fixes that. It is left out here.

The design branch:

- The overview, all labels, one label, Artists and Mixes open and look as approved. Swipe, Remove and the notice work.
- A second tap on Library goes back to the overview. After a new start the tab opened on Mixes, where I had left it.
- Play on a label's page starts it, and the button stays "Play".
- The label page keeps its old accent when a track starts. It takes the playing cover's colour only after a visit to
  another tab.
- The Artists tile has no pictures until something was played: no artist here has more than two albums.
- `-uitest-reset` keeps the remembered page, so one UI test changes where the next one starts.

The server, called as the phone does:

- `GET /api/albums/all` has `label`, `catalogNumber` and `genres`. There are 17 labels, two of them with two albums.
- `GET /api/tracks/group` answers for a label and the compilations, 400 with no choice, and 404 "Label not found.".
- `GET /api/mixes` gives ids of long tracks, with no title, artist or length. `GET /api/mixes/tracks` is not there.

## Goal

The tabs are Home, Library, Playlists and Search. Albums, artists, tracks, labels, genres, years and compilations open
from Library, also offline. Home opens as fast as before.

## What changes

### 1. Start from main and the branch

Merge main first: 519 and 529 are in. Then merge `design/ios-library`. Two files conflict (`AppModel`, `PlaylistsPage`), and `ReleaseGroup.newest` has a new name on
main. The debug file `design-facets.json` and its reader go. The Mixes code is taken out and stays on the design branch.

Add `GroupTracks` to `openapi/openapi-generator-config.yaml` and run `scripts/generate-client.sh`. The app's client does
not have the call yet.

### 2. Labels, genres, years and compilations (`LibraryFacets`)

- Built from the album list, off the main thread, once per change of the list. `Catalog` starts it after Home's lists
  are shown, so Home does not wait. The saved list gives the overview at launch, and the server's list then updates it.
- Everything a page reads is ready before `body`: both sort orders of the labels, the year sections of a label in both
  directions, the decades, and the tiles' covers. On the branch, `body` does part of this.
- Find in labels filters off the main thread.
- What has music on the phone is one set of ids, built again when a download lands or goes. Rows read a `Bool`.
- Groups go by the server's id and show the server's name. Routes hold both.
- **Year**: the first four digits of `releaseDate`, else `releaseYear`. 0 and years after next year are no year: "No year"
  on a label's page, last in both orders, and not in Years.
- **Compilations**: type Compilation only. The branch also counted albums with more than three artists.
- **Order in a group**: the server's order (year, date, name, id), so Play follows the page.

### 3. Play and Shuffle (`GroupPlay`)

- One `GET /api/tracks/group` with `limit=500` and `order` as the page shows it. It replaces up to 30 album requests.
- Late answers and answers after a sign-out are dropped, as on the Tracks page. Shuffle turns the shuffle button off,
  because the server's order is random already.
- **404 for a label or genre**: load the album list again, find the group by its id or else its name, and try once more.
  If it is gone, the failure notice shows.
- **Offline**: the downloaded tracks, in the page's order. A genre plays only tracks with that genre, compared with the
  server's key, `MergedNames.GenreKey` (letters, digits and combining marks). Shuffle leaves out tracks over 20 minutes and hidden tracks, unless none are left.
- `PlaybackContext` gets label, genre, year and compilations. Play turns into Pause on the page, and Now playing's title
  opens the page.
- The playback hub has no such kinds. The app sends "Other" with the name, as for other pages. So while another device
  plays, the page's button stays "Play".

### 4. The Library tab

- **Tiles**: Albums, Artists and Tracks. Tracks takes the whole second row until Mixes is there (decided, picture on the task).
- **Counts**: the Albums and Artists tiles read the list their page shows, also with Downloaded only. Tracks reads
  `library.total`, and offline the downloaded tracks. The branch loaded every track for this.
- **Artists tile with no history**: the first artists with a picture.
- **Where the user was** (decided): as on the branch. While Coral runs, the tab keeps its pages. After a new start it opens the
  page under the overview (Albums, Artists, Tracks, Labels, Genres or Years). Sign out and `-uitest-reset` clear it.
- **Glow**: the whole tab gets the playing cover's glow, as Home and Playlists. Its list pages follow the playing cover
  at once. Album and artist pages keep their own cover.
- **Offline**: labels with music on the phone come first. The rest is greyed.
- **Playlists**: Tracks and Recently played go. Favourites stays.
- **Old ways in**: "Show all albums" and back titles lead to the Library's pages. The unused Artists and Albums tab
  icons go.

### 5. An empty library and older servers

- **Empty**: "No music yet" on Home and Library, in one view. If #500 is in main, I use its view and words. It also has
  the state for a running scan. If it is not, `LibraryStatus` shows "No music yet" alone. The branch's line "Add a music
  folder to your server…" is left out, because it would also show while a folder's first scan runs.
- **Server older than #510**: album answers have no `genres`. Then Labels and Genres do not show. Albums, Artists, Years,
  Compilations, Favourites, Recently played and Downloads work. Years and compilations have no Play and Shuffle online,
  because the call is missing. A list saved before the update looks the same until the first load.

## Copy

All lines are the branch's, or already in the app.

| Before | After |
| --- | --- |
| Artists, Albums (tabs) | Library |
| — | Labels, Genres, Years, Compilations, Downloads |
| — | See all 17 |
| — | Find in labels |
| — | No label matches “abc”. |
| — | No labels yet. |
| — | Most albums; Name, A to Z (sort) |
| — | 2 albums · 2007 to 2013 |
| — | No year |
| — | None yet (Favourites) |
| — | Nothing on this iPhone (Downloads) |
| Loading your library… (the server has no music) | No music yet |
| — | Can’t play. Try again. / Can’t shuffle. Try again. (as on Tracks) |

VoiceOver: "Hyperdub, 2 albums", "catalogue number HDBCD020", "Sort: newest first", "Download settings".

## Files (in `src/clients/Coral.iOS`)

- New in `Coral/App`: `LibraryFacets.swift`, `GroupPlay.swift`
- New in `Coral/UI/LibraryTab`: `LibraryPage`, `LibraryShell`, `LabelsPage`, `LabelPage`, `GroupPages`, and
  `LibraryDesign` (previews with fake data)
- `Coral/App`: `AppModel`, `Catalog`, `CoralApp`, `Navigation`, `HubMapping`, `ReleaseDate`, `MainThreadMeter`
- `Coral/Player/QueueItem.swift`, `Coral/UI/NowPlaying/NowPlayingView.swift`
- `Coral/UI`: `HubView`, `LibraryTabs`, `MiniPlayer`, `Playlists/PlaylistsPage`, the older design boards, and the tab icons
- `docs/design/ios/README.md`: tabs, Library and its pages, the tiles, the label row, Playlists, the empty library

- `openapi/openapi-generator-config.yaml`, and `Coral/API/Generated` as `scripts/generate-client.sh` writes it

No change to the server.

## Tests

- **Unit**
  - Facets: ids and names, the year rule (2935, 0, a date that differs from `releaseYear`), No year last in both orders,
    compilations by type, an album without `genres`, and an old server.
  - Play: the order sent, 404 then a refresh and one more try, a late answer, sign-out, and offline (genre key with
    combining marks, long and hidden tracks). The new contexts to the hub and back.
  - Navigation: the remembered page, cleared by sign-out. Lighting: a Library list page follows the playing cover.
- **Large library**: 5,000 albums and 960 labels, made up. The build must run off the main thread. I report its time, and
  main-thread numbers for Home, the overview, Labels and Find (Release build).
- **Home's start**: main and this branch, several launches each, with `CORAL_DEBUG_LAUNCH_LOG`.
- **UI**: new `LibraryTabUITests` (tiles, label, Play to Pause, second tap, relaunch, offline). The seven classes that
  name the old tabs get a shared helper that opens Albums or Artists through Library. `TracksUITests` opens Tracks
  through Playlists today, and gets the same way in. That changes the shared test class, so I run the whole UI suite once.
- **By hand on the test server**: light and dark, largest text, a small iPhone, offline, an empty server, and an answer
  without the new fields. I check VoiceOver labels and order in the accessibility tree. Hearing it needs a person.
- Shot cases for each new page and state. `scripts/lint.sh`.

## Next tasks

1. **Server: Mixes.** Part 4 of #510's plan: `GET /api/mixes/tracks` (list and count) and `PUT /api/mixes/tracks`. #460 is
   in main now, so it can start.
2. **iPhone: Mixes.** The fourth tile, the page, "Remove from Mixes" and "Add to Mixes", and the notice with Undo and
   "Remove 2 more from this album", as on the branch. It also gets the check that adding back from Search shows a notice.

## Decided

1. The Library ships first without Mixes, with the wide Tracks tile.
2. The tab opens where the user was, also after a new start.

There are no open questions.

## Size

About 950 lines of app code, without tests, previews, docs and the generated client. About 700 of them come from the design branch.
