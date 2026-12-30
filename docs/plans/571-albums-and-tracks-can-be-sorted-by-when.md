# Sort albums and tracks by "Recently modified" (desktop)

## In the app now

Ran main's Coral.Desktop (the real window, drawn headless at 1280x800) on the `coral` server with the test library:
34 albums, 300 tracks.

- Albums › Sort: Recently added (default), Title, Artist, Year, a line, Downloaded only. I picked Year and opened Albums
  again: Year was still picked.
- Tracks › Sort: Title (default), Artist, Album. I picked Album and played the third row: the queue had the list's order.
  Album was still picked on the next visit.
- No sort shows which files changed last.

Also ran the server of 570 on the same library. Recently modified gives "Let Go / One Condition", "Seventeen",
"Lucky Guess", "Mountains", "Anseo & Anois" as the first albums. "Seventeen" is fourth in Recently added.

## Goal

Both sort menus get "Recently modified", newest first, in the web app's order. The defaults stay.

## What comes from 570 (PR #530, not merged yet)

I read its whole branch. The build of this task starts after it is merged.

- `TrackSort.Modified` for `GET /api/tracks/page` and `/api/tracks/ids`. The server sorts and finds.
- `SimpleAlbumDto.ModifiedAt` in `GET /api/albums/all` and `/api/albums/recently-added`.
- Both are already in Desktop's `Models.g.cs` there, so nothing is generated here.
- The words, their place in each menu and the order, in `docs/design/web/README.md` under "Sort menus".

## What changes

**Albums**
- "Recently modified" comes after "Recently added". The page sorts the list it already loads: by `ModifiedAt` to the
  second, then by title. An album with no date goes by its added date. The web app does the same.
- The choice is in the menu when an album in the list has a `ModifiedAt`.
- Offline it works too: the saved album list has the dates.

**Tracks**
- "Recently modified" comes after "Album" and asks the server for `TrackSort.Modified`. Rows, Find, Shift ranges, Play and
  the queue already use the page's sort, so they follow it. Shuffle stays random.
- Offline the page lists downloaded tracks, and those have no file date. The choice is not in the menu then, and the list
  goes by Title. The remembered choice comes back when the page loads online.

**The remembered choice**
- Stored as now, in the `Sorts` preference.
- `CurrentSort` in `PageViewModel` uses a picked sort only while the menu has it. Otherwise the menu would have no
  checkmark when the server goes away with Recently modified picked.

**Copy**
- Albums sort menu, after "Recently added": — → Recently modified
- Tracks sort menu, after "Album": — → Recently modified

## A server from before 570

The version can't tell: 570 leaves `VERSION` at 2.1.0, and the older `coral` server says 2.1.0 too. That server
answers `sort=Modified` with 400 and sends no `modifiedAt`.

Albums sees it in its own list. A track list has no such field, so Tracks finds out like this:
- The shell remembers whether this server has the sort: yes, no or not known. A new connection starts at not known.
- After the first tracks show, Tracks reads `recently-added` in the background, unless the answer is already yes. An
  album with `ModifiedAt` means yes. The menu has the choice from then on.
- When Recently modified is the remembered choice and the answer is not known, Tracks asks for it at once. A 400 means
  no: the page loads by Title, with no error shown. The remembered choice stays for when the server is updated.
- With no, the next visit to Tracks asks again. After a yes, the page loads again if Recently modified is remembered.

## Speed

Timed on the server of 570 with the library grown to 6,800 albums and 60,000 tracks:

| Request | Time |
|---|---|
| Tracks by Title, first page | about 210 to 370 ms (1.0 s the first time) |
| Tracks by Recently modified, first page | about 180 ms |
| `recently-added`, the check | 13 ms (80 ms the first time), 6.5 KB |
| `tracks/ids?sort=Modified&count=1`, the other possible check | 200 to 240 ms |

So `recently-added` is the check. It runs after the page shows, so the page never waits for it. Albums makes no new
request.

## Files

- `src/clients/Coral.Desktop/ViewModels/LibraryPages.cs`: the two menus, the album order, the check in Tracks
- `src/clients/Coral.Desktop/ViewModels/PageViewModel.cs`: `CurrentSort`
- `src/clients/Coral.Desktop/ViewModels/ShellViewModel.cs`: what is known about the server, cleared in `OnApiChanged`
- `docs/design/web/README.md`: one line under "Sort menus": offline, Desktop's Tracks has Title / Artist / Album
- `tests/clients/Coral.Desktop.Tests/LibraryPageTests.cs`, `TracksPageTests.cs`

## Tests

New, three:
- Albums by Recently modified: newest first, dates in the same second by title. Added to `AlbumSortOrders`.
- Tracks: pick Recently modified, play a row, and the queue has the list's order. A new page still has it picked.
- A server from before 570: neither menu has the choice, and Tracks opens by Title when Recently modified is remembered.

Existing tests to run: `LibraryPageTests`, `TracksPageTests`, `StateTests` and `ArtistPageTests` (remembered sorts),
`DownloadTests` (offline), `LibraryUpdateTests`, `GuardSourceTests`. CI runs the rest.

By hand, in the headless window on real music:
- The server of main after the merge (`.kiruna/scratch-api.sh`): both menus, the order next to the web app's, play from
  Tracks, open the pages again, then stop the server and look at both pages.
- A server from before 570. If the `coral` service has 570 by then, a scratch server from the commit before the merge.

## Open questions

None that stop the work. Assumed:
- Offline, Tracks by Title is fine. A date for downloaded tracks needs a new field from the server.
- With a server from before 570, the remembered choice is kept and comes back after the update.

## Size

About 45 lines of app code, without tests.

## Next tasks

- The same sort in Coral.iOS (570 lists it too).
