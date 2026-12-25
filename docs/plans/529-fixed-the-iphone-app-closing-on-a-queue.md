# 529: Fixed the iPhone app closing on a queue from another device that lists an entry twice

**Goal:** no message from the server or another device ends the app, and the chosen copy of a repeated track plays. A bad
message is logged, the player stays as it was, and the app asks for the state once.

## In the app now

I ran main's app in the simulator, signed in to the `coral` server (real music). A small script was the second device,
"saturn". It reported a queue, handed it to the iPhone and sent commands through the server.

| What saturn did | What the iPhone did |
| --- | --- |
| Gave the iPhone a shuffled queue whose order before shuffle has an id twice, then turned shuffle off | **The app closed**: `Fatal error: Duplicate values for key: '648C57F4-…'` |
| `PlayTracks` with Buggin' Out, Rap Promoter, Buggin' Out, Butter, start at the third | **The first copy played** (place 0, should be 2) |
| Gave it a queue where entries 2 and 4 have the same entry id | Butter (entry 4) reported entry 2's id, so other devices show entry 2 as playing |
| `Seek` with no position | It jumped to the start of the track |
| An empty `PlayTracks`, start 99 and -5, an unknown track, `JumpTo`, `Remove`, `Move`, `SetRepeat` and others with no fields | Nothing wrong: ignored, or it started at the first track |

The server checks none of this: it sends queues and orders on as it gets them.

From reading the code:

- **Offline, the same wrong copy:** `Player.play(tracks:at:)` leaves out what isn't downloaded, then finds the start
  track by its id.
- **A second way to close the app:** a position near `Int.max` makes `Int(seconds * 1000)` overflow. Today's server
  can't send it (its positions are 32 bit). A very large volume from a device does the same in Play on's volume row, and
  the server does send that on.
- **A message that can't be read:** some leave no log line at all, and the state is never asked for again. The log line
  for the others doesn't say which field is wrong.
- `queue[i]` and `queue[(i + 1)...]` in the player trust the index. I found no message that makes it wrong today.
- The other `uniqueKeysWithValues`, `!` and `first!` in the app don't read hub messages or the queue.

## What changes

### 1. The right copy plays

- `HubCommand.start`: where to start in the tracks the server found, counted by place. Tracks the server doesn't have are
  skipped in the count. A missing chosen track or an index out of range starts at the first track, as today. It is the
  rule the web app got in #530 (`startIndex.ts`).
- `Player.play(tracks:at:)` counts the same way offline.

### 2. An entry id twice

- `RemoteControl.mirrored()` is the one place where another device's queue becomes the player's. There, the second entry
  with an id gets its own id, made from the first one. The same queue always gives the same ids, so the list doesn't
  redraw. The order before shuffle goes through the same step, so the copies match, and so does a track that plays
  outside the queue.
- Next, Move, Remove and the lists then find the right entry. When the iPhone takes over, it reports the repaired queue.
- `unshuffle()` keeps the first place of an id and no longer uses `uniqueKeysWithValues`.
- An entry whose id can't be read is left out, as an entry without a track is today.

While the faulty device still plays, a tap on the second copy sends an id that device doesn't know, so nothing happens.

### 3. A bad message

- Bad means: it can't be read, a needed field is missing, or its kind is unknown. A command must have the field its kind
  needs (`Seek` a position, `JumpTo` an entry). An empty list is a good message and does nothing.
- `RemoteControl` reads the whole message before it changes anything, so the player stays as it was.
- It logs the message's name, the field that is wrong, and the first 500 characters of the message (`Log.hub`).
- It calls `Register` once, which returns the devices, state and queue. It doesn't ask again for the same kind of message
  until one of that kind can be read or the app connects again. So a server that keeps sending bad messages gets one
  request and no loop. A bad answer to `Register` is only logged.
- This second `Register` keeps the state's revision, so an older answer can't replace a newer state.
- The message names become an enum (`HubMessage`), so the compiler and the test know all of them.

### 4. Indexes and numbers in the player

- `load`, the end-of-file and next-track events from mpv, and `isLastTrack` check the index against the queue.
- Positions are kept from 0 to the largest 32 bit number, going in and out, in one helper.
- The other device's volume is kept from 0 to 1.

No new looks or texts. No server, web or desktop change (desktop is #522). No locks.

## Files

In `src/clients/Coral.iOS`:

- `Coral/App/PlaybackHub.swift`: `HubMessage`, a log line for text it can't read, `CaseIterable` on the command kinds
- `Coral/App/HubMapping.swift`: `HubCommand.start`, the fields each command needs, the ids and the position helper
- `Coral/App/RemoteControl.swift`: reading a message, and asking once
- `Coral/App/RemoteControl+Playing.swift`, `RemoteControl+State.swift`: use them
- `Coral/Player/Player.swift`, `Player+Engine.swift`: the offline start, `unshuffle`, index checks
- `CoralTests/HubMessageTests.swift` (new), with the offline start in a class of its own

## How I will test it

**First, on main's code:** a test for the order with an id twice, and one for `PlayTracks` with a track twice. I run them
before the fix and keep the output: the first ends the test app, the second plays the wrong copy.

**`HubMessageTests`** sends the text of real hub messages through the same path as the socket, to a hub that records its
calls. It goes through every `HubMessage` and every `HubCommandKind` (`CaseIterable`), so a new one without a test case
fails. Each is sent in each of these cases that fits it, while the iPhone plays and while another device plays:

- the same track twice, the same entry id twice (in the queue, in the order before shuffle, and as the track outside the
  queue)
- a track the server doesn't have (one, and all of them)
- an empty queue, an empty list
- an index or position out of range: below 0, past the end, the largest number
- each field missing, a `null`, an unknown kind, no arguments, text that isn't JSON

After each: the app runs, and every entry in the queue has its own id. After a bad one also: the queue, track, position
and modes are as before, and `Register` was called once, also after five bad messages in a row. A good message then works.
For the repeated ones: the right copy plays, and Next, shuffle off, Move and Remove act on it.

**In the app:** the same script against the fixed app: the four rows above that went wrong, plus Play on there and back.
I look at Up next with a track twice.

Then all of `CoralTests`, `scripts/lint.sh`, and the queue and playback UI tests.

## Open questions

None that stop the work. I assumed two things:

1. **A `Seek` with no position is a bad message.** It is logged and the track plays on.
2. **The chosen track is missing on the server:** the first track plays, as today and as on the web and desktop.
