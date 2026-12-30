# Sort albums and tracks by "Recently modified" (iOS)

## In the app now

Ran main's app on the simulator against the coral service (31 albums, 596 tracks, a server from before 570).

- Library › Albums › sort: Downloaded only, then Recently added (default), Title, Artist, Year, Recently played. I
  picked Year and started the app again: Year was still picked.
- Library › Tracks › sort: Title (default), Artist. Tracks has no Downloaded only. Both sorts have letter headings.
- I downloaded an album and started the app offline: Tracks lists its 27 tracks, in the picked sort, with letter
  headings.
- Nothing shows which music changed last.
- This server answers 400 to `GET /api/tracks/page?sort=Modified`. Without a check, Tracks would show an error there.

## Goal

Both sort menus get "Recently modified", newest first, in the web app's order, online and offline. The defaults stay.

## What comes from 570

Read on `origin/kiruna/570-albums-and-tracks-can-be-sorted-by-when` (PR #530). I could read its plan, server, web code
and tests, and found no part missing. The build starts after its merge. This task changes nothing on the server.

- `modifiedAt` on each album of `GET /api/albums/all`: the date of its most recently modified file.
- `TrackSort.Modified` for `GET /api/tracks/page` and `GET /api/tracks/ids`. Newest first, equal dates by title.
- The name "Recently modified", and its place in each menu.

## What changes

**Albums.** `AlbumSort` gets `modified`. `AlbumOrder` sorts once per change, as for the other sorts, so Downloaded only
and offline work with it. The rules are the web's: dates to the second, equal dates by title (numbers in number order),
and the added date for an album without a modified date. The dates are saved with the album list the app already keeps.

**Tracks, online.** The page asks for `sort=Modified`. Find, Play and a tap on a row use the same query, so they follow.

**Tracks, offline.** Tracks in the API have no date, so the phone can't sort its downloaded tracks alone. It keeps the
server's order for them:
- A new model, `ModifiedOrder`, asks `GET /api/tracks/ids?sort=Modified&count=100000` and saves the places of the
  downloaded tracks only, in a small table of the app database.
- It asks only when there are downloads, and only when an album date changed or a downloaded track has no place yet. It
  runs in the background after the library or a download's track list loads, one call at a time.
- It saves the album dates' mark (count and sum) with the places, so a failed call is made again at the next load.
- A track the server no longer has gets the last place, so the phone doesn't ask for it at each load. Tracks without a
  place come last, by title. Sign out deletes the places.

**Letter headings.** With Recently modified, Tracks is one group with no heading.

**A list that is up to date.** Tracks keeps each sort's list until the track count changes. A changed file keeps the
count, so the kept Recently modified list would stay old. It loads again when the album dates' mark changes. The rows on
screen stay until the page is opened again or gets another sort.

**An older server.** The option shows only when an album in the list has `modifiedAt`. The server's version can't tell:
570 and the betas before it are all 2.1.0. If the choice was saved and the server has no dates, Albums uses Recently
added and Tracks uses Title. The saved choice stays for a newer server.

**Copy**
- Albums sort menu, after "Recently added": — → Recently modified
- Tracks sort menu, after "Artist": — → Recently modified
- VoiceOver, Albums sort button: — → Sort: recently modified

The choice is stored as now (`albumsSort`, `tracksSort`).

## Speed

- The page's own requests stay the same: 200 rows at a time. The other sorts do no extra work.
- The ids are 39 bytes a track (measured): about 1.2 MB for 30,000 tracks. No page waits for this call, and it is read
  off the main thread.
- One group can hold 30,000 rows. Measured with fake data in a Release build on the simulator, five rounds: scrolling
  300 steps takes about 1.8 s of main-thread time with Recently modified and with Title, so the list stays one group.

## Files

In `src/clients/Coral.iOS/Coral`:
- `App/AlbumOrder.swift`: the sort, whether the server has dates, the dates' mark
- `App/TrackList.swift`: the server's name for the sort, the group with no heading, the downloaded order
- `App/LibraryTracks.swift`: passes the places, loads again when dates changed
- `App/ModifiedOrder.swift` (new)
- `App/LibraryStore.swift`: the table
- `App/AppModel.swift`, `Player/Downloads+Jobs.swift`: when `ModifiedOrder` runs, and sign out
- `UI/LibraryTabs.swift`, `UI/Collections/TracksView.swift`: the options and the heading
- `UI/LibraryListsDesign.swift`, `CoralTests/Shots/ShotCases.swift`: a shot of Tracks by Recently modified
- `openapi/openapi-generator-config.yaml`: adds `TrackIds` to the generated calls
- `API/Generated`: from `scripts/generate-client.sh`. `modifiedAt` is optional in the spec, so saved albums and older
  servers still read.
- `docs/design/ios/README.md`: the sort menus and the letter headings

## Tests

New, one for each thing a user would notice:
- `AlbumOrderTests`: newest first, equal dates by title, with Downloaded only.
- `AlbumOrderTests`: a server without the dates: no option, and a saved choice shows the default sort.
- `TrackListTests`: downloaded tracks in the server's order with no letter headings, a track without a place last.
- `LibraryTracksTests`: the list loads again when a date changed, and the order the server gave is there offline after a
  new start.

Existing tests to run, in parts: `AlbumOrderTests` (its loop over all sorts compares with old code, so it leaves out
the new one), `TrackListTests`, `LibraryTracksTests`, `TrackShuffleTests`, `LibraryStoreTests`, `OfflineFirstTests`,
`ReleaseDateTests`, `DownloadSessionTests`, `DownloadStoreTests`, `SignOutTests`. UI: `TracksUITests`,
`LibraryTabUITests`, `OfflineUITests`. Also `scripts/lint.sh`. CI runs the rest.

By hand, with the merged server on music that can be written:
- Touch a file, then compare Albums and Tracks with the web app. Do the same offline and with Downloaded only.
- Start the app again: the choice is still there. Play from a row in the new sort.
- Look at both menus in light, dark and the largest text.
- Use a server from before 570: no option, no error.

## Open questions

None that stop the work. Assumed:
- Tracks gets no Downloaded only. "Works with Downloaded only" is about Albums, and about Tracks offline.
- Offline, the order is the one from the last time the phone reached the server.

## Size

About 170 lines of app code, without tests, the design case and generated files. The offline order of tracks is about
90 of them.
