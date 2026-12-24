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

- Shown as it is, almost every second row would be "ID - ID". Those short parts are transitions.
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
candidate with "Maybe" in place of "A or B".

Added on this branch for the points left open, with existing components only:

| Where | Built from |
|---|---|
| Album page: the offer for long tracks | the "Can’t reach the server" card, with the waveform glyph and a × |
| Mix page while Coral works, or waits for another mix | the spinner and line of a loading page |
| Mix page when the file can't be read | the page error with Try again |
| Mix page when nothing was found | one "ID - ID" row and the empty line |
| ··· on the mix page and "Make a tracklist" in track menus | the track menu |
| Below 768 px: mini player and Now playing show the tune | the same two lines as the player bar |

These parts do nothing yet. Rendering shows them only when their atoms are filled.

### Copy

All lines are new.

| Place | — → after |
|---|---|
| Offer | — → "This looks like a mix." "Coral can find the tracks in it." |
| Offer, more tracks | — → "2 tracks look like mixes." "Coral can find the tracks in them." |
| Offer buttons | — → "Make a tracklist" / "Make tracklists", × is "Hide this" |
| Track menu | — → "Make a tracklist", "Go to tracklist" |
| Mix page details | — → "Mix · 59:47 · 15 of 17 tracks known" |
| Mix page buttons | — → "Import", "Export", "More options" |
| Working | — → "Finding the tracks in this mix. This can take a few minutes." |
| Waiting | — → "Waiting for another mix to finish." |
| Failed | — → "Coral can’t read this file." "Try again" |
| Nothing found | — → "Coral found no tracks from your library. Import a tracklist, or name the tracks yourself." |
| Mix menu | — → "Find tracks again", "Remove tracklist" |
| Tune menu | — → "Play the mix from here", "Play this track", "Go to album", "This is right", "Change track", "Name this track", "Change to ID - ID", "Add a track after this", "Remove" |
| Row | — → "Maybe", "w/", "ID - ID", "in 03:10" |
| Side panel | — → "Tracklist", "Close the tracklist" |
| Name dialog | — → "At 14:18. Choose it from your library, or write its name." "Use this name" |
| Import dialog | — → "Import a tracklist", "Paste it here, for example from a YouTube comment. It replaces this tracklist.", "26 tracks, 24 in your library. Without a time: 1" |
| Export dialog | — → "Export the tracklist", "Copy", "Copied", "Save as .txt" |
| Toasts, with Undo | — → "Saved", "Added", "Removed", "Imported", "Moved to 04:15", "Changed to ID - ID", "Tracklist removed", "Hidden" |
| Someone else changed it first | — → "The tracklist changed. Try again." |

## What changes

### 1. Server: from the engine's result to a tracklist

`Coral.Services/Mixes/MixTracklist.cs`, a pure function from `MixResult` to lines. In this order:

1. **Extend** a named part over the unknown steps beside it while its title stays in the group (within 0.005 of the first).
2. **One line** for the same recording twice in a row: the same `TitleKey`, or the second track was in the first one's group
   at a position that moves on with the mix.
3. **The original:** among candidates with the first one's title, one without "(Mixed)" or "[Mixed]". Only the first
   candidate's title is shown.
4. **Maybe:** in an unknown part, a title within 0.005 of the first in at least 3 steps with a best score of 0.96. A title
   that is already its neighbour is left out. Both numbers stand together as constants, with where they were measured.
5. **Short unknown parts** (under 60 s) belong to the tune before. Longer ones are "ID - ID". An unknown part at the very
   start under 60 s goes to the first tune, so the list starts at 00:00.

3 steps is the user's rule: it finds all 8 missing tunes and 3 wrong ones, and those 3 say "Maybe". The engine's own naming
rules don't change. Coral never makes a "w/" line: it comes from an import.

### 2. Server: storage

Two SQLite tables and one migration:

- `MixTracklist`: `TrackId` (unique, deleted with the track), `State` (Hidden, Waiting, Searching, Ready, Failed), `Edited`,
  `Revision` (concurrency token).
- `MixTune`: `StartSeconds`, `Order`, `TrackId` (set to null when that track goes), `Artist`, `Title`, `Maybe`, `Over`,
  `ByUser`. Artist and title are also kept for a library tune, so the line keeps its name when the file goes.

The end of a tune is the next start. The API gives both. An index on `MixTune.TrackId` answers in which mixes a tune plays.

**One tracklist per mix for everyone on the server**, as the library is shared. Every signed-in user can edit it.

**What the user set stays:**

- A change marks its line `ByUser` and the list `Edited`.
- "Find tracks again" on a list nobody edited replaces it.
- On an edited list it only names "ID - ID" lines that are not `ByUser`. It never adds, moves or removes a line there.
- "Remove tracklist" hides it and keeps the lines, so Undo and a later "Make a tracklist" bring the user's work back.

### 3. Server: finding the tunes

`MixWorker` (hosted service) reads track ids from a channel and does one mix at a time. No locks. It loads the fingerprints
once for mixes that wait together, and lets them go after. At the start it queues what was Waiting or Searching. A mix uses
half the cores, at the below-normal priority the search already has.

**Which tracks:** "Make a tracklist" is in the menu of tracks over 15 minutes, the limit of sound analysis. The offer shows
from 30 minutes, and not for the genres Audiobook, Speech, Spoken Word or Comedy. Coral starts nothing by itself, so an
audiobook or a live album never gets a tracklist unless the user asks. × hides the offer for that track for good.

### 4. API

`MixesController`; DTOs in Coral.Dto; errors are `ApiError`.

| Call | Does |
|---|---|
| `GET /api/mixes` | the mixes with their state, and the suggested track ids. Small, loaded once, like the excluded tracks |
| `GET /api/mixes/{trackId}` | the mix with state, revision and tunes (start, end, track or name, maybe, over) |
| `POST /api/mixes` | makes tracklists for these track ids |
| `POST /api/mixes/{trackId}/find` | finds the tracks again, also after Failed |
| `PUT /api/mixes/{trackId}/tunes` | saves the whole list with its revision; 409 when it changed since |
| `POST /api/mixes/{trackId}/import` | reads pasted text and matches it with the library; saves nothing |
| `GET /api/mixes/{trackId}/text` | the text for Export |
| `DELETE /api/mixes/{trackId}` | hides the tracklist or the offer |
| `GET /api/tracks/{trackId}/mixes` | in which mixes this tune plays, and when |

- One write call covers every edit, the import and Undo. The server compares it with what it has to set `ByUser`.
- The parser and the text format move from `Tracklist.tsx` to C# (`TracklistText.cs`), so both apps share one.
- `/hubs/library` gets `MixChanged(trackId)`: the page fills in when the search is done or another device edits.
- `GET /api/tracks/{trackId}/mixes` has no screen in the design, so no app shows it yet.
- `VERSION` is 2.2.0 and the last tag is 2.1.0-beta.2, so the new API needs no higher version.

### 5. Coral.Web

- The fake atoms read the server through React Query. The route becomes `/mixes/:id`.
- The player gets the tracklist once when a mix starts and works from it. `MixChanged` refreshes it.
- Next and Previous step through tunes in `engine.ts`. With Play on, the controlling app seeks, so it works with every
  player. A web or desktop player that gets Next from an iPhone steps too. The media keys in remote mode go through the
  engine as well (`mediaSession.ts` sends the command directly today).
- "Play the mix from here" starts the mix at that time. Today's design code starts it at 0 and then jumps.
- The cover and the name in the player bar show the tune. The cover opens the tune's album, the title the mix's page.
- An edit shows at once and goes back when saving fails. Esc closes the panel, as Up next does.

### 6. Coral.Desktop

The same in Avalonia: `MixView`, `MixPanel` in the place of Up next, the tune in `PlayerBar` and the mini player, gaps and the
hover label in `Controls/Bar.cs`, and stepping in `Player.Next` and `Player.Previous`. The keys, media session, taskbar
buttons and Play on already call those two. `LibraryHub` gets `MixChanged`. It follows the web design with the desktop's own
menus and dialogs. Desktop screenshots come with the build.

### 7. Docs

The mix page, the panel, the player and the offer go into `docs/design/web/README.md`.

## Files

New: `Coral.Database.Models/MixTracklist.cs`, `MixTune.cs`, a migration; `Coral.Services/Mixes/MixTracklist.cs`,
`TracklistText.cs`, `MixService.cs`, `ChannelWrappers/MixChannel.cs`; `Coral.Dto/Models/MixDtos.cs`;
`Coral.Api/Controllers/MixesController.cs`, `Workers/MixWorker.cs`; Desktop `Views/MixView.axaml`, `MixPanel.axaml`,
`ViewModels/Mixes.cs`; `e2e/mixes.spec.ts`.

Changed: `CoralDbContext.cs`, `TracksController.cs`, `LibraryHub.cs`, `CoralServer.cs`, `ServiceCollectionExtensions.cs`,
`openapi.json`, `schema.d.ts`, `Models.g.cs`; web `App.tsx`, `engine.ts`, `mediaSession.ts`, `libraryHub.ts`, `queries.ts`,
`menus.tsx`, `tracklist.ts`, `Tracklist.tsx`, `mock-api.ts`; Desktop `Player.cs`, `Bar.cs`, `PlayerBar.axaml`,
`MainWindow.axaml`, `Menus.cs`, `CoralApi.cs`, `LibraryHub.cs`.

Built in this order, each its own commits: server, web, desktop.

## How it is tested

- **Tracklist rules** (Coral.Services.Tests): every rule in part 1 with made-up scores, next to `MixNamerTests`. One test per
  number: 2 and 3 steps, 0.959 and 0.96, 59 and 60 s.
- **What the user set:** find again on an edited list changes only free "ID - ID" lines; removed lines stay away; a removed
  tracklist comes back whole; an old revision gets 409; a deleted track leaves its name.
- **Text:** times in brackets, past the hour, numbered lines, "w/", "ID - ID", lines without a time; export then import gives
  the same list.
- **Worker** (Coral.Api.Tests): one at a time, goes on after a restart, a missing file gives Failed.
- **Web e2e**, phone and desktop: offer to finished page, edit and Undo, "This is right", import, the tune changes while
  playing and after a jump, Next and Previous at the edges, the last tune moves the queue on.
- **Desktop:** `Player` stepping, view tests, and the API client against the built-in server.
- **Real mixes:** both mixes above through the whole app. Expected: 34 lines with no "ID - ID", and 20 lines with one "Maybe".
  All six for time and memory. Their real names stay out of the repo and the pull request.

## Assumptions and open questions

1. Every signed-in user can make and edit a tracklist, and all users see the same one. The other choice is admins only, as for
   "Analyse again".
2. The offer shows on the album page only. A mix found by search gets its tracklist from the menu.
3. New music does not start a new search by itself. "Find tracks again" does it.
4. The mix page keeps "59:47" from the approved design, where the rules write total lengths as "59 min".
5. `.cue` files, "w/" found by Coral, and a screen for "in which mixes does this play" are not in this task.
