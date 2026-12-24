# 467: Tracks and its Shuffle are easy to reach on the iPhone

## In the app now

I ran main's app on the simulator, against the coral test server (31 albums, 596 tracks). For a large library the
debug setting `CORAL_DEBUG_TRACK_COPIES=46` repeats those tracks, which gives 27,416.

- Home, Artists and Albums have no way to Tracks. The only way is Playlists > Tracks (third row) > Shuffle: three taps.
- The Tracks page has Find in tracks, the count, Play and Shuffle.
- Shuffle started a track. From the code: it puts the whole list in the queue (27,416 items), long and hidden tracks
  included.
- From the code: the Tracks page and the Playlists tab both load `GET /api/tracks`, which is every track. 596 tracks
  are 679 KB, so 30,000 are about 34 MB. The app gives that request 30 s in all. On a slow network the page fails.
- With an empty library, Home and Albums say "Loading your library…" with no end. Tracks says "No tracks yet."

## Goal

- Tracks is easy to find and reach, with no big button on Home.
- Shuffle follows #466: up to 500 random tracks from one request, in a new order each time, without tracks over
  20 minutes and hidden tracks. It is never refilled. It starts at once, also with 30,000 tracks.
- Home opens as fast as now.

The task's older lines "nothing repeats before everything has played" and "Shuffle all on Home" are dropped, as in #466.

## 1. The way to Tracks (UI on this branch, pick one)

All three are built from the app's own parts. `TracksEntry` switches between them for the screenshots. The build keeps
the chosen one and deletes the switch and the other two.

- **A. Home pill (recommended).** A small "Tracks" pill in Home's top bar, beside the account button. That space is
  empty today, so nothing on Home moves. Tracks is one tap from launch, Shuffle is two. The Playlists row stays.
  The pill scrolls away with the bar, like the other tabs' controls.
- **B. Albums switch.** Albums | Tracks at the top of the Albums tab, as on Favourites. Shuffle is three taps, as now,
  and the switch pushes the albums down. The page is still called Albums while it shows tracks.
- **C. Playlists row.** Tracks moves to the top of Playlists and gets a Shuffle button. Shuffle is two taps, but it
  stays in the tab where the tester did not look.

A Tracks tab is out: with Search there would be six, and Apple's guidelines set five as the most on iPhone.

| | Empty library | Very large library | Offline |
| --- | --- | --- | --- |
| A | no pill | the same pill | pill only when something is downloaded |
| B | no switch | the same switch | the switch stays, Tracks lists the downloaded tracks |
| C | "0 tracks", no Shuffle button | "27,416 tracks" | greyed when nothing is downloaded, as now |

A makes no request and only checks whether there are albums or downloads, so Home opens as fast as now.

## 2. Shuffle, Play and a tap on a row

The endpoints are in main and answer on the test server. Nothing is missing.

- **Shuffle:** `GET /api/tracks/shuffle?limit=500`, with `find` when Find in tracks has text. With text it plays
  exactly the matches, up to 500, long and hidden ones included. The queue plays the server's order from its first
  track. The shuffle button in Now playing stays off, as in #466.
- **Play and a row:** with the server's list on screen, one `GET /api/tracks/page` request, with up to 100 rows before the row and 500 from it. The queue
  starts at that row. With the shuffle button on, that row plays first and the rest follow in random order.
- **Late answers:** an answer is dropped when the user started something else after the tap.
- **Failure:** the glass notice says "Can’t shuffle. Try again." or "Can’t play. Try again." The queue stays.
- **The downloaded list on screen** (offline, while the server's first answer loads, or after it failed): Play, a row
  and Shuffle play from that list, with no request. Its rows have other places than the server's, so its places are
  never sent to the server. The list a row was drawn from decides, also when the server's list arrives during the tap.
  - Play and a row: the same window, up to 100 rows before the row and 500 from it, in the list's sort and Find.
  - Shuffle: up to 500 of the downloaded tracks, with the same rules for long and hidden tracks and for Find.
  - C's Shuffle button has no list on screen: it asks the server when online, and uses the downloads when offline.
- **Hidden tracks are saved on the phone.** Today `Recommendations.hidden` is only in memory and starts empty, so after
  an offline launch no track counts as hidden. The ids go into the app database (`LibraryStore`, a new table) after
  each load from the server and each hide or recommend again, and only the rows that changed are written. The launch's
  restore reads them back, and a list the server already sent wins over the saved one. Sign out clears them, and a
  restore still running then does not bring them back. After the update, the first load from the server fills the table.
- **Play on:** goes through `Player.play` as now. The hub takes 500 tracks since #466.

## 3. The Tracks page loads in pages

- 200 rows at a time from `GET /api/tracks/page`, the next 200 as you scroll. The server sorts and finds. Find keeps
  its 250 ms pause in typing.
- The Playlists row's count comes from the same endpoint's `total` with `limit=1`.
- `GET /api/tracks` is no longer called by the app.
- Letter headers stay. **One visible change:** the server puts numbers and symbols first, so "#" comes before A.
  Names in other scripts (山下達郎) come at the end, under a second "#". Today both sit at the end.
- Until the server answers, and when it does not, the downloaded tracks show with ↓, as now.

## Copy

- — → "Tracks" (A: the pill. B: the switch)
- — → "Can’t shuffle. Try again."
- — → "Can’t play. Try again."
- VoiceOver, C only: — → "Shuffle all tracks" (the label the Tracks page's Shuffle has today)

The two error lines are #466's.

## Files (in `src/clients/Coral.iOS`)

- `Coral/UI/Collections/TracksEntry.swift` (on this branch; the chosen option stays, under its own name),
  `UI/HubView.swift`, `UI/Playlists/PlaylistsPage.swift`, `UI/Components.swift` (a pill with a glyph).
- `Coral/UI/Collections/TracksView.swift`: reads pages. The split into page, sort button and content stays only with B.
- `Coral/App/LibraryTracks.swift`: pages, total, Find and sort through the server; the local list for offline.
- New `Coral/App/TrackShuffle.swift`: the Shuffle, Play and row requests, late answers and the offline rules.
- `Coral/App/Recommendations.swift`, `App/LibraryStore.swift` (and its owner's tables), `App/AppModel.swift` (restore
  and Sign out): the saved hidden ids.
- `Coral/App/Playlists.swift`, `UI/OfflineViews.swift`: a notice with no cover (on this branch).
- `openapi/openapi-generator-config.yaml`: `TrackPage` and `Shuffle` in, `Tracks` out. Then `scripts/generate-client.sh`.
- `docs/design/ios/README.md`: the way to Tracks, Shuffle's rules, the "#" order, the notice with no cover.

## Tests

- **Unit** (`CoralTests`, fake answers): pages join in order with no double rows; a new sort or Find drops older
  answers; the "#" groups; a row's request around its place, also at the start and end; a late Shuffle answer changes
  nothing; a failure keeps the queue and shows the notice; offline Shuffle leaves out long and hidden tracks and stops
  at 500; with the downloaded list on screen (offline, loading, failed) Play and a row start the right track and send no
  request, also when the server's list arrives after the tap; the hidden ids come back after a relaunch with no server,
  follow a hide and a recommend again, and are gone after Sign out, also when it comes during the restore. `TrackListTests` changes with the list.
- **UI** (`TracksUITests`, coral service): the chosen way opens Tracks; Shuffle plays; two Shuffles give two queues;
  Find then Shuffle plays only matches. Then `LibraryUITests`, `PlaylistsUITests`, `OfflineUITests` and the smoke tests.
- **By hand, for the report:** Release build with 30,000 tracks, before and after: time to Home's first frame, time to
  the first row of Tracks, time from Shuffle to sound, and main-thread time while scrolling. The library is a scratch
  Coral.Api on a copy of the test database with its tracks repeated, as in #466.

## Designs

Real views with the coral service's music, dark and light. Repeated rows come from the repeated test tracks.
The empty library is a real server with no music. The failed Shuffle is the real notice, triggered by hand.
Not shot: offline with downloads.

## Open questions

1. Which way in: A, B or C? My pick is A.
2. "#" first on the Tracks page (section 3). My pick is yes: it is the order web and desktop have.
3. An empty library leaves Home on "Loading your library…" for good. That is not part of this task. I suggest a task
   of its own.
