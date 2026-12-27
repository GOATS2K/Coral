# 547: Tracklists for mixes on the iPhone, part 1: the mix's page and the player

The player's design is `design/ios-mix-tracklist` at f9001d69, approved. Its two commits are on this branch, unchanged but
for main's newer lines. The other screens are new here, and their pictures wait for approval.

Write as little code as possible to solve the problem.

## In the app now

I ran main and this branch on the simulator, against the coral test server. The server made a real tracklist for
"We Are 21 Continuous Mix (Continuous Mix 2)": 34 tunes, 29 known, 5 maybe, one of them with 3 matches.

Main:

- The mix is one row of an album and one long track in the player. Nothing says what plays.
- The player shows the mix's name and "Various Artists". Up next has the album's next track. More like this is under it.
- By its code, Next leaves the mix for the next queued track, also on the lock screen.

This branch, with the tracklist read from a file:

- The page, the mini player, the full player and the tracklist show the tune of the moment, as in the pictures.
- **A fault to fix in the build:** a tap on a tune of a mix that isn't playing starts the mix at 0:00. The seek comes before
  the audio is loaded and is lost. By the code, every seek while a track loads is lost, also one from another device.

Not done: I could not open the web app. Chrome does not start in this task's sandbox. I read the web's code and its rules.

## Goal

A user sees what plays in a mix, goes from tune to tune, and finds the tracklist on the mix's own page, also offline.

## What comes from #546 (PR #449)

The plan and all of the code could be read. I use its `Mixes` list, its conversion of the server's tracks, its table style in
`LibraryStore`, and its two operations in the generator's config. #546 is merged, and this
branch has it. The pictures were taken on the merged code. The client is generated again for the new operations.

## What changes

### 1. The tracklists (`Tracklists`, a new model)

- `GET /api/mixes` after each library load says which tracks have a tracklist. A menu then has "Go to tracklist".
- `GET /api/mixes/{trackId}` when the mix's page opens, when the mix starts to play, and for a downloaded mix.
- Each loaded mix is saved in the app's database, one row per mix. Sign out clears them. A failed load keeps the saved one.
- The phone has no connection to the library hub. While Coral looks, the open page asks again every 2 seconds (`Poll`).
  It also asks `GET /api/mixes`: the found count and the percent are only there.
  It stops when the page isn't on screen: Coral in the background, another tab, the player or Settings over it.
- The playing mix is followed too while Coral looks for its tunes, wherever the user is in Coral: `GET /api/mixes` every 10
  seconds. When the search ends, the player gets the tracklist. In the background nothing is asked. Coming back to Coral
  loads the list again.
- An older server answers 404: no tracklists, and the app is as today.
- It takes the place of the design's file (`CORAL_DEBUG_MIX`, `loadDesign`) and of `confirmed`. The design's own types give
  way to the generated ones.

### 2. The mix's page

- Like an album's page: cover, title, artist, "Mix · 1 h · 29 of 34 tracks known · 5 maybe", Play, download, the tunes.
  `AlbumView`'s cover and sliding panel move to `CoverPage`, and both pages use it.
- A tap on a tune plays the mix from there. `Player.play` gets a start position, which `load` already takes. On another
  device it sends PlayTracks, then Seek, as the web does. See "Seek while a track loads" for the device that gets them.
- A tune's ··· is the track menu, with "This is right" first for a Maybe. A tune with no track in the library has no ···.
- States: Coral looks, waits, learns the library, can't read the file, or found nothing. Try again calls `/find`.
- It opens from a track's menu ("Go to tracklist") and from the mix's name at the top of the full player.
- "Remove from Mixes" on the page closes it, and the notice with Undo stays. When the tracklist goes or comes back on the
  server while the page is open, the page loads it again.
- Offline: the saved tracklist. If the mix isn't on the phone, the rows are greyed and a tap says why.
- **The tracklist isn't on the phone yet** (pictures 18 to 20). The parts are the album page's. The cover, the title and Play
  stay usable: the mix's track comes from the Mixes list.
  - It loads: the ring.
  - The load failed: the page error with Try again.
  - Offline: the offline notice with Downloads and Try again. When the mix is on the phone, it says "The tracklist opens when
    Coral can reach saturn again.". When the mix isn't on the phone either, it is the album's notice, "This mix isn’t
    downloaded. It opens when Coral can reach saturn again.", and Play is greyed as on an album.

### 3. The player

- As the approved design. New: the seek bar has a 2pt gap where each tune begins.
- "Maybe?" and "This is right" save with `PUT /api/mixes/{trackId}/tunes`, with the revision. The change shows at once and
  goes back when the save fails. After a 409 the app loads the tracklist again. Offline a toast says why nothing changes.
- "w/" shows only for a tune the server marks as `over`.

### 4. The lock screen, Control Center and headphones

- The title is the tune, its cover is the picture, and the mix's name is the album. For "ID - ID" and with no tune known: the
  mix. It is written again when the tune changes. The time stays the mix's.
- In a double it shows the first tune, as the full player's title does.
- Next and Previous go from tune to tune: they already run the same code as the buttons.

### 5. Seek while a track loads

A tap on a tune, Next, the lock screen and another device can all seek before the audio is there. As `startsAt` on the web:

- `load` keeps where it starts in one value, `startsAt`, until mpv says the file is loaded.
- A seek in that time moves `startsAt` and the seek bar. Before the link is there, `load` then gives mpv the new start. When
  mpv has the link but not yet the file, it refuses a seek, so the seek is sent when the file is loaded.
- The retry after "Can’t reach your Coral server" loads at `startsAt`. Today it starts at 0:00.
- Play pressed after that error does the same: `setPaused` calls `load` at 0:00 today, and will load at `startsAt`.
- So PlayTracks and Seek right after each other, from web, desktop or another iPhone, start this iPhone at the tune.

This is in `Player`, for every track, not only mixes.

### 6. Play on

The position and the queue already come from the other device, so the same code finds the tune. Next sends a Seek to it. To
check: another device plays the mix, and the phone shows and skips its tunes.

### 7. Plays

- A mix started from a tune logs one play of the mix, as on the web, so it is in the history and on Last.fm. Today `load` logs
  a play only when it starts at 0:00.
- The one start that logs nothing is a track taken over from another device: that device logged it. `resume` tells `load` so,
  in place of the check for 0:00. A retry of such a load logs nothing either.
- A tune inside a mix logs no play of its own, as on web and desktop. Going from tune to tune stays the same play.

## Copy

| Before | After | From |
| --- | --- | --- |
| — | Tracklist / Show earlier / Maybe / Maybe? / ID - ID / w/ | design branch |
| — | Go to tracklist | web |
| — | Mix · 1 h · 29 of 34 tracks known · 5 maybe | web |
| — | This is right | web |
| — | Finding the tracks in this mix. / This can take a few minutes. | web |
| — | 12 tracks found so far. / 45% of the mix searched. | web |
| — | Waiting for another mix to finish. | web |
| — | Coral is still learning your library. / 431 of 585 tracks. About 2 min left. | web, in two sentences |
| — | Coral can’t read this file. / Try again | web |
| — | Couldn’t look for the tracks. / Try again | web, the button says the rest |
| — | Coral found no tracks from your library. | web, without its line about Import |
| — | The tracklist changed. Try again. | web |
| — | Couldn’t save the tracklist. Try again. | web |
| — | The tracklist opens when Coral can reach saturn again. | new: offline, the mix is on the phone and its tracklist isn't |
| — | This mix isn’t downloaded. It opens when Coral can reach saturn again. / Downloads / Try again | album page |
| — | Couldn’t reach the server. Check the address and that Coral is running. / Try again | album page |
| — | You’re offline / You can change tracklists when you’re back online. | new, as for recommendations |

VoiceOver: a row is "title, artist, Maybe, 10:15, Playing". The pill is "Maybe. Confirm this track".

## Files (in `src/clients/Coral.iOS`)

- New: `Coral/App/Tracklists.swift`, `Coral/Player/MixTracklist.swift`, `Coral/UI/Library/MixPage.swift`, `MixCard.swift`,
  `CoverPage.swift`, `MixDesign.swift` (previews), `Coral/UI/NowPlaying/MixTracklistSection.swift`
- `Coral/App`: `AppModel`, `LibraryStore`, `Navigation`, `CoralApp`, `Favourites`
- `Coral/Player`: `Player`, `Player+Engine` (the start, the retry, the play), `Player+PlayOn`, `Player+LockScreen`, `NowPlayingInfo`
- `Coral/UI`: `MiniPlayer`, `OfflineViews` (`NotDownloaded` takes the new line), `Library/AlbumView`,
  `Library/PageParts`, `Library/TrackMenuItems`, `NowPlaying/NowPlayingView`, `NowPlaying/NowPlayingParts`
- `openapi/openapi-generator-config.yaml`: `Mixes`, `Mix`, `FindTracksAgain`, `SaveTunes`, and `Coral/API/Generated`
- `docs/design/ios/README.md`: the mix page, the player in a mix, the seek bar's gaps, the lock screen

No change to the server.

## Tests

- **Unit**
  - `MixTracklistTests` (from the design): steps, doubles, the heart, a tune nobody knows.
  - `TracklistsTests` (new, on the fake server of the Tracks tests): load, 404, a failed load keeps the saved one, saved and
    gone after sign out, confirm, 409, a failed save goes back, offline sends nothing, a late answer after sign out, a search
    that ends while the mix plays.
    Also what the player and the lock screen show of it: a tune, "ID - ID", the change of tune, Next, and Next in a mix on
    another device, which sends a Seek.
  - `PlayReportTests`: a mix started from a tune logs one play, of the mix. Next in it logs no other. A track taken over
    from another device logs none, also after a retry.
  - `PauseWhileLoadingTests` (real mpv, a link the test holds back): a seek before the link, a seek between the link and the
    loaded file, two seeks in a row (the last one wins), a seek while the server is gone and it comes back
    (by the retry, and by Play), and PlayTracks then Seek from another device. Each plays from the right time. A plain start still begins at 0:00.
- **UI** (`MixUITests`, new): from a track's menu open the page, tap a tune, read it in the mini and full player, Next,
  Previous, open the page from the player. Remove the mix on its page, Undo, and open its tracklist again. It skips with no tracklist on the server.
- **The code that uses what I change:** `LibraryUITests` and the album shot cases (`CoverPage`), `PlaybackUITests`,
  `PlayOnUITests`, `LibraryStoreTests`, `NavigationLightingTests`. PR checks run the rest.
- **As a user, about 15 minutes** on the simulator with a real mix: play from a tune, skip, scrub, the lock screen, confirm a
  Maybe and see it on the server, download the mix and play it offline, open one that isn't on the phone, play it on another
  device, and from another device tap a tune while the iPhone plays. The mix is once in the history. Light, dark and the largest text.
- `scripts/lint.sh` in CI: this Mac has no swiftlint.

## Open questions

1. Split as below? Part 1 is useful alone: tracklists made on web or desktop show on the phone.

## Next tasks

1. **Make a tracklist on the iPhone, and choose between matches.** The offer on an album, "Make a tracklist" in a track's menu,
   what Coral does on the album's page, "Scan complete.", "Maybe · 3 matches" and the Choose track sheet. Its pictures are on
   this task (12 to 17), for one approval. Its views are in the commit "design the tracklist offer and Choose track". The
   build of this task starts by reverting that commit, so no unused code ships, and the next task brings it back.
   About 230 lines, 110 of them written. Its new copy, all from the web but the sheet's line:

   | Before | After |
   | --- | --- |
   | — | This looks like a mix. / 2 tracks look like mixes. |
   | — | Coral can detect the tracks if they are in your library. |
   | — | Make a tracklist / Make tracklists / Hide |
   | — | Scan complete. / 29 of 34 tracks found, 5 maybe. / No tracks found. |
   | — | Maybe · 3 matches / Choose track / 3 matches at 33:15 |

## Size

About 930 lines of app code, without tests, previews, docs and the generated client. About 650 are written on this branch:
300 from the approved player, the rest the page. About 90 of those only moved out of `AlbumView` and `PlayShuffle`. About 280
are still to write.
