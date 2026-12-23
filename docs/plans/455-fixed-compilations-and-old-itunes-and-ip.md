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
  tag they already share a key, but a track with no year or totals (where others have them) splits off.

After this task they become one album. It is by "Various Artists" when the track artists differ:

1. **One folder**: all tagged tracks in one album folder (disc folders like `CD2` count as their parent) have the same
   album name (`IndexerService.OneRelease`).
2. **iTunes**: album folders `<root>/<artist>/<album>/` with the same `<root>`, the same album name and no album artist
   tag on any track.
3. **iPod**: folders named `F00`..`F49` under one parent, the same album name and the same album artist tag.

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

- `record JoinTrack(Guid TrackId, Guid AlbumId, string Path, string? AlbumName, string? AlbumArtistTag,
  string? ArtistTag, int? Year, int? DiscTotal, int? TrackTotal, int? DiscNumber, int? TrackNumber, string OwnGroupKey)`,
  read from the track's own release fields (below), `Tracks` and `AudioFile`. The album's fields can't be used: a
  joined album holds one year and key for all its tracks. A name that is the folder's, with no album artist tag,
  counts as untagged (as `StoredSiblings` does).
- `static List<AlbumJoin> Plan(IReadOnlyList<JoinTrack> tracks)`: pure, no database. Returns
  `record AlbumJoin(string Name, string GroupKey, int? Year, int? DiscTotal, int? TrackTotal, string? AlbumArtistTag,
  bool IsCompilation, List<Guid> TrackIds)` for each group that spans more than one album. Steps:
  1. **One folder**: group by `AlbumIdentity.AlbumDirectory(path)`. If `OneRelease` holds, the tagged tracks (and
     untagged ones, which `AdoptUntaggedFiles` already named) are one group. Guard for "two Greatest Hits in one
     folder": if two tracks in *different* albums have the same (disc, track) number, the folder stays split. Year and
     totals: the most common value, a tie goes to the highest. Key `join:dir:<album folder>`.
  2. **iTunes**: take the one-folder groups (and single-album folders) with no album artist tag at all. Group them by
     the album folder's grandparent and album name. Join when there are 2+ folders and the number checks pass. Key
     `join:itunes:<root>`.
  3. **iPod**: tracks whose folder matches `^F\d{2}$` (any case). Group by parent folder, album name and album
     artist tag (present and equal). Join when the number checks pass. Key `join:ipod:<parent>|<album artist>`.
  - Album artist and compilation of a joined album: one album artist tag on all tracks keeps it. Otherwise the tag is
    null, and `IsCompilation` is true when the track artist tags differ, so `AlbumCredits` gives "Various Artists". If
    all tracks have one artist, that artist is the album's.
  - The name: the most common spelling (trimmed), ordinal tie break. Names compare exactly after trimming.
- `static Task<int> Apply(CoralDbContext context, Guid libraryId, IReadOnlyCollection<string>? names, ct)`: loads the
  library's tracks (only albums with these names when `names` is given, all when null), runs `Plan`, and for each join:
  - Target album: one that already has this `GroupKey` and name (so a rescan returns tracks to the same album and its
    favourites stay). Else the group album whose tracks are all in the group and that has the most of them (tie: oldest
    `CreatedAt`, then id). Else a new album.
  - Sets the target's name, `GroupKey`, year, totals, `AlbumArtistTag` and `IsCompilation`, and moves the tracks with
    `ExecuteUpdate` on `Tracks.AlbumId`. Track ids do not change, so plays, playlists, hidden tracks, track
    favourites and embeddings stay.
  - An album left empty gives its favourites to the target, unless the user has the target already (the same query as
    `MoveFavorites`). If the target has no artwork, it takes the first piece's artwork row (in album order). Then the
    empty albums are deleted by the existing `DeleteEmptyArtistsAndAlbums`.
  - **Split back**: a track now in a `join:` album that `Plan` puts in no join (a new file added a duplicate number, a
    second year or total, or an album artist tag in an iTunes folder) goes back to its own album: the album with its
    own name, year, totals and `OwnGroupKey`, found or created as `GetAlbumBulk` would. So `Apply` sets every
    considered track to the album `Plan` gives it, joined or its own, and the result equals one scan of the same
    files. Favourites of a `join:` album left empty go to the piece that got most of its tracks (as `MoveFavorites`).
  - **SearchText**: after the tracks move and `RefreshAlbums` set the credits, every album `Apply` changed gets its
    `SearchText` again from its name, its credited artists (so "Various Artists" and every track artist find it), year,
    genre, label and catalog number. `BuildAlbumSearchText` moves to a shared static (`AlbumSearchText.Build`) that
    `GetAlbumBulk` and `Apply` both use. `Apply` returns the changed album ids for this.
  - Returns the ids of the albums it changed (joined, split back, or new).

### Schema: each track keeps its own release fields

A joined album overwrites name, year, totals and key, so splitting back needs each track's own values. New nullable
columns on `Track`, written by `CreateTrackBulk` and `UpdateTrackBulk` from the same values `GetAlbumBulk` uses:
`OwnAlbumName`, `OwnAlbumArtistTag`, `OwnReleaseYear`, `OwnDiscTotal`, `OwnTrackTotal`, `OwnGroupKey` (and
`OwnIsCompilation`). One EF migration (`TrackOwnReleaseFields`) adds them and fills them from each track's current
album, which is right for every library scanned before this change (no `join:` albums exist yet).

### `IndexerService.cs`

- Keep a set of album names touched in this scan (from `GetAlbumBulk`).
- `FinalizeIndexing`: after `MarkFilesRead` and `ChangeTracker.Clear()`, before `MoveFavorites`, call
  `AlbumJoins.Apply(context, library.Id, names)`. A first scan (no `LastScan`) passes null: all tracks. The names
  also take in the names of `join:` albums whose tracks changed, so a split back is never missed. Then the existing
  `MoveFavorites`, `DeleteEmptyArtistsAndAlbums` and `RefreshAlbums(null)` set order, credits and type, and then the
  changed albums get their `SearchText` (`AlbumJoins.RefreshSearchText`).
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

## Files

- `src/lib/Coral.Services/Indexer/AlbumJoins.cs` (new)
- `src/lib/Coral.Services/Indexer/IndexerService.cs`
- `src/lib/Coral.Services/Indexer/AlbumIdentity.cs`
- `src/lib/Coral.Database.Models/Album.cs` (comment only), `Track.cs` (the `Own…` columns)
- `src/lib/Coral.Database/Migrations/…_TrackOwnReleaseFields.cs` (new, with its fill from the album)
- `src/lib/Coral.Services/Indexer/AlbumSearchText.cs` (new, moved from `IndexerService.BuildAlbumSearchText`)
- `tests/lib/Coral.Services.Tests/AlbumJoinsTests.cs` (new)
- `tests/lib/Coral.Services.Tests/IndexerServiceTests.cs`

No API, DTO, `openapi.json` or client changes. The migration is the only schema change.

## Tests

`AlbumJoinsTests` (pure `Plan`, invented names and paths):
- One folder, one album name, a different album artist per track → one album, Various Artists.
- One folder, one name, years 2001/2001/2003 → one album with year 2001.
- One folder with two "Greatest Hits" (album artists A and B, both with tracks 1-3) → stays split.
- Downloads folder with several album names, or none → nothing joins.
- iTunes: `Music/A/Hits Mix/01`, `Music/B/Hits Mix/02`, `Music/C/Hits Mix/03` → one album. With a duplicate
  number, a missing number, two different years, or an album artist tag → split. Two roots → split.
- `Music/A/Greatest Hits/01-10` and `Music/B/Greatest Hits/01-10` → split.
- iPod: `F01`, `F17`, `F33` with one album artist tag, one track without a year → one album. Different album artist
  tags, or two track totals → split.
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
  same for an iPod join that gets a second track total.
- SearchText: after a join, searching for each track artist and for "Various Artists" finds the joined album.
- The migration fills the `Own…` columns from the album (a test on a database with one scanned album).
- Update `ScanLibrary_OneReleaseSplitByAlbumArtist_EveryPieceGetsTheFolderImage`: "Integral / Guest Mix" by A and B
  was two albums. By rule 1 it is now one album, with the folder image.

Run: `dotnet test tests/lib/Coral.Services.Tests` (the box's known artwork test failures are noted, if they show up).
Then a check on the coral-lib copy with `.kiruna/scratch-api.sh`: album count before and after, and no album of the
test library changes (it has no such pieces). Plus an invented library in /job/work with the three layouts, scanned
by the scratch API, to see the album list in the web app.

## Open questions

- **iPod tracks with no album artist tag.** Rule 3 asks for the same album artist tag, so I require one. An iPod
  album of one artist with no album artist tag stays split by `F` folder. I could also join those when every track
  has the same artist tag. Not planned unless you want it.
- **Rule 1 has no year check**, as the task says. A folder where two tracks share a number across different album
  artists stays split, as a guard against two albums in one folder.
- **iTunes root.** I take "one root" to mean the same grandparent of the album folder (`<root>/<artist>/<album>`).
- The next task (migration) can call `AlbumJoins.Apply(context, libraryId, null)` for each library. This task's EF
  migration only adds and fills the `Own…` columns. It joins nothing, so the two tasks don't overlap.
