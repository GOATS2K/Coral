# 460: A mix in your library now shows its tracklist

## In the app now

Used on the branch's API with the test library (`.kiruna/scratch-api.sh`), which has six real mixes of 60 to 79 minutes.

- A mix is one row on its album and one search result. Nothing says it is a mix or what is in it.
- While it plays, the player bar shows only the mix's name. Next leaves the hour-long mix for the next queue entry.
- Up next lists other tracks. More like this says "Similar tracks appear here after Coral analyses this track.", which never
  happens: tracks over 15 minutes are not analysed.

What the engine of #459 gives (`identify-mix`, 585 tracks, 4 threads, both runs at the same time):

| Mix | Time | Named | Unknown parts |
|---|---|---|---|
| 1 h 00 | 54 s | 34 | 33: 28 under 30 s, then 40, 40, 40, 55 and 115 s |
| 1 h 13 | 62 s | 19 | 19: 18 under 30 s, then 235 s |

- Shown as it is, almost every second row would be "ID - ID". 46 of the 52 unknown parts are under 30 s: one or two 20 s
  windows that hold the end of one tune and the start of the next.
- Three of the other parts (40, 40 and 55 s) shrink to a transition when the named tunes are extended. One of 40 s stays unknown.
- In the 115 s part the next tune is already first in 7 steps: it was named late. Extending the named part fixes its start.
- In the 235 s part one title is first or close to it in 14 steps (best 0.988) and is no neighbour. That is a real "Maybe".

## Goal

- A long track can get a tracklist: its tunes, their times, and "ID - ID" for what nobody knows.
- The player shows the tune of the moment, and Next and Previous go from tune to tune.
- The user can change everything. Coral never overwrites what the user set.
- In Coral.Web and Coral.Desktop. The iPhone app gets its own task.

## The design

Taken over from `design/mix-tracklist` (cherry-picked; one conflict in `Slider.tsx`, main's `live` volume is kept). The
later messages of the user win over the prompt: no alternatives, no time next to the tune in the player, and only the first
match in the row, with "Maybe" in place of "A or B". The other matches are one click away.

Added on this branch for the points left open, with existing components only:

| Where | Built from |
|---|---|
| Album page: the offer for long tracks | the "Can’t reach the server" card, with the waveform glyph and a × |
| Mix page while Coral works, waits for another mix, or still learns the library | the spinner and line of a loading page |
| Mix page when the file can't be read | the page error with Try again |
| Mix page when Coral looks again, or that fails, and the list has lines | the same line or error above the rows, which stay |
| Mix page when nothing was found | one "ID - ID" row and the empty line |
| "Maybe · 3 matches", and the list to choose from | the "Maybe" pill as a button, and the Change track dialog with the matches above the search |
| ··· on the mix page and "Make a tracklist" in track menus | the track menu |
| Below 768 px: mini player and Now playing show the tune | the same two lines as the player bar |

These parts do nothing yet. Rendering shows them only when their atoms are filled.

### Copy

All lines are new. The first table is what people see, the second what screen readers say, the third what the server answers
and logs.

| Place | — → after |
|---|---|
| Offer | — → "This looks like a mix." "Coral can find the tracks in it." |
| Offer, more tracks | — → "2 tracks look like mixes." "Coral can find the tracks in them." |
| Offer buttons | — → "Make a tracklist" / "Make tracklists", × is "Hide this" |
| Track menu | — → "Make a tracklist", "Go to tracklist" |
| Mix page details | — → "Mix · 59:47 · 9 of 38 tracks known · 2 maybe" |
| Mix page buttons | — → "Import", "Export", "More options" |
| Working | — → "Finding the tracks in this mix. This can take a few minutes." |
| Learning | — → "Coral is still learning your library: 12,400 of 28,000 tracks." (the user's words), and once the speed is known "About 2 h 45 min left." |
| Waiting | — → "Waiting for another mix to finish." |
| The fingerprint store is closed | — → "Coral can’t look for tracks right now. Check the server log." |
| ffmpeg can't read the file | — → "Coral can’t read this file." "Try again" |
| A fault of Coral's own | — → "Couldn’t look for the tracks. Try again." "Try again" |
| Nothing found | — → "Coral found no tracks from your library. Import a tracklist, or name the tracks yourself." |
| Mix menu | — → "Find tracks again", "Remove tracklist" |
| Tune menu | — → "Play the mix from here", "Play this track", "Go to album", "This is right", "Change track", "Name this track", or "Choose track" with "3 matches" when there are several, "Change to ID - ID", "Add a track after this", "Remove" |
| Row | — → "Maybe", with several matches "Maybe · 3 matches", in the side panel "Maybe · 3"; "w/", "ID - ID", "in 03:10" |
| Player and the label on the seek bar | — → "Maybe" when Coral isn't sure of the tune |
| Side panel | — → "Tracklist", "Close the tracklist" |
| Name dialog | — → title "Change track" or "Name this track", field "Artist - Title", "At 14:18. Choose it from your library, or write its name." "Use this name" |
| Name dialog, several matches | — → title "Choose track", "At 17:52. Choose a match, search your library, or write its name.", "3 matches" |
| Import dialog | — → "Import a tracklist", "Paste it here, for example from a YouTube comment. It replaces this tracklist.", "Import", "26 tracks, 24 in your library. Without a time: 1", "1 track, 1 in your library", "Reading…" until the text is read, and with no time at all "Without a time: 3" |
| Import field, example | — → "00:00 Artist - Title", "01:28 ID - ID", "04:15 Artist - Title" |
| Export dialog | — → "Export the tracklist", "Copy", "Copied", "Save as .txt" |
| Toasts, with Undo | — → "Saved", "Added", "Removed", "Imported", "Moved to 04:15", "Changed to ID - ID", "Tracklist removed", "Hidden" |
| "Make tracklists" for more than one, toast | — → "Finding the tracks in 2 mixes" |
| Someone else changed it first, toast; for an import, in the dialog | — → "The tracklist changed. Try again." |
| Undo, when the list changed since, toast | — → "Couldn’t undo. The tracklist changed." |
| Saving failed, toast | — → "Couldn’t save the tracklist. Try again." |

| Screen readers | — → after |
|---|---|
| A tune's time | — → "Start time 04:15", and "Start time" for its field |
| A tune's menu | — → "Options for this tune" |
| The "Maybe" pill with several matches | — → "Maybe. 3 matches. Choose track" |
| The check in the list | — → "Chosen" |
| Name field, import field, export field | — → "Track", "Tracklist", "Tracklist as text" |

| Server | — → after |
|---|---|
| 404, unknown track | — → "Track not found." |
| 404, no tracklist | — → "This track has no tracklist." |
| 400, 15 minutes or less | — → "Only tracks over 15 minutes can have a tracklist." |
| 400, a time outside the mix | — → "A start time is outside the mix." |
| 409, an old revision | — → "The tracklist changed. Try again." |
| Log, the library is not learned yet | — → "Finding the tracks in {Title} waits for the library. {Done} of {Total} tracks are ready." |
| Log, start | — → "Finding the tracks in {Title}" |
| Log, done | — → "Found {Known} of {Total} tracks in {Title} in {Seconds} s. {Maybe} are a maybe." |
| Log, file missing or unreadable (warning) | — → "Couldn't find the tracks in {Path}: {Error}" |
| Log, a fault of Coral's own (error, with the reason) | — → "Couldn't look for the tracks in {Title}" |
| Log, after a restart | — → "{Count} mixes still wait for their tracklist" |
| Log, the list changed while saving | — → "The tracklist of {Title} changed. Saving again." |

## What changes

### 1. Server: from the engine's result to a tracklist

`Coral.Services/Mixes/TracklistBuilder.cs`, a pure function from `MixResult` to lines. (`MixTracklist` is the database entity.)

**Same recording** means both of these:

- The same artist and the same title key.
- A score within 0.005 of the first, or the same position moving on with the mix.

The title key here is a new one, `RecordingKey`: lower case, and only "(Mixed)" or "[Mixed]" is left out. Every other bracket
stays, so a remix, VIP or version is its own tune and is never replaced by the original. `MixNamer.TitleKey` drops all brackets.
The engine keeps it for its own rules.

In this order:

1. **Extend** a named part over the unknown steps beside it while its title stays in the group (within 0.005 of the first).
2. **The original:** a "(Mixed)" track gives way to one without it only when both are the same recording. Else the first
   candidate stays. Only one title is shown.
3. **One line** for two parts in a row only when they are the same recording and the position in the tune moves on with the mix
   (the engine's `MovesOn`: 4 s of tolerance). A tune that starts again stays two lines.
4. **Maybe:** in an unknown part, a title within 0.005 of the first in at least 3 steps with a best score of 0.96. A title
   that is already its neighbour is left out, by `TitleKey` as in the measurement. The line covers its steps that are close
   together (at most 2 others between them), and they must cover 30 s, as an "ID - ID" line. It must also have at most 3 matches
   (below): with more, the line is "ID - ID", at the same times and with the same matches. The three numbers stand together as
   constants, with where they were measured.
5. **Everything else unknown is "ID - ID"** from 30 s, with its times. A gap of under 30 s gets no line of its own: the tune
   before it simply runs on. At the very start there is no tune before, so the first tune starts at 00:00.

**Matches:** each line also gets the tracks it can be, for the list to choose from.

- A match is a title within 0.005 of the first in at least 1 step of the part, with a best score of 0.96. A neighbour's title
  is left out. Tracks of the same recording count once, as the original.
- The shown track is first, then the ones with the most steps, then the best score. At most 10.
- The number of matches decides if a "Maybe" shows. QA measured six mixes with a known tracklist, with many tunes the library
  doesn't have: all 11 right ones had 1 or 2 matches, 25 of the 28 wrong ones 6 to 10. So 3 is the most.
- An "ID - ID" that has matches says nothing in its row. "Choose track" in its menu shows them.

3 steps is the user's rule: it finds all 8 missing tunes and 3 wrong ones, and those 3 say "Maybe". The engine's own naming
rules don't change. Coral never makes a "w/" line: it comes from an import.

### 2. Server: storage

Three SQLite tables and one migration:

- `MixTracklist`: `TrackId` (unique, set to null when the track goes), `FileSizeInBytes`, `DurationInSeconds`, `FileName`,
  `State` (NotAMix, Learning, Waiting, Searching, Ready, Failed, SearchFailed, Removed), `Edited`, `Revision` (concurrency
  token). NotAMix is a hidden offer, with no lines. Removed is a tracklist the user removed: its lines stay. #510 ("not a mix"
  for a track) uses NotAMix.
- `MixTune`: `StartSeconds`, `Order`, `TrackId` (set to null when that track goes), `Artist`, `Title`, `Maybe`, `Over`,
  `ByUser`. Artist and title are also kept for a library tune, so the line keeps its name when the file goes.
- `MixTuneMatch`: the line, `Position` and `TrackId` (deleted with the track, so a match that is gone is left out).

The end of a tune is the next start. The API gives both. An index on `MixTune.TrackId` answers in which mixes a tune plays.

**The tracklist stays with the file.** Today a moved file becomes a new track and the old one is deleted. So a tracklist is
never deleted with its track. At the end of each scan, in this order:

1. A tracklist that has its track copies the file's size, length and name again. A tag or cover edit keeps the track but
   changes the size, so the copy must follow it.
2. A tracklist without a track looks for a track that has no tracklist: first by the same size and length, then by the same
   file name and length (tags edited and file moved between two scans). In each step a match counts only when it is the one
   match. Of several with the same size and length, the one with the same file name is taken. Else it waits for a later scan.

Coral shows it only when it has a track. × on the offer is kept the same way. When a tune's file moved, its line finds the
track again by the same artist and exact title, also after a scan.

**One tracklist per mix for everyone on the server**, as the library is shared. Every signed-in user can edit it.

**What the user set stays:**

- A change marks its line `ByUser` and the list `Edited`.
- A new line with no name (from an import, or "Add a track after this") stays free: Coral may name it later. "Change to
  ID - ID" on a named line is the user's choice and stays.
- A pick from the matches, and "This is right", are the user's choice: the line is `ByUser` and "Maybe" goes. Its matches stay
  stored, so the user can pick another one later.
- "Find tracks again" on a list nobody edited replaces it.
- On an edited list the `ByUser` lines stay. The stretches between them, where Coral named a line, are made anew: also "This
  is right" is an edit, and must not freeze the rest. A line of Coral's that the user removed can come back.
- A stretch of only "ID - ID" lines, for example from an import, keeps its lines and times, and Coral only names them. A
  line gets the found tune that fills at least half of it, never a neighbour's title, and "Maybe" stays "Maybe". A
  free line that gets no name gets the matches found for it. The matches of a `ByUser` line never change.
- "Remove tracklist" makes it Removed and keeps the lines, so Undo and a later "Make a tracklist" bring the user's work back.

**The user saves while a search runs.** Import and edits work in every state. The worker decides what to do when it saves,
never when it starts:

- It reads the list again in the save's transaction, with `Edited`, each line's `ByUser` and `Revision`, and applies the rules
  above to that. So a list imported during the search counts as edited and only its free lines get names.
- The save asks for the `Revision` it read. If the user saved in between, it reads and applies again.
- A save while the mix is Learning or Waiting ends the wait: the state becomes Ready. After Failed and SearchFailed too. An edited list is never searched by
  itself.
- A restart queues a stopped search again only when nobody edited the list. An edited one becomes Ready.
- A list removed during the search stays removed, and the result is dropped. "Remove tracklist" raises `Revision`, so a search that
  read the list before can't bring it back.
- `State` changes don't raise `Revision`, so a search never makes the user's save fail with 409 by starting. When its result
  changed the lines, `Revision` goes up.
- Undo sends the revision its own save gave. When anything changed the list since, it changes nothing and says so.

**State and lines are separate.** Learning, Waiting, Searching, Failed and SearchFailed never touch the lines. The page, the side panel and the player
show the lines whenever there are some. The working line or the error with Try again stands above them on the page. Only a
list with no lines shows the state alone.

### 3. Server: finding the tunes

`MixWorker` (hosted service) does one mix at a time. No locks. The queue is the state in the database, oldest first; a channel
only wakes the worker. It loads the fingerprints
once for mixes that wait together, and lets them go after. At the start it queues what was Waiting or Searching, by the rules above. A mix uses
half the cores, at the below-normal priority the search already has.

It reads all fingerprints without sorting them in DuckDB, whose 1 GB of memory is too small for that from about 6,000 tracks on.
C# sorts them. Failed means ffmpeg couldn't read the file. Any other fault is SearchFailed, and its reason is in the log.

**Learning:** without all fingerprints the search waits.

- All means every track from 1 to 15 minutes, the ones sound analysis takes. A track is done when it has a fingerprint of the
  current version, or when `FingerprintWorker` tried and gave up (the file is missing or can't be read). So a broken file never
  holds the search.
- `EmbeddingWorker` makes them during sound analysis, as today. While a mix is Learning, `FingerprintWorker` starts at once and
  takes **every** track of that length without one. Today it takes only tracks with an embedding, once an hour. It still
  waits while sound analysis works.
- **Speed:** one track at a time was the limit: 1.7 tracks a second, while the disk gave 27 and 8 at once made 7.5 (20 threads, a
  busy PC). So while a mix waits it makes as many at once as sound analysis does ("Songs at once", half the threads by
  default), and one at a time while somebody plays music. One reader takes the files from the disk one after another. The
  hourly work stays at one, and ends when a mix waits, so the fast work takes over.
- The time left is worked out as for sound analysis, from the last 10 minutes. It shows after 2 minutes.
- **Computers without sound analysis** (`SoundAnalysisSupport.Unavailable`, for example an Intel Mac): there `EmbeddingWorker`
  drops every track and records nothing. A fingerprint needs only ffmpeg and no ONNX Runtime, so `FingerprintWorker` makes
  them all and the search works there too. The same goes for tracks whose analysis failed.
- When the last one is done, the waiting mixes are queued by themselves. `MixWorker` checks after each finished track, at most
  every 5 s, and at the start.
- "Find tracks again" on an edited list waits too, and then runs: the user asked for it after the edit. A later edit ends the
  wait.
- When the fingerprint store can't open (`EmbeddingService.Unavailable`), no search can run. The mix's page says "Coral can’t
  look for tracks right now. Check the server log.", and the search waits for a start of the server where it opens.

**Which tracks:** "Make a tracklist" is in the menu of tracks over 15 minutes, the limit of sound analysis. The offer shows
from 30 minutes, and not for genres of speech (`SpokenWord.cs`): audiobook, podcast, radio play, comedy, lecture and the like, in
English, German, French, Spanish and Swedish. Coral starts nothing by itself, so an
audiobook or a live album never gets a tracklist unless the user asks. × hides the offer for that track for good.

### 4. API

`MixesController`; DTOs in Coral.Dto; errors are `ApiError`.

| Call | Does |
|---|---|
| `GET /api/mixes` | the mixes with their state, and the suggested track ids. Small, loaded once, like the excluded tracks |
| `GET /api/mixes/{trackId}` | the mix with state, revision and tunes (start, end, track or name, maybe, over, and the matches as tracks, in order); while Learning also how many tracks are done, the total and the seconds left |
| `POST /api/mixes` | makes tracklists for these track ids |
| `POST /api/mixes/{trackId}/find` | finds the tracks again, also after Failed and SearchFailed |
| `PUT /api/mixes/{trackId}/tunes` | saves the whole list with its revision; 409 when it changed since |
| `POST /api/mixes/{trackId}/import` | reads pasted text and matches it with the library; saves nothing |
| `GET /api/mixes/{trackId}/text` | the text for Export |
| `DELETE /api/mixes/{trackId}` | removes the tracklist, or hides the offer |
| `POST /api/mixes/{trackId}/offer` | Undo for a hidden offer |
| `GET /api/tracks/{trackId}/mixes` | in which mixes this tune plays, and when |

- Undo sends the lines as they were, with their `ByUser` and the list's `Edited`, and the server takes both from it. For any other
  save the server compares the lines to set `ByUser`.
- A match id that is gone drops that match. A tune whose track is gone keeps its stored name. Neither fails the save.
- One write call covers every edit, the import and Undo. Each line sends its match ids back, so Undo brings them back too.
- The parser and the text format move from `Tracklist.tsx` to C# (`TracklistText.cs`), so both apps share one.
- **Import** leaves out a number at the start of a line and "(?)" at its end. "(?)" makes the line a "Maybe". A last "[Label]"
  is left out when the library has no track with it in its title; "[VIP]", "[Someone Remix]" and other versions stay. A number
  with no sign after it goes only when the numbers count the lines, as artists can start with one.
- All lines are found with two queries: every title in the library once, compared in C#, then the artists of the tracks that match.
  One search over the table for each line took 200 ms, twice for a line with a label.
- **Export** writes a "Maybe" as "Artist - Title (?)".
- `/hubs/library` gets `MixChanged(trackId)`: the page fills in when the search is done or another device edits.
  While Learning the page asks again every 5 s for the numbers.
- `GET /api/tracks/{trackId}/mixes` has no screen in the design, so no app shows it yet.
- `VERSION` is 2.3.0 and the last tag is 2.1.0-beta.2, so the new API needs no higher version.

### 5. Coral.Web

- The fake atoms read the server through React Query. The route becomes `/mixes/:id`.
- The side panel shows Up next as usual until the mix has lines.
- Next past the last tune, and Previous on the first one, work as for any track.
- The player gets the tracklist once when a mix starts and works from it. `MixChanged` refreshes it.
- Next and Previous step through tunes in `engine.ts`. With Play on, the controlling app seeks, so it works with every
  player. A web or desktop player that gets Next from an iPhone steps too. The media keys in remote mode go through the
  engine as well (`mediaSession.ts` sends the command directly today). A player that gets Seek right after PlayTracks, before
  the file is there, starts the track at that time (web and Desktop).
- **A time the server hasn't made yet** (`engine.ts`, for every track, also when the bar is dragged): a stream grows while the
  server makes it, and the browser goes to its end when asked for more. So a start or a seek past that end waits until the
  playlist has the time, then starts exactly there. Until then the player shows that it loads, and the position and the marks
  stay at the chosen time.
- **Converted streams begin there.** Copying (MP3, M4A, FLAC at Original) reaches 20:00 in 1 to 3 s and 1:00:00 in 4 to 14 s.
  Converting to 128 kbps took 65 s and over 200 s. So `GET /api/stream/tracks/{trackId}` takes `start`: FFmpeg jumps there, and
  the answer's `start` says where the stream begins. The web asks for it from 1:00 on. A seek before its start, or past what
  is made, asks for another one. When the whole track is converted already, the server answers with that.
- Gapless playback (lossless at Original) waits and never uses `start`: its tracks are joined by the audio's own times.
- **A jump back in a long lossless mix plays on** (`gapless.ts`; main has the fault too). Only audio that joins on to the
  playhead without a gap counts as loaded ahead. The budgets stay the same. When audio further on takes the room, it goes
  first, never the part around the playhead.
- "Play the mix from here" starts the mix at that time, and counts as a play of the mix. Today's design code starts it at 0 and then jumps.
- The cover and the name in the player bar show the tune. The cover opens the tune's album, the title the mix's page.
  A "Maybe" has its pill before the artist, here, in the mini player and on Now playing.
- An import that meets a 409 keeps its text: the dialog stays open with the pasted text and says "The tracklist changed. Try
  again." The app loads the new revision, so Import works again. The same on Desktop.
- With more than one match, the pill and "Choose track" open the list: the matches first, and the library's results once the user
  types. "Use this name" takes the typed name. The same list opens for a tune that has a name, with a check at the one shown.
  With one match or none, "Change track" opens the search as before.
- An edit shows at once and goes back when saving fails. Esc closes the panel, as Up next does.

### 6. Coral.Desktop

The same in Avalonia: `MixView`, `MixPanel` in the place of Up next, the tune in `PlayerBar` and the mini player, gaps and the
hover label in `Controls/Bar.cs`, and stepping in `Player.Next` and `Player.Previous`. The keys, media session, taskbar
buttons and Play on already call those two. `LibraryHub` gets `MixChanged`. It gets the same list of matches. It follows the web design with the desktop's own
menus and dialogs. Desktop screenshots come with the build. Its rows have no ···, as every
row on the desktop: right-click opens the menu.

### 7. Docs

The mix page, the panel, the player and the offer go into `docs/design/web/README.md`.

## Files

New: `Coral.Database.Models/MixTracklist.cs`, `MixTune.cs`, `MixTuneMatch.cs`, a migration; `Coral.Services/Mixes/TracklistBuilder.cs`,
`TracklistText.cs`, `MixService.cs`, `MixSearches.cs`, `MixFiles.cs`, `MixTracks.cs`,
`MixQueue.cs`, `LibraryLearning.cs`, `SpokenWord.cs`; `Coral.Dto/Models/MixDtos.cs`;
`Coral.Api/Controllers/MixesController.cs`, `Workers/MixWorker.cs`, `MixEvents.cs`; web `lib/mixes.ts`; Desktop `Views/TuneRows.axaml`, `TracklistDialogs.axaml`, `Views/MixView.axaml`, `MixPanel.axaml`,
`ViewModels/Mixes.cs`; `e2e/mixes.spec.ts`.

Changed: `CoralDbContext.cs`, `EmbeddingService.cs`, `MixNamer.cs`, `ScanWorker.cs`, `FingerprintWorker.cs`, `LibraryHub.cs`, `CoralServer.cs`, `ServiceCollectionExtensions.cs`,
`openapi.json`, `schema.d.ts`, `Models.g.cs`; web `App.tsx`, `engine.ts`, `mediaSession.ts`, `libraryHub.ts`, `queries.ts`,
`menus.tsx`, `tracklist.ts`, `Tracklist.tsx`, `mock-api.ts`; Desktop `Player.cs`, `Bar.cs`, `PlayerBar.axaml`,
`MainWindow.axaml`, `Menus.cs`, `CoralApi.cs`, `LibraryHub.cs`.

Built in this order, each its own commits: server, web, desktop.

## How it is tested

- **Tracklist rules** (Coral.Services.Tests): every rule in part 1 with made-up scores, next to `MixNamerTests`. One test per
  number: 2 and 3 steps, 0.959 and 0.96, 29 and 30 s, 3 and 4 matches.
- **A big library:** 30,000 fingerprints of real size are read within DuckDB's memory limit.
- **Matches:** which titles a part gets, their order and the limit of 10, neighbours left out, the same recording once, 0.959 and
  0.96; a match whose track is gone is left out; a pick keeps them, and "Find tracks again" doesn't change them.
- **Same recording:** the same artist and title at a close score is one; another artist is not; a remix, a VIP and a version
  beside the original each stay their own tune; "(Mixed)" gives way to the original, and stays when only a remix or another
  artist's track is there; two parts whose position moves on are one line, and a tune that starts again is two.
- **Learning** (Coral.Api.Tests): the search waits and gives both numbers; it starts by itself at the last fingerprint; a track
  that can't be read doesn't hold it; a list edited while it waits is not searched; after a restart it still waits. With sound analysis
  unavailable and no embeddings, every track gets a fingerprint and the search starts. With the store closed, the reason shows.
- **A moved mix:** move the file, scan: the tracklist and the user's edits are there. The same with a rename, with the drive away
  for one scan, and with two files of the same size. Edit the tags in place, scan, then move and scan: it is
  still there. The same with the edit and the move before one scan.
- **What the user set:** find again on an edited list changes only free "ID - ID" lines; removed lines stay away; a removed
  tracklist comes back whole; an old revision gets 409; a deleted track leaves its name.
- **A save during a search:** import while Searching, then the result comes: every imported name and time is still there and
  only free "ID - ID" lines got names. The same with a save between the worker's read and its save,
  and with "Remove tracklist" during the search. After a restart in between, the imported list is Ready and not
  searched.
- **Text:** times in brackets, past the hour, numbered lines, "w/", "ID - ID", lines without a time, labels, numbers and "(?)"; export then import gives
  the same list.
- **Worker** (Coral.Api.Tests): one at a time, goes on after a restart, a file that can't be read gives Failed, any other fault SearchFailed; fingerprints a few at once, and one at a time while somebody plays.
- **Web e2e**, phone and desktop: the Learning line and its numbers, an import that meets a 409 keeps its text and then works, the list of matches from the pill (pick, Undo, replace a pick), the rows stay while Coral looks again and when that fails, offer to finished page, edit and Undo, "This is right", import, the tune changes while
  playing and after a jump, Next and Previous at the edges, the last tune moves the queue on.
- **A jump back, by the sound** (`gapless.spec.ts`): FLAC, far forward, then back to a segment's edge, into the middle of
  one, twice, and with the browser's buffer full. Every sample from there to the end is compared.
- **Desktop:** `Player` stepping, view tests, and the API client against the built-in server.
- **Real mixes:** the six of the test library through the whole server, 45 to 50 s each with half of 8 cores. They give 21, 20,
  34, 23, 34 and 39 lines: one "ID - ID" and 11 "Maybe" in all. The first estimate for the 1 h mix had one "ID - ID" of 40 s;
  with every score that part goes to its neighbours. Matches: 1 for most lines, 2 to 10 for 17 of them. Their real names stay
  out of the repo and the pull request.

## Assumptions and open questions

1. Every signed-in user can make and edit a tracklist, and all users see the same one (the user agreed to 1 to 4).
2. The offer shows on the album page only. A mix found by search gets its tracklist from the menu.
3. New music does not start a new search of a finished list by itself. "Find tracks again" does it.
4. The mix page keeps "59:47" from the approved design, where the rules write total lengths as "59 min".
5. `.cue` files, "w/" found by Coral, and a screen for "in which mixes does this play" are not in this task.
