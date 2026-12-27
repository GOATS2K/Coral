# 546: Your mixes on the Library page of the iPhone app

The design is `design/ios-library` at 93a5ff91, made in the real app and approved. #511 (PR #436) is in main, and this
branch has it, so I read all of its code. The server part (#540, PR #402) is in main too.

Write as little code as possible to solve the problem.

## In the app now

I ran main and the design branch on the simulator, against the coral test server (31 albums, 596 tracks, 6 mixes).

Main:

- Library has Albums and Artists side by side, and Tracks across the page. Nothing lists the mixes.
- The menu of a 79 minute track has nothing about Mixes.

The design branch:

- Tracks and Mixes stand side by side. Mixes says 6 and lists the longest first ("Various Artists · 1 h 19 min").
- A swipe took one mix off. The notice offered Undo and "Remove 2 more from this album". That took the other two, and
  one Undo brought back all three.
- After a new start, Library opened on Mixes.
- Offline all six are listed, greyed: none was downloaded.
- **A fault:** in Search I took a mix off and added it back at once. "Added to Mixes" opened behind the "Removed from
  Mixes" notice, which was still there, so it can't be read.
- The branch keeps the removed tracks on the phone only.

The server:

- `GET /api/mixes/tracks` gives the same six, with total and artwork.
- `PUT` with "no" for one of them answers `changed` (1) and `more` (the 2 others of its album). "Yes" brings it back.
- An older server has no such call. By its code, one with tracklists (#460) reads "tracks" as an id and answers 400.
  One before that answers 404. The test server answers so for a wrong id and for an unknown address.

## Goal

The user finds, plays and tidies up their mixes in Library, also offline.

## What comes from #511

`LibraryPage` and its tiles, `LibraryShell`, the remembered page, the Library routes, `greyed`, `NoticeStay`,
`QueueNotice`, and the saved library. I change them only where Mixes needs it.

## What changes

### 1. The list (`Mixes`, a new model)

- Loads `GET /api/mixes/tracks` after each library load, as the hidden tracks do: at launch, when the app comes back to
  the front, and when the server is back. Home does not wait for it. It asks for 600 at a time until it has all.
- Saved in the app's database in a table of its own, and only changed rows are written. Sign out clears it.
- 400 or 404: an older server. The list and its saved rows go. Any other failure keeps the list.
- An answer after a sign-out is dropped. An answer of a load that started before a change is dropped too, and the list
  loads again. Otherwise a removed mix would come back.

### 2. The tile and the page

- With a list: Tracks and Mixes side by side, as on the branch. Without one: Tracks stays wide. On the first start after
  the update, the tile appears when the list has loaded.
- The page as on the branch: rows with a 64pt cover, artist and length, the menu, and swipe to Remove. The length is in the
  app's one format (`durationText`), so an hour is "1 h", where the branch had "1 h 0 min".
- A tap plays the mix and the others after it, at most the 100 before and 500 after, as on Tracks.
- Now playing's title opens Mixes, as for the other Library pages. The playback hub gets "Other" with the name.
- Library opens on Mixes after a new start when the user left it there. If nothing is saved and the load fails, the page
  shows the usual error with Try again.

### 3. Remove and add

- The change goes to the server first, then the list follows the answer. "Remove 2 more" uses the server's `more`, and
  Undo sends every track of the notice back.
- The menu item is in every track menu, as on the branch. A track on the list has "Remove from Mixes". Another track over
  15 minutes has "Add to Mixes".
- **15 minutes, where the branch has 30:** 15 is the server's limit. A 20 minute track with a tracklist is in Mixes. With
  30, the user could take it off and not add it back.
- An older server: no menu item.
- **One notice at a time**, both ways. A Mixes notice closes the short glass notices, and a new one of those ("Added to
  Mixes", "Added to queue", "Playing next") closes the Mixes notice.
- When the server refuses or does not answer, a notice says so.

### 4. Offline

- The saved list shows. Mixes on the phone play, the others are greyed, and a tap on one says why, as on other pages.
- Remove and Add change nothing offline. A toast says so, as for recommendations.

## Copy

| Before | After | From |
| --- | --- | --- |
| — | Mixes | branch |
| — | Remove (swipe) | branch |
| — | Remove from Mixes / Add to Mixes | branch |
| — | Removed from Mixes | branch |
| — | 3 tracks removed from Mixes | branch |
| — | Still in your library. | branch |
| — | Remove 2 more from this album | branch |
| — | Added to Mixes | branch |
| — | Tracks of 30 minutes or more appear here. (empty page) | branch |
| — | Can’t change Mixes. Try again. | new, as "Can’t play. Try again." |
| — | You’re offline / You can change Mixes when you’re back online. | new, as for recommendations |

VoiceOver: "Mixes, 6", and a row is "title, artist, 1 h 19 min" with the action "Remove from Mixes".

## Files (in `src/clients/Coral.iOS`)

- New: `Coral/App/Mixes.swift`, `Coral/UI/LibraryTab/MixesPage.swift`, `Coral/UI/LibraryTab/MixNoticeView.swift`
- `Coral/App`: `AppModel` (owns the model, load, reset, title), `LibraryStore` (the table), `Navigation` (the route),
  `CoralApp` (the page and the notice), `HubMapping`
- `Coral/Player/QueueItem.swift` and `Coral/UI/NowPlaying/NowPlayingView.swift`: the page the music came from
- `Coral/UI/LibraryTab/LibraryPage.swift`: the tile. `LibraryDesign.swift`: Mixes in the previews
- `Coral/UI/Library/TrackMenuItems.swift`: the menu item
- `openapi/openapi-generator-config.yaml`: `MixTracks` and `MarkMixes`. `Coral/API/Generated` as the script writes it.
  I compared the spec with the one #511 used: no new required field in what the app reads
- `docs/design/ios/README.md`: the four tiles, the Mixes page, the notice, the menu item

No change to the server.

## Tests

- **Unit** (`MixesTests`, on the fake server of the Tracks tests):
  - 400 and 404 clear the list. A lost connection keeps it.
  - Remove, remove more, and Undo of all. Add puts a track in its place. A refused change shows the notice.
  - A late load does not bring a removed mix back. A sign-out drops a late answer.
  - Offline: nothing is sent.
  - The menu item for 15:00, 15:01, and a 20 minute mix.
  - The list is saved, loaded, and gone after sign out (in `LibraryStoreTests`).
- **UI** (`LibraryTabUITests`): open Mixes, take one off, the two others, Undo. In Search, remove and add back at once,
  and read "Added to Mixes". A new start opens on Mixes. It puts back what it changed, and skips with no mixes.
- **As a user, about 15 minutes** on the simulator with `scripts/test-server.sh`: open, play, remove, undo, add from
  Search and from an album. Download one mix, go offline, play it, tap a greyed one. Light, dark and the largest text.
- **Older server:** a small proxy in front of the test server answers 400 for the call. Tracks is wide, and the menu has
  no item.
- `LibraryStoreTests`, `LibraryFacetsTests`, `NavigationLightingTests`, `HubMessageTests`, and `LibraryUITests` for the track
  menus. Shot cases for the page, the empty page and the tiles. `scripts/lint.sh`. PR checks run the rest.

## Decided

1. "Add to Mixes" shows from 15 minutes, for the reason in part 3.
2. The two new lines in the copy table are approved.

## Left out

- Now playing's More options has no Mixes item on the branch, so it gets none here.

## Next tasks

1. Tracklists on the iPhone.

## Size

About 300 lines of app code, without tests, previews, docs and the generated client. About 130 of them come from the
design branch.
