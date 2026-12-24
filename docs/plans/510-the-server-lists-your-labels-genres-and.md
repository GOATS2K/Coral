# 510: Albums say their label, number and genres, and mixes get a list

The server's part of the Library page in the iPhone app (branch `design/ios-library`, 4f5b92d4). The scope changed
after the design: the phone keeps the whole album list and groups it by itself, so labels, genres and years show at
once and work offline. There is no overview call and there are no list calls for labels, genres or years. No UI here.

## In the app now

I ran this branch's API on the test library (31 albums, 596 tracks) and called it as the phone does.

- `GET /api/albums` answers name, artists, type, year, date and artwork. It has no label, number or genres.
- `/api/library`, `/api/labels`, `/api/genres` and `/api/years` answer 404.
- The test library has "Hip Hop" (104 tracks, 6 albums) and "Hip-Hop" (69 tracks, 4 albums) as two genres.
- 6 tracks are 30 minutes or longer. No call lists them. The design loads every track of the library to find them.
- To play a label, the design loads up to 30 albums, one call each.

## Measured on a library of real size

`/job/work/facets/make_db.py` fills the real schema with 28,752 tracks, 5,052 albums, 1,500 labels, 300 genres and
4,799 covers. The API ran on it as a Debug build. The data is made up. For the sizes, names are filled up to a usual
length (labels 16 letters, genres 11), and an album has 2.4 genres.

| `GET /api/albums/all` | Size | With gzip (fastest) |
|---|---|---|
| Now (measured) | 3.13 MB | 0.78 MB |
| + label and number (worked out) | 3.54 MB | 0.86 MB |
| + genres (worked out) | 4.41 MB | 1.08 MB |

- Time now: 2.2 s for the first call after a start, then 0.5 to 0.75 s once warm.
- Extra work: reading each album's genres takes about 90 ms, and counting the spellings about 7 ms. These are the SQL
  queries timed alone, in Python. The build measures the real call before and after.
- The answer grows by 41 %. Nothing is left out. **This one call gets gzip**, so it goes from 3.13 MB to about 1.1 MB
  for an app that asks for it. Compressing takes about 26 ms. Browsers and iOS ask by themselves. An app that doesn't
  ask gets plain JSON as today. The answer has no tokens in it.
- If it is still too large later, the first thing to cut is the three artwork addresses per album (they differ only in
  `size=`). That would break older apps, so it is not part of this task.

## What changes

### 1. Album answers

`SimpleAlbumDto` gets three fields:

- `label: { id, name } | null`
- `catalogNumber: string | null`. An empty string in the database is null. So is a label with an empty name.
- `genres: [{ id, name }]`, the genre most of the album's tracks have first; ties by name. `AlbumDto` has `genres`
  already. It moves to the base type and gets this order.

They are filled in all answers that fill the album's artwork: all, paged, recently added, one album, artist,
favourites, history, recommendations and search. `GET /api/tracks` streams 28,752 tracks, and its albums have no
artwork today. It leaves the new fields empty too: the album list has them.

`ArtworkMappingHelper.MapArtworksToAlbums` is called in almost all these places. It becomes
`AlbumMappingHelper.MapAlbums` and fills artwork, label, number and genres. Search builds its albums by hand and calls it too.

**Albums the apps have saved.** `genres` is never null, so the generated clients would require it, and an album saved
before the update has none. Desktop keeps albums in `prefs.json` (Recent searches). One that can't be read makes
`PreferencesStore.Load` answer empty preferences, and the next save then loses the server address, the library choice,
the download folder and the searches. So `genres` of `SimpleAlbumDto` is optional in the generated clients:

- Desktop: `("SimpleAlbumDto", "genres")` in `OPTIONAL` of `generate-models.py`. Answers of older servers then still read too.
- iOS: `SimpleAlbumDto.genres` in the `optional` list of `generate-client.sh`, for its saved album list. The app's
  task generates the client from it.

### 2. One name per genre and per label

`MergedNames` (new, no database) groups spellings by a key:

- **Genre**: lower case, letters, digits and combining marks only. "Hip Hop", "Hip-Hop" and "hip hop" are one.
  "Drum and Bass" and "Drum & Bass" stay two. Accents count.
- **Label**: lower case, signs out. Spaces and hyphens stay, so "Soul:r" and "Soul:R" are one, and "Med School" and
  "Med-School" stay two, as do "Hospital Records" and "Hospital Records Limited".
- A name of signs only is its own key in lower case.

**Name**: the spelling most tracks have; a tie goes to the first in ordinal order.
**Id**: the oldest spelling's id (`CreatedAt`, then id), so it stays when another spelling becomes the most used. It
changes only when no file has the oldest spelling any more, because the scan then deletes that row.
The play call takes the id of any spelling.

This is worked out when answering. Nothing is stored: files, tags, `Genres` and `RecordLabels` stay as they are, there
is no migration for it and #489's regroup needs no change. A track's own `genres` stay as tagged.

### 3. Play and Shuffle

`GET /api/tracks/group?labelId= | genreId= | year= | compilations=true` with `shuffle=false` and `limit=500` (1 to 500).
It answers a list of `SimpleTrackDto`, as `GET /api/tracks/shuffle` does.

- **In order**: newest release first, as the label page and the artist page do. Then album, disc and track
  (`SortIndex`). An album stays together when two came out on one day. Albums without a usable year come last.
- **Shuffle**: random tracks of the whole group, with #466's rule: no tracks over 20 minutes and none the user has hidden. When
  that leaves nothing (a label with only mixes), it takes all of them.
- **Genre**: the tracks that have the genre. One Hip Hop track on a compilation of 70 plays that one track.
- **Compilations**: albums of type Compilation. The design's `isCompilation` also counts an album with 4 main artists.
  The app's Compilations page should use the type alone, so the page and Play agree.
- None or two of the four: 400. A label or genre that is gone: 404. A year without music: an empty list.

### 4. Mixes (on #460)

`GET /api/mixes/tracks?offset=&limit=` answers `{ total, tracks }`: `TrackDto` with its album's artwork, longest first.
`total` is the count for the tile. (`GET /api/mixes` is #460's list of tracklists.)

**A track is a mix when** the user said yes; else, not when the user said no; else when it is 30 minutes or longer and has no
genre of speech. The last part is #460's rule for its offer (`SuggestFromSeconds`, `SpokenWord`). It moves to one query,
`MixRule`, that both the list and the offer use.

`PUT /api/mixes/marks` with `{ trackIds, isMix: true | false | null }` sets it for everyone on the server. It takes several tracks,
so a whole podcast album goes at once. Either all change or none.

- Only for tracks over 15 minutes, as tracklists are. A shorter one: 400.
- The answer is `{ otherTrackIds }`. After "no", these are the other tracks of the same albums that are still in Mixes. Their
  number is the count the app shows, and the ids are what it sends when the user takes them out too. Otherwise it is empty.
- `GET /api/mixes` also lists the marks (`marked: [{ trackId, isMix }]`), so an app knows what to offer in a track's menu.

**How it fits #460.** The mark is a new column, `MixTracklists.IsMix` (yes, no, null), in #460's one row per file.

- That row already follows its file through rescans, moves and new tags (`MixFiles`), so the mark does too.
- A new state `None` is for a row that has only a mark and no tracklist. No answer contains it. Going back to "not set" deletes such a row.
- **Hiding the offer is the same as "no".** `DELETE /api/mixes/{id}` on a track without a tracklist sets "no".
  There is no second state that can disagree.
- **Undo of a hidden offer** (`POST …/offer`) brings back what the mark was: "yes" or "not set". So a 20 minute track or
  a podcast that a user had marked "yes" is in Mixes again. `DELETE` keeps the old mark in a second column, `IsMixBefore`, and
  does not overwrite it when the track is "no" already. Only Undo reads it. `PUT /api/mixes/marks` clears it. Undo on
  a track that is not "no" changes nothing.
- `DELETE` on a track with a tracklist removes only the tracklist. The track stays in Mixes, and Coral does not offer
  again, as in #460.
- "No" on a track with a tracklist: the tracklist no longer shows, and its lines stay stored. Taking the "no" back shows it as it was.
- "Yes" on a track without a tracklist: Coral offers one, also from 15 minutes.
- Making a tracklist for a track marked "no" takes the "no" away.
- The migration turns hidden offers from #460 (Hidden, without lines) into "no".

#460 is not merged. Parts 1 to 3 do not need it and are built first. Then I merge #460's branch into this one for
part 4, as #475 did with #462. The pull request says at the top to merge #460 first.

### 5. Years like 2935

The server changes no year. The apps do this, and the task for the app gets it:

- An album's year is the first four digits of `releaseDate`, else `releaseYear`. 0 is no year.
- A year after next year counts as no year. The album is not in Years and not in "1965 to 2026", and is under "No year"
  on its label's page. It stays in Albums, its label and its genres.
- There is no lower limit: old recordings and classical music have early years.

The play call uses the same rule, so such albums come last in order.

## Files

- `src/lib/Coral.Dto`: `SimpleAlbumDto`, `AlbumDto`, new `LabelDto`, mix DTOs, `Mapping/DtoMapper.cs`
- `src/lib/Coral.Services`: new `MergedNames.cs`, new `TrackGroupService.cs` (Play and Shuffle),
  `Helpers/AlbumMappingHelper.cs` (was `ArtworkMappingHelper.cs`) and its callers, `SearchService.cs`
- `src/lib/Coral.Services/Mixes`: new `MixRule.cs`, `MixService.cs`, `MixSearches.cs`
- `src/lib/Coral.Database.Models/MixTracklist.cs`, `CoralDbContext.cs` and one migration (`IsMix`, `IsMixBefore`)
- `src/clients/Coral.Desktop/Api/generate-models.py` and `src/clients/Coral.iOS/scripts/generate-client.sh`: `genres` optional
- `src/server/Coral.Api`: `TracksController`, `MixesController`, `ServiceCollectionExtensions` and gzip for
  `/api/albums/all`
- Made by the build and scripts: `openapi.json`, Coral.Web's `schema.d.ts`, Desktop's `Models.g.cs`
- `VERSION`: one minor above main when this is merged (now 2.4.0, which #489 takes too)

Only additions, so older apps go on working. #489 changes the same `LibraryService` and gives Unknown Albums no year
and no label. They then have no label or year here either. Whichever merges second merges main and runs all tests.

## Texts the user can see (errors)

- — → "Choose one label, genre or year."
- — → "Label not found."
- — → "Genre not found."
- — → "Only tracks over 15 minutes can be mixes."

## Tests

- `MergedNames`: the examples above, Thai and Hindi names, names of signs only, the most used name, the same id after the most used spelling changes.
- Album answers: label, number, null for empty strings, and the order of genres, in every answer listed in part 1.
- Play: the order across dates of different lengths, two albums on one day, 2935 last, the 500 limit, Shuffle without long and
  hidden tracks, a group with only long tracks, any spelling's id, 400 and 404.
- Mixes: longest first, pages and total, spoken word, yes from 15 minutes, no, and not set again. Hiding the offer
  and "no" give the same row. Removing a tracklist keeps the track in Mixes. The mark stays after a rescan, a move and new tags. The
  other tracks of the album.
- Undo of a hidden offer: a 20 minute track and a podcast marked "yes" are "yes" again, also after hiding twice. A track without a mark is
  "not set" again.
- Desktop: a `prefs.json` from before the update, with an album in Recent searches, loads with its server address,
  library choice, download folder and searches.
- gzip only when asked for, and the same JSON after unpacking.
- By hand on the large library, for the report: size and time of `/api/albums/all` before and after, and times of the play call and the Mixes list. On the
  test library: "Hip Hop" as one genre, and its Play. No time limits in tests.

## Open questions (my picks, unless you say otherwise)

1. Play for a genre takes only the tracks with that genre. The design plays the whole albums.
2. Play in order starts with the newest release, also when the label page shows the oldest first.
3. An album page's tracks keep the genre as tagged, so a track can say "Hip-Hop" while the album says "Hip Hop".
4. Everyone on the server can mark mixes, as everyone can edit tracklists.
