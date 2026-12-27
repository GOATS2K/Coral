# 560: The queue follows when you reorder the playlist you are listening to (desktop)

## In the app now

Run headless with the real window and the real music of the `coral` server, on a playlist of 5 tracks. The audio
engine was the tests' fake one.

1. Play on the playlist page. The queue is 1, 2, 3, 4, 5 and track 1 plays.
2. Focus the last row and press Alt+Up three times. The page shows 1, 5, 2, 3, 4 at once, and the server saves it.
3. The queue is still 1, 2, 3, 4, 5. Next plays track 2. The page shows track 5 below the playing track.

`PlaylistPageViewModel.Move` never tells the player. `PlaylistReorderTests.ThePlayingQueueKeepsItsOrder` and the design
rules ("The queue keeps its order") hold that on purpose.

## Goal

Reorder the playlist you are listening to, by drag or with Alt+Up / Alt+Down, and the queue follows at once. The
playing track goes on without a stop, a seek or a restart. No new UI and no new copy.

## What happens

"The playlist's tracks" are the queue entries that were started from this playlist (`QueueItem.Playlist`). All others
(Play next, Add to queue, autoplay) are "other entries". An album or playlist added with Add to queue is one of those too.

| Case | Result |
| --- | --- |
| A playlist track plays | The tracks above it in the playlist are before it in the queue, the tracks below it come next. A track that was already played and moves below it plays again. |
| The playing row itself moves | The same: it plays on, and what now stands below it comes next. |
| Another entry plays (Play next, autoplay) | The playlist's tracks still to come take the new order among themselves. Played ones stay played. |
| Other entries | They stay on their side of the playing track. Those that come directly next still come directly next. Others keep the same number of playlist tracks behind them, so Add to queue stays last. |
| Up next was reordered by hand | The playlist's tracks take the playlist's order again. |
| Shuffle is on | The queue stays. The order kept for "shuffle off" changes by the same rules. |
| The same track twice | Each queue entry knows its playlist entry, so the right copy moves. |
| The save fails | The queue gets back the exact order it had before the failed move, with the playlist. The track that plays then plays on. |
| Another playlist or album plays | Nothing changes. |

A track added to or removed from the playlist while it plays still doesn't change the queue, as today.

## What changes

- **`Playback/PlaylistOrder.cs`** (new): plain functions on lists, with no player state.
  - `Arrange(items, current, playlist, ranks)`: the table above. It is used for the queue and for the shuffle-off order.
  - Finding the copy: an entry with a playlist entry id uses that id. An entry without one (from another device, or from a
    `resume.json` of an older version) takes the first free playlist entry with the same track, in the order before the
    move. Entries that match nothing count as other entries.
- **`Playback/Player.cs`**:
  - `QueueItem` gets `Guid? PlaylistEntry`: the `playlistTrackId` it was played from. It stays on this computer and in
    `resume.json`. The hub has no field for it.
  - `FollowPlaylist(playlist, before, after)`: drops the lined-up autoplay track, arranges the queue through `EditQueue`
    (the engine only gets a new next track), then lines up autoplay again. With shuffle on it only changes
    `_unshuffled`. No change in the order means no call to the engine. It returns the order from before the move.
  - `PutBack(order)`: that exact order again. When the queue has other entries by then, or shuffle was switched, the
    page calls `FollowPlaylist` with the server's order.
  - `Load`: when the queue is edited while the stream link is on its way, `_loaded` gets the old index. The next track is
    then never handed to the engine, and the music stops at the end of the track. Play and a quick reorder would hit
    this, so `_loaded` takes the index of that moment.
- **`ViewModels/LibraryPages.cs`** (`PlaylistPageViewModel`):
  - The page's Play, Shuffle and rows give each queue entry its playlist entry id.
  - `Move` calls `FollowPlaylist` at once. Each save keeps the queue order from before its own move. Moves are saved one
    after another, so the first one that fails puts back the right order for all that are dropped.
  - When the server answers with another order than the one on screen, the queue follows that one too.
- **`ViewModels/Menus.cs`**: `PlayFromStart` (a playlist card's play circle) gives the playlist entry ids too.
- **`docs/design/web/README.md`**, Playlist page, Reorder: "The queue keeps its order." → "Desktop: the queue follows the new
  order when it was started from this playlist. Web: the queue keeps its order." It is a design rule. Nobody sees it in the app.

Everything runs on the UI thread, as the player does today. No locks.

## Tests

- **`PlaylistOrderTests`** (new, plain lists): every row of the table; moves up, down, first and last, of the playing row and
  of others; Play next and Add to queue entries, several of them, also when the playing row moves to the first or last place;
  the same track twice, with and without entry ids, and with one copy taken out of the queue; an entry that is no longer
  in the playlist.
- **`PlayerTests`**: after `FollowPlaylist` the engine gets a new next track and no `replace`, `seek` or `pause`; the position
  stays; the engine moving on plays the new next track; autoplay lines up again when the playing row becomes the last; repeat
  all; an edit while the stream link is on its way still hands over the next track (fails without the `Load` fix).
- **`PlaylistReorderTests`**: `ThePlayingQueueKeepsItsOrder` becomes `ThePlayingQueueFollows`. New: Alt+Up / Alt+Down and a
  drag in the real view; shuffle on, then off; a failed save, also with three moves on their way, with a Play next made
  meanwhile, and with the next track started meanwhile; another playlist and an album in the queue stay; offline nothing
  changes; Play from a card.
- **`PlaylistReorderLiveTests`**: play, reorder and go to the next track on the real server, one track twice.
- **The code that uses it**, run in the box: the Player, PlayReport, PlaySeed, RemoteControl, TrackDrag, Menu, Picking,
  Shuffle, Mix, HiddenTracks, PlaylistMoreLikeThis, Resume and Update tests.
- The pull request's checks run the whole suite (`dotnet.yml`).
- With real sound, if libmpv loads in the box: reorder while a track plays, and check that the position runs on.

## Open questions

The plan goes on with these answers. Say if you want another one.

- **Play on:** when this app controls another device, that device owns the queue. This plan changes only music that plays on
  this computer. See Next tasks.
- **Add to queue while the last playlist track plays:** that track is next and last at once. When the playing row then moves
  up, it still comes next, before the playlist's tracks.

## Next tasks

- Play on: reorder the playlist while another device plays it. The hub can move an entry, but has no command for the
  shuffle-off order.
- The same in the web app and in the iPhone app.

## Size

About 150 lines of app code: `PlaylistOrder.cs` 70, `Player.cs` 50, `LibraryPages.cs` and `Menus.cs` 30.
