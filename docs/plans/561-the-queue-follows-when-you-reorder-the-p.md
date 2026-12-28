# 561: The queue follows when you reorder the playlist you are listening to, on iPhone

## In the app now

I built main and ran it on the simulator against the coral service, with a playlist of six tracks. I pressed Play,
paused on track 1 ("Flash Meters"), chose Edit and dragged the last track ("Daydreaming") to second place.

- The playlist page showed the new order: Flash Meters, Daydreaming, Luminosity, ...
- Up next kept the old order: Luminosity, Roseville Funk, Memories of You, 12 & Woodward, Daydreaming.
- Next played Luminosity. The playlist shows Daydreaming there.

Read in the code, not seen on screen:

- `Playlists.move` moves the entry, then sorts by the old positions. The page has the old order until the server answers.
- When a save fails, the page asks the server for the playlist. If that fails too, the page keeps what it has.
- Two quick moves are sent side by side, so an older answer can replace a newer order.

## Goal

After a reorder, the tracks below the playing one in the playlist come next, at once. The playing track plays on.

## How it behaves

- **Which queue**: one started from this playlist (`context`), on this iPhone. In it, only tracks played from the
  playlist move. Any other queue is left alone.
- **A track of the playlist is playing**: after it come the playlist's tracks that now stand below it. Tracks that now
  stand above it go before it. So a played track dragged below the playing one plays again.
- **Tracks you added**: Play next tracks stay right after the playing track. Added tracks at the end stay at the end.
  One in between keeps its distance from the playing track. A track added while the last playlist track plays still comes
  next when the playing row moves up.
- **A track you added, or a More like this track, is playing**: the playlist's tracks still to come take the new order
  among themselves. Played ones stay played, wherever they are dragged. So with 1, 2, 3 and the added X playing after 1,
  dragging 1 to the end leaves 2 and 3 next. After the playlist has ended, a reorder queues nothing again. #560 plans the
  same for desktop.
- **Shuffle on**: the queue stays. Only the order that comes back when shuffle goes off changes. While an added or More
  like this track plays, that whole order follows the playlist, also the tracks before the playing one.
- **Autoplay's track** that waits after the last track is taken out before the reorder and lined up again after it. It
  never plays before the playlist's tracks.
- **The same track twice**: each queue item knows its playlist entry, so the right copy moves. Items that came from
  another device (Play on) have no entry. They are paired with the entries in order.
- **Save fails**: playlist and queue both go back. The queue gets its exact order from before the move, also when the
  next track has started since. If you changed the queue in the meantime, also between two moves, it takes the
  playlist's old order.
- **Nothing is added or removed**: a track you swiped out of the queue stays out.

## What changes

1. `QueueItem` gets `entry: String?`, the playlist entry it was played from. The playlist page passes the entry ids, and
   the offline filter in `play(tracks:)` keeps them matched to the tracks. It stays on this iPhone.
2. New `PlaylistQueueOrder` (plain functions, no player): pairs items with entries, and gives the new order from the
   items, the playing one and the entries. When the playing item is not from the playlist, it only sorts the playlist's
   items after it, in the places they have (for the saved order: all of them). The shuffled queue's saved order goes through the same function.
3. New `Player` extension in the same file, `follow(playlist:from:to:)`, and a restore for a failed save. They use
   `editQueue`, which keeps the playing item and its position and only replaces what mpv plays next. An unchanged order
   touches nothing. Autoplay lines up again after it, and Play on gets the new order through the usual report.
4. `Playlists.move` renumbers the positions, so the page shows the new order at once, and tells the player.
   Moves are sent one after another. Only the last answer is shown. A failure drops the moves waiting behind it and
   puts back the last order the server sent, then asks the server as today. If the server's order differs from ours,
   the queue takes the server's.
5. `Player.load` sets `loaded` from the current index when the link arrives. Today it uses the index from before, which
   is wrong when the queue moved while the track loaded. The next track would then not be ready.
6. `docs/design/ios/README.md`, Playlist page: one line on what the queue does. The web and desktop rule stays.

No new UI and no new copy.

## Files

- `Coral/Player/PlaylistQueueOrder.swift` (new)
- `Coral/Player/QueueItem.swift`, `Player.swift`, `Player+Engine.swift`
- `Coral/App/Playlists.swift`, `Coral/UI/Playlists/UserPlaylistView.swift`
- `CoralTests/PlaylistQueueOrderTests.swift` (new), `CoralTests/PauseWhileLoadingTests.swift`
- `CoralUITests/PlaylistReorderUITests.swift` (new)
- `docs/design/ios/README.md`

## Tests

Unit tests, no server:

- Order: a move below the playing track, above it, across it, and of the playing track itself.
- Play next, Add to queue and in-between tracks keep their place.
- An added track plays after 1 of 1, 2, 3: dragging 1 to the end leaves 2, 3 next, and dragging 3 above 2 gives 3, 2.
  More like this plays after the playlist has ended: dragging the last track to the top changes nothing in the queue.
- An added or More like this track plays with shuffle on: shuffle off gives the whole new order.
- Autoplay's track is lined up and the playing last track moves up: the playlist's tracks come first.
- A track added on the last track stays next when the playing row moves up.
- A track that is in the playlist twice: each copy, with entry ids and without. An offline start that skipped tracks.
- Shuffle on: the queue is the same, and shuffle off gives the new order.
- Another playlist, an album, a radio and a mirrored queue do not change.
- The playing item, position and pause state are the same after a move. `load` is not called again. A move while the
  link loads still gets the right next track.
- Moves with a fake save: shown at once, two quick moves, a failure, a failure of the second, a failure after the next
  track started, a failure after the queue was edited, and a failure with the server away.

UI test on the coral service: play, reorder, check Up next, tap Next, check the title. I also compare the playing
position before and after the drop, and take screenshots of Up next.

Runs: the new and changed classes, plus `PlayerQueueTests`, `RecommendationsTests`, `HubMessageTests`,
`PauseWhileLoadingTests`, `PlayReportTests`, `PlaySeedTests`, `OfflineFirstTests`, and `PlaylistsUITests` and
`QueueUITests`. CI runs all unit tests and the smoke tests on the PR.

## Open questions

Decided by the user, as in #560: the playlist's order wins over a queue reordered by hand, and a heard track dragged
below the playing one plays again.

- Music plays on another device through Play on, and you reorder on the iPhone. The queue there stays for now. Play on
  has no command for the order behind shuffle, so this needs a change on the server and in every app.
- A failed save shows no message today. It stays so, since the task has no new UI.

## Next tasks

- The queue on another device (Play on) follows a reorder made on the iPhone.
- A message when a playlist change can't be saved, as "Couldn’t move <title>" on desktop.

## Size

About 170 lines of app code.
