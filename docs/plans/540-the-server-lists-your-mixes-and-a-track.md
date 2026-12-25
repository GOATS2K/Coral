# 540: The server lists your mixes, and a track can be taken out of them

The server's part of Mixes on the iPhone's Library page (design branch `design/ios-library`). It replaces part 4 of
`510-the-server-lists-your-labels-genres-and.md`: #460 is in main, and its states do most of that part. No UI here.

## In the app now

I ran this branch's API on the test library (300 tracks, one of them over 15 minutes: 56 minutes, no genre).

- `GET /api/mixes` answers the ids of the tracks with a tracklist and of the ones Coral offers one for. It has no
  title, length or artwork. `GET /api/mixes/tracks` answers 400.
- To list the mixes, an app loads `GET /api/tracks`: 349 KB for 300 tracks, and the albums in it have no artwork.
- `DELETE /api/mixes/{id}` on the long track hides the offer (`NotAMix`). `POST …/offer` brings it back. This is one
  track at a time, and only for a track without a tracklist: with one, `DELETE` removes the tracklist.
- From the code: `POST …/offer` deletes the row. With tracklists under `NotAMix`, that would lose the lines.

## The rule

| The track's row in `MixTracklists` | In Mixes |
|---|---|
| `NotAMix` | No. A user said so |
| Any other state, `Removed` too | Yes. A user made a tracklist or said it is a mix |
| No row | When it is 30 minutes or longer and has no genre of speech |

One query in `MixService` (`InMixes`) has this rule. The list, its total and the offer use it. Coral offers a
tracklist for every track in Mixes that never had one.

## What changes

### 1. The list

`GET /api/mixes/tracks?offset=0&limit=200` (1 to 600) answers `{ total, tracks }`: `TrackDto` with its album's
artwork, longest first, ties by id. `total` is the number for the tile.

`GET /api/mixes` also gets `inMixes`, the ids of all tracks in Mixes. The track menu shows "Remove from Mixes" or
"Add to Mixes" from it. After the notice is gone, this is how a user puts a track back.

### 2. The mark

`PUT /api/mixes/tracks` with `{ trackIds, isMix }`, for every signed-in user, as #460's calls. It answers:

- `changed`: the tracks that were not that way before. Undo sends them back with the other `isMix`.
- `more`: after "no", the other tracks of the same albums that are still in Mixes. Their number is the 2 in "Remove 2
  more from this album", and the app sends them when the user taps it. Empty after "yes".

All or none, in one save:

- A track that is gone: 404, and nothing changes.
- "Yes" for a track of 15 minutes or less that is not in Mixes: 400, and nothing changes. A tracklist has the same limit.
- "No" for a track that is not in Mixes changes nothing for that track.

**No** sets `NotAMix`. The lines of a tracklist stay stored. The tracklist does not show while the track is out.
**Yes** sets `Ready` when the row has lines, so the tracklist is back as it was. Else it sets the new state `Marked`:
a user said this is a mix, and it has no tracklist yet.

### 3. What #460's code needs for this

- `Marked` counts as "no tracklist" wherever `NotAMix` and `Removed` do in `MixService`. Making a tracklist from it
  starts a search. The apps never get this state.
- `POST …/offer` (Undo of a hidden offer) does the same as "yes". It no longer deletes a row, so no lines can go.
- "No" raises `Revision` as `Removed` does. Otherwise a search that read the list before the "no" writes `Ready` over it.
- `MixFiles` needs no change: the row already follows its file through rescans, moves and new tags, so the mark does too.

### Left out of the 510 plan

- The columns `IsMix` and `IsMixBefore`, and the migration. States are stored as numbers, so `Marked` goes last in the
  enum and the database stays as it is.
- "Not set" as a third mark. Undo is a "yes".

## Files

- `src/lib/Coral.Database.Models/MixTracklist.cs`: `Marked`
- `src/lib/Coral.Dto/Models/MixDtos.cs`: the page, the mark and its answer, `inMixes`
- `src/lib/Coral.Services/Mixes/MixService.cs`: the rule, the list, the mark
- `src/server/Coral.Api/Controllers/MixesController.cs`: the two calls
- Made by the build and scripts: `openapi.json`, Coral.Web's `schema.d.ts`, Desktop's `Models.g.cs`

`VERSION` stays 2.1.0 (`docs/versioning.md`: only a planned release changes it). The API only gains things.

## Texts the user can see (errors)

- — → "Only tracks over 15 minutes can be in Mixes."

## Tests

In `MixServiceTests`, on its real SQLite database:

- The list: longest first, two pages, the total, artwork. 29:59 is out and 30:00 is in. Speech is out.
- Each state gives the row of the table above, and the offer agrees with it.
- "No" on an edited tracklist, then a rescan, then "yes": the same lines. The same with a moved file.
- "No" and "yes" without a tracklist stay after a rescan and after a move.
- "No" while a search saves its result: it stays "no", with the lines from before.
- Undo of a hidden offer on a track with stored lines keeps the lines.
- Several at once: `changed` leaves out the ones that were so already, `more` has only the same albums. One unknown or
  short track: nothing changes.
- `POST /api/mixes` on a `Marked` track starts a search.
- #460's test for hidden offers changes at one place: it adds the speech genre before Undo, because Undo is a "yes" now.

By hand, on `.kiruna/scratch-api.sh`: its library has one mix, so I make some tracks longer in the script's own copy
of the database. Then list, take out, undo, take out the album's others, scan, and list again. Also the size and time
of the list next to `GET /api/tracks`. Then all .NET tests, and Coral.Web's and Desktop's mix tests.

## Decided

1. A tracklist counts as "yes". So a 20 minute track or a podcast that a user made a tracklist for is in Mixes. It
   stays there when the tracklist is removed.
2. Hiding the offer in the web or desktop app also takes the track out of Mixes. #460 stores both as `NotAMix`.
3. Undo is exact but for two rare cases, which would need a column for the state before:
   - The user had removed the tracklist earlier. After Undo it shows again.
   - Coral had not found the first lines yet. After Undo a search that already runs still saves its lines. One that
     waited has to be asked for again: Coral offers it.

## Open questions

None.

## Size

About 70 lines of app code, without tests and generated files.
