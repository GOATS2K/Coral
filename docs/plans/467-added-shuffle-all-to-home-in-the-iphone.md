# 467: Shuffle and the Tracks page work with a very large library on the iPhone

## In the app now

I ran main's app on the simulator, against the coral test server (31 albums, 596 tracks). For a large library the
debug setting `CORAL_DEBUG_TRACK_COPIES=46` repeats those tracks, which gives 27,416. (The setting goes with
`GET /api/tracks`: the server makes the pages now, so a large library comes from a large server.)

- Home, Artists and Albums have no way to Tracks. The only way is Playlists > Tracks (third row) > Shuffle: three taps.
- The Tracks page has Find in tracks, the count, Play and Shuffle.
- Shuffle started a track. From the code: it puts the whole list in the queue (27,416 items), long and hidden tracks
  included.
- From the code: the Tracks page and the Playlists tab both load `GET /api/tracks`, which is every track. 596 tracks
  are 679 KB, so 30,000 are about 34 MB. The app gives that request 30 s in all. On a slow network the page fails.
- With an empty library, Home and Albums say "Loading your library…" with no end. Tracks says "0 tracks" and,
  under it, "No tracks yet."

## Goal

- Shuffle follows #466: up to 500 random tracks from one request, in a new order each time, without tracks over
  20 minutes and hidden tracks. It is never refilled. It starts at once, also with 30,000 tracks.
- The Tracks page opens fast and scrolls smoothly with 30,000 tracks.
- Home does not change. The way in stays Playlists > Tracks. A Library page, a task of its own, gives Tracks its new
  way in.

The task's older lines "nothing repeats before everything has played" and "Shuffle all on Home" are dropped, as in #466.

## 1. The way to Tracks stays as it is

Playlists > Tracks, as today. Home, the tab bar and the Playlists tab keep their look. The Library page is designed and
built in its own task.

## 2. Shuffle, Play and a tap on a row

The endpoints are in main and answer on the test server. Nothing is missing.

- **Shuffle:** `GET /api/tracks/shuffle?limit=500`, with `find` when Find in tracks has text. With text it plays
  exactly the matches, up to 500, long and hidden ones included. The queue plays the server's order from its first
  track. The shuffle button in Now playing stays off, as in #466.
- **Nothing to shuffle** (every track is long or hidden, or the library is empty by now): nothing changes and nothing is
  said, as on the web (#466).
- **Play and a row:** with the server's list on screen, one `GET /api/tracks/page` request, with up to 100 rows
  before the row and 500 from it. The queue starts at the tapped track, found by its id in the
  answer. When it isn’t in it (the library changed), the rows on screen play from its place. A row keeps the shuffle
  button: with it on, the row plays first and the rest follow in random order. Play turns it off and plays in
  order, as on web (#466) and today.
- **Late answers:** an answer is dropped when the user started something else after the tap.
- **Same session:** each request notes the session before it waits and checks it after. After Sign out, also when
  someone signed in again since, the answer starts no music and a failure shows no notice. This is #488's rule for every
  request that starts music, and its check (`app.api === api`).
- **Failure:** the glass notice says "Can’t shuffle. Try again." or "Can’t play. Try again." The queue stays.
- **The downloaded list on screen** (offline, while the server's first answer loads, or after it failed): Play, a row
  and Shuffle play from that list, with no request. Its rows have other places than the server's, so its places are
  never sent to the server. The list a row was drawn from decides, also when the server's list arrives during the tap.
  - Play and a row: the same window, up to 100 rows before the row and 500 from it, in the list's sort and Find.
  - Shuffle: up to 500 of the downloaded tracks, with the same rules for long and hidden tracks and for Find.
- **The server's list on screen, then the phone goes offline:** the rows stay as they are, and Play, a row and Shuffle
  send no request. They play from the downloaded tracks, in the same sort and Find.
  - A downloaded row: the queue is the downloaded tracks, and it starts at that track, found by its id.
  - A row that is not downloaded: the banner "<title> isn’t downloaded", as today, and the queue stays. This also holds
    for the first row, where today another track starts.
  - Play starts at the first downloaded track. With nothing downloaded, today's "Nothing here is downloaded" shows.
  - A request already on its way that fails because the phone went offline follows the same rules.
  - More rows load again when Coral is back online. A new sort or Find while offline shows the downloaded list.
  - Rows look as they do today: the Tracks page does not grey rows, so this adds no new look.
- **Hidden tracks are saved on the phone.** Today `Recommendations.hidden` is only in memory and starts empty, so after
  an offline launch no track counts as hidden. The ids go into the app database (`LibraryStore`, a new table) after
  each load from the server and each hide or recommend again, and only the rows that changed are written. The launch's
  restore reads them back, and a list the server already sent wins over the saved one. Sign out and a new sign-in clear
  them, and a restore still running then does not bring them back. Load, hide and recommend again check the session
  after they wait, like Shuffle, so ids of an earlier account are never saved for the next one. After the update,
  the first load from the server fills the table.
- **Play on:** goes through `Player.play` as now. The hub takes 500 tracks since #466.

## 3. The Tracks page loads in pages

- 200 rows at a time from `GET /api/tracks/page`, the next 200 as you scroll. The server sorts and finds. Find keeps
  its 250 ms pause in typing.
- The Playlists row's count comes from the same endpoint's `total` with `limit=1`.
- `GET /api/tracks` is no longer called by the app.
- Letter headers stay. **One visible change:** the server puts numbers and symbols first, so "#" comes before A.
  Names in other scripts (山下達郎) come at the end, under a second "#". Today both sit at the end.
- An empty library says only "No tracks", in the count's place. No Play, no Shuffle, no second line (on this branch).
  A search with no match keeps "0 tracks".
- Until the server answers, and when it does not, the downloaded tracks show with ↓, as now.

## Copy

- — → "Can’t shuffle. Try again."
- — → "Can’t play. Try again."
- Empty Tracks page: "0 tracks" and "No tracks yet." → "No tracks"

The two error lines are #466's. The last line is the user's.

## Files (in `src/clients/Coral.iOS`)

- `Coral/UI/Playlists/PlaylistsPage.swift`: the Tracks row's count from the page's total.
- `Coral/UI/Collections/TracksView.swift`: reads pages; "No tracks" on an empty library (on this branch).
- New `Coral/App/TrackList.swift`: the rows and letter groups.
- `Coral/App/LibraryTracks.swift`: pages, total, Find and sort through the server; the local list for offline.
- New `Coral/App/TrackShuffle.swift`: the Shuffle, Play and row requests, late answers and the offline rules.
- `Coral/App/Recommendations.swift`, `App/LibraryStore.swift` (and its owner's tables), `App/AppModel.swift` (restore
  and Sign out): the saved hidden ids.
- `Coral/App/Playlists.swift`, `UI/OfflineViews.swift`: a notice with no cover (on this branch).
- `openapi/openapi-generator-config.yaml`: `TrackPage` and `Shuffle` in, `Tracks` out. Then `scripts/generate-client.sh`,
  where `albumsWithoutName` (#489, new in the spec) is optional, so Music folders still reads an older server.
- `docs/design/ios/README.md`: Shuffle's rules, the "#" order, "No tracks", the notice
  with no cover.

## Tests

- **Unit** (`CoralTests`, fake answers): pages join in order with no double rows; a new sort or Find drops older
  answers; the "#" groups; a row's request around its place, also at the start and end; a late Shuffle answer changes
  nothing; a failure keeps the queue and shows the notice; offline Shuffle leaves out long and hidden tracks and stops
  at 500; with the downloaded list on screen (offline, loading, failed) Play and a row start the right track and send no
  request, also when the server's list arrives after the tap; the hidden ids come back after a relaunch with no server,
  follow a hide and a recommend again, and are gone after Sign out, also when it comes
  during the restore; load, hide and recommend again answered after Sign out or a new sign-in change and save nothing;
  with the server's list on screen and the phone offline, a downloaded row plays, a row that is not downloaded shows the
  banner and keeps the queue (the first row too), Play and Shuffle use only downloaded tracks, no request is sent, and a
  request that fails on the way does the same; a Shuffle, Play or row answer after Sign out, and after a new sign-in,
  starts nothing and shows no notice. `TrackListTests` changes with the list.
- **UI** (`TracksUITests`, coral service): Playlists > Tracks opens the page; Shuffle plays; two Shuffles give two queues;
  Find then Shuffle plays only matches; an empty library shows "No tracks", with no "0 tracks", Play or Shuffle;
  offline with a downloaded album, the page lists its tracks and Shuffle plays them.
  Then `LibraryUITests`, `PlaylistsUITests`, `OfflineUITests` and the smoke tests.
- **By hand, for the report:** Release build with 30,000 tracks, before and after: time to Home's first frame, time to
  the first row of Tracks, time from Shuffle to sound, and main-thread time while scrolling. The library is a scratch
  Coral.Api on a copy of the test database with its tracks repeated, as in #466.

## Designs

Only the Tracks page: "#" first and Shuffle fails (both with 29,800 tracks), the empty library ("No tracks") and offline
with a downloaded album. They are the finished app with the coral service's music. The large library is a scratch
Coral.Api with that music repeated 50 times. Shuffle failed through a proxy that answers 500. The empty library is a
real server with no music.

## Settled by the user

- No pill on Home: the user found it "a bit unintuitive". It and the other designs are deleted from this branch.
- A Library page takes its place, as a task of its own. Until then the way in is Playlists > Tracks.
- The empty Tracks page says only "No tracks".
- "#" comes first on the Tracks page, as on web and desktop.
- The endless "Loading your library…" on an empty library is a task of its own, filed by the operator. This task leaves
  it as it is.

No open questions.
