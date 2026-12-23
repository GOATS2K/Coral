# 455: compilations and old iTunes and iPod folders become one album

## Goal

Today a compilation can become one album per song. The album key in `IndexerService.GetAlbumBulk` is name, year,
disc total, track total and `AlbumIdentity.GroupKey` (the album artist tag, else the folder). So tracks that differ in
any of these get their own album:

- One folder, one album name, but each track has its own album artist tag or its own year. A folder with several
  album artists goes to `IndexSingleFilesBulk` (one album per album artist). One with several years splits in
  `GetAlbumBulk`.
- iTunes without "compilation" set: `Music/Artist A/Hits Mix/01.mp3`, `Music/Artist B/Hits Mix/02.mp3`. No album artist
  tag, so the key is the folder, and each artist folder is an album.
- iPod: `iPod_Control/Music/F03/ABCD.mp3`. The tracks of one album are spread over `F00`..`F49`. With one album artist
  tag they already share a key, but a track with no year or totals (where others have them) splits off. With no
  album artist tag the key is the `F` folder, so each folder is an album.

After this task they become one album. It is by the artist who is a main artist on most of its tracks ("A",
"A feat. B", "A & B" make an album by A). It is by "Various Artists" only when no artist is:

1. **One folder**: all tracks in one album folder (disc folders like `CD2` count as their parent) have the same
   album name. When their album artists differ, the folder's name must also hold the album name
   ("VA - Summer Hits (2004)" for "Summer Hits"). A Downloads folder with two artists' "Greatest Hits" stays split.
2. **iTunes**: album folders `<root>/<artist>/<album>/` with the same `<root>`, the same album name and no album artist
   tag on any track.
3. **iPod**: folders named `F00`..`F49` under one parent, the same album name, and the same album artist tag or none
   on any of them (user decision: in the library this rule comes from, most iPod albums have no album artist tag).

For 2 and 3 only when every track has a track number, no (disc, track) comes twice, and years, disc totals and track
totals don't contradict (at most one value each, ignoring missing ones and 0).

Never: two different albums (two "Greatest Hits") join, loose tracks join, or plays, favourites or playlists are lost.
The result does not depend on scan order and is computed from the database alone, so the next task can run the same
code to migrate scanned libraries.

## How it works

A new step after the scan joins the pieces. Indexing itself does not change: it still writes one album per key, and the
new step moves tracks between albums afterwards. This keeps one set of rules, works from the database only, and gives
the same result in any scan order because it looks at the whole set of stored tracks at once.

### New: `src/lib/Coral.Services/Indexer/AlbumJoins.cs`

A static class like `AlbumCredits` and `AlbumTypes`.

- `record JoinTrack(TrackId, AlbumId, Path, AlbumName, Year, DiscTotal, TrackTotal, GroupKey, AlbumArtistTag,
  IsCompilation, ArtistTag, DiscNumber, TrackNumber, AlbumTagged)`, read from the track's own release fields (below), `Tracks` and
  `AudioFile`. The album's fields can't be used: a joined album holds one year and key for all its tracks. The name is
  the one `GetAlbumBulk` used (the folder's for an untagged file). `AlbumTagged` says whether the file had an album
  tag. No rule joins an untagged file: rule 1 skips a folder with one, and rules 2 and 3 take tagged files only. So a
  Downloads folder of untagged files stays as the scan made it.
- `static List<AlbumJoin> Plan(IReadOnlyList<JoinTrack> tracks, string libraryRoot)`: pure, no database. Returns
  `record AlbumJoin(string Name, string GroupKey, int? Year, int? DiscTotal, int? TrackTotal, string? AlbumArtistTag,
  bool IsCompilation, List<Guid> TrackIds)` for each group that spans more than one album. Steps:
  1. **One folder**: group by `AlbumIdentity.AlbumDirectory(path)`. If all tracks have one name, they are one group.
     Guards for "two Greatest Hits in one folder": if two tracks in *different* albums have the same (disc, track)
     number, the folder stays split. If their group keys differ (different album artists), the folder's name must
     hold the album name (letters and digits, any case). Year and totals: the most common value, a tie goes to the
     highest. Key `join:dir:<album folder>`.
  2. **iTunes**: take the folders with one album name, outside `F00`..`F49`. Group them by the album folder's
     grandparent (inside the library) and album name. Join when there are 2+ folders, no track in any of them has an
     album artist tag, and the number checks pass. Key `join:itunes:<root>`.
  3. **iPod**: tracks whose folder matches `^F\d{2}$` (00 to 49, any case). Group by parent folder and album name,
     then by album artist as `AlbumIdentity.GroupKey` compares it ("Ana" and "ana" are one; "VA" is "Various
     Artists"). A group with a tag joins when the number checks pass, under its most common spelling. The group
     without one joins only when no track of that name under that parent has a tag. Key
     `join:ipod:<parent>|<normalised album artist or empty>`, so one release never gets two albums with one key.
  - Album artist and compilation of a joined album (`AlbumArtistOf`), from QA at 64dea16: each track's credit is its
    album artist tag ("Various Artists" for a compilation flag), else its artist tag. `ArtistCredits.Parse`, with the
    admin's name rules, gives its main artists. The artists who are main on more than half of the tracks are the
    album's. `AlbumArtistTag` is the most common track credit that names exactly them, else the first of them, and
    `AlbumCredits` credits it. A featured guest or one track tagged Various Artists doesn't change it. With no such
    artist the tag is null and `IsCompilation` is true: "Various Artists". Before this, one guest or one Various
    Artists track made 12 of 107 joined albums in two real libraries Various Artists.
  - The name: the most common spelling (trimmed), ordinal tie break. Names compare exactly after trimming.
- `static Task<AlbumJoinResult> Apply(CoralDbContext context, MusicLibrary library, ILogger logger, ct)`: loads all of
  the library's tracks (rule 1 needs whole folders, and rule 2 a whole root), runs `Plan`, and for each join:
  - Target album: one that already has this `GroupKey` and name (so a rescan returns tracks to the same album and its
    favourites stay). Else the group album whose tracks are all in the group and that has the most of them (tie: oldest
    `CreatedAt`, then id). Else a new album.
  - Sets the target's name, `GroupKey`, year, totals, `AlbumArtistTag`, `IsCompilation` and `CreatedAt`: the joined
    album keeps the oldest added date of its pieces (#453 also sets the added date: whoever merges second checks both
    still hold). Moves the tracks with
    `ExecuteUpdate` on `Tracks.AlbumId`. Track ids do not change, so plays, playlists, hidden tracks, track
    favourites and embeddings stay.
  - An album left empty gives its favourites to the target, unless the user has the target already (the same query as
    `MoveFavorites`). If the target has no artwork, it takes the artwork of an album left empty. Then the empty albums
    are deleted by the existing `DeleteEmptyArtistsAndAlbums`. All of `Apply`'s writes are one transaction.
  - **Split back**: a track now in a `join:` album that `Plan` puts in no join (a new file added a duplicate number, a
    second year or total, or an album artist tag in an iTunes folder) goes back to its own album: the album with its
    own name, year, totals and `OwnGroupKey`, found or created as `GetAlbumBulk` would. So `Apply` sets every
    considered track to the album `Plan` gives it, joined or its own, and the result equals one scan of the same
    files. Favourites of a `join:` album left empty go to the piece that got most of its tracks (as `MoveFavorites`).
    A piece made again keeps the joined album's added date. One with no artwork has its files read again on the next
    scan (`UpdatedAt` reset), which picks its artwork.
  - **SearchText**: after the tracks move and `RefreshAlbums` set the credits, every album `Apply` changed gets its
    `SearchText` again from its name, its credited artists (so "Various Artists" and every track artist find it), year,
    genre, label and catalog number. `BuildAlbumSearchText` moves to a shared static (`AlbumSearchText.Build`) that
    `GetAlbumBulk` and `Apply` both use. `Apply` returns the changed album ids for this, and
    `AlbumSearchText.Refresh` writes them.
  - Returns the ids of the albums it changed (joined, split back, or new), and how many it joined and split.

### Schema: each track keeps its own release fields

A joined album overwrites name, year, totals and key, so splitting back needs each track's own values. New nullable
columns on `Track`, written by `CreateTrackBulk` and `UpdateTrackBulk` from the same values `GetAlbumBulk` uses:
`OwnAlbumName`, `OwnAlbumArtistTag`, `OwnReleaseYear`, `OwnDiscTotal`, `OwnTrackTotal`, `OwnGroupKey` (and
`OwnIsCompilation`), and `OwnAlbumTagged` (whether the file had an album tag). One EF migration
(`TrackOwnReleaseFields`) adds them and fills them from each track's current album, which is right for every library
scanned before this change (no `join:` albums exist yet). `OwnAlbumTagged` stays null there. `Apply` reads null as
untagged when the album has the folder's name, no album artist tag and the track no number (as `StoredSiblings`
does). A numbered track counts as tagged, so an iTunes folder named exactly as its album still joins.

The same migration adds `MusicLibrary.AlbumJoinsPending` (default false): a scan sets it with its first written or
deleted track, and `FinalizeIndexing` clears it after the join step.

### `IndexerService.cs`

- Remember whether the scan wrote or deleted a track, in memory and in `MusicLibrary.AlbumJoinsPending`. The join
  step runs when either is set. A scan stopped after it saved a batch, before `FinalizeIndexing`, leaves the flag
  set, so the next scan joins even when it reads no file. A scan that changed nothing, after one that finished,
  skips the join step.
- `FinalizeIndexing`: after `MoveFavorites`, call `AlbumJoins.Apply(context, library, logger)`. After it,
  `MoveFavorites` would move a favourite to a piece `Apply` already emptied. Before it, a favourite on a joined album
  that indexing emptied moves to a piece, and `Apply` moves it back. Then the existing `DeleteEmptyArtistsAndAlbums`
  and `RefreshAlbums(null)` set order, credits and type, and then the changed albums get their `SearchText`
  (`AlbumSearchText.Refresh`).
- A rescan of a changed file: `GetAlbumBulk` writes it to a new piece album, as today. `Apply` finds the joined album
  by its key and moves the track back. The old piece is deleted.
- During a long first scan, batches still show the pieces until the scan ends. After it, they are one album.

### `AlbumIdentity.cs`, `Album.cs`

Doc comments: name the `join:` keys and point to `AlbumJoins`. Add `IsIpodFolder(string directory)`.

### Copy

One log line, no UI text.

| Before | After |
|---|---|
| — | `Joined {Count} albums into {Album}` |
| — | `Split {Album} into {Count} albums` |

## Files

- `src/lib/Coral.Services/Indexer/AlbumJoins.cs` (new)
- `src/lib/Coral.Services/Indexer/IndexerService.cs`
- `src/lib/Coral.Services/Indexer/AlbumIdentity.cs`
- `src/lib/Coral.Database.Models/Album.cs` (comment only), `Track.cs` (the `Own…` columns)
- `src/lib/Coral.Database/Migrations/…_TrackOwnReleaseFields.cs` (new, with its fill from the album)
- `src/lib/Coral.Services/Indexer/AlbumSearchText.cs` (new, moved from `IndexerService.BuildAlbumSearchText`)
- `tests/lib/Coral.Services.Tests/AlbumJoinsTests.cs` (new)
- `tests/lib/Coral.Services.Tests/IndexerServiceTests.cs` (now `partial`), `IndexerServiceTests.Joins.cs` (new)
- `tests/lib/Coral.Services.Tests/TrackOwnReleaseMigrationTests.cs` (new)

No API, DTO, `openapi.json` or client changes. The migration is the only schema change.

## Tests

`AlbumJoinsTests` (pure `Plan`, invented names and paths):
- One folder, one album name, a different album artist per track → one album, Various Artists.
- One folder, one name, years 2001/2001/2003 → one album with year 2001.
- One folder with two "Greatest Hits" (album artists A and B, both with tracks 1-3) → stays split.
- Downloads folder with several album names, or none → nothing joins. "None": untagged files named after the folder,
  with different years, stay apart; the same files with album tags are one release.
- iTunes: `Music/A/Hits Mix/01`, `Music/B/Hits Mix/02`, `Music/C/Hits Mix/03` → one album. With a duplicate
  number, a missing number, two different years, or an album artist tag → split. Two roots → split.
- `Music/A/Greatest Hits/01-10` and `Music/B/Greatest Hits/01-10` → split.
- iPod: `F01`, `F17`, `F33` with one album artist tag, one track without a year → one album. Different album artist
  tags, or two track totals → split. No album artist tag on any → one album by its artist. No tag on some but a tag on
  others, or two years → split.
- Same input in shuffled orders → the same groups.
- A joined album whose tracks now fail the checks comes out of `Plan` with no join, so `Apply` splits it.

`IndexerServiceTests` (real files, real scan):
- Each of the three layouts scans to one album; the album list has one entry with Various Artists.
- The result is the same in another scan order: scan half the folders, add the rest, scan again, and compare with
  one scan of all.
- A favourite album piece, a play, a playlist entry and a track favourite survive the join, and a rescan after one
  file changes keeps the joined album's id and favourite.
- Split back: scan iTunes pieces A+B (joined), add C with a duplicate track number (and, a second case, a second
  year), scan again. The albums equal one scan of A+B+C in a fresh database: split, each piece its own album. The
  same for an iPod join that gets a second year (also compared with one scan in a fresh library).
- A scan of 50 folders stopped right after its batch is saved: the pieces are apart. The next scan reads no file and
  still joins them, and clears `AlbumJoinsPending`. Without the flag this test fails.
- The artist of a joined album (QA at 64dea16), each in a pure `Plan` test and a real scan: iPod F00, F07, F21,
  F33, F49 of "Road Songs" by Eve, one "Eve Featuring Gus", no album artist tag → by Eve; one folder with album artists
  "Ana" and "Ana feat. Bo" → by Ana; one of four tracks tagged Various Artists → by Ana. Also "Ana & Bo" on most
  tracks → by "Ana & Bo", and two artists on two tracks each → Various Artists. The three scan tests fail on the
  code before.
- iPod album artist spelled "Ana" and "ana": one join under "Ana", one album with that key, credited to Ana (a pure
  `Plan` test and a real scan).
- A Downloads folder of untagged files scans to the one album the scan makes, never a `join:` album.
- iPod folders with no album artist tag scan to one album, credited to the track artist.
- SearchText: after a join, searching for each track artist and for "Various Artists" finds the joined album.
- The migration fills the `Own…` columns from the album (`TrackOwnReleaseMigrationTests`: a database at the
  migration before, one album and track, then migrated).
- These tests use the default scan (it reads new and changed files). With `incremental: true` a file written a few ms
  after `LastScan` can get an older write time from the file system's coarse clock, and the scan misses it.
- Existing tests stay as they are. `ScanLibrary_SameAlbumName_DifferentAlbumArtists_AreTwoAlbums` (two "Greatest Hits" in
  Downloads) is why rule 1 has the folder name guard. `ScanLibrary_OneReleaseSplitByAlbumArtist_EveryPieceGetsTheFolderImage`
  stays two albums: its pieces share a track number, and the folder "Integral" does not hold "Integral / Guest Mix".

Run: `dotnet test tests/lib/Coral.Services.Tests` (the box's known artwork test failures are noted, if they show up).
Then a check on the coral-lib copy with `.kiruna/scratch-api.sh`: album count before and after, and no album of the
test library changes (it has no such pieces). Plus an invented library in /job/work with the three layouts, scanned
by the scratch API, to see the album list in the web app.

## Open questions

- **iPod tracks with no album artist tag**: decided, they join when none of them has the tag (see rule 3).
- **Rule 1 has no year check**, as the task says. Two guards against two albums in one folder: a track number that two
  of its albums share, and (when album artists differ) a folder name that doesn't hold the album name. The second one
  came from an existing test (two "Greatest Hits" in Downloads).
- **iTunes root.** I take "one root" to mean the same grandparent of the album folder (`<root>/<artist>/<album>`).
- The next task (migration) can call `AlbumJoins.Apply(context, library, logger, ct)` for each library. This task's EF
  migration only adds and fills the `Own…` columns. It joins nothing, so the two tasks don't overlap.
