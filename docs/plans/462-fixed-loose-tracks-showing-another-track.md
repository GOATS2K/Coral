# 462: loose tracks no longer show another track's cover

## Goal

Files without an album tag in one folder (mixes, dubs, downloads) become one album named after the folder
(`GetAlbumBulk`: name = folder name, key `dir:<folder>`, split by year and totals). Its cover is
`AlbumArtworkSource.FirstWithPicture` over all of them, so one mix's picture becomes the cover of every loose file
there.

After this task:

- A **loose file** is a file whose album tag is empty after `AdoptUntaggedFiles` (an untagged bonus file in a real
  release is adopted by it and is not loose).
- A loose file **with its own embedded picture** becomes an album of its own: named by its title (else its file name
  without the extension), with its own picture.
- This holds also when the folder has an image (cover.jpg, folder.jpg and the like).
- The other loose files stay together under the folder's name, as now. They keep the folder's image when the folder
  holds only loose files and has one (as today). Else they get **no cover**.
- A file without a usable picture is one with no embedded picture or with one that doesn't decode completely (a cut
  picture). Both count the same: as no picture.
- When every loose file in the folder has a usable picture and it is the same one, nothing changes: one album with that picture, or with the
  folder's image when there is one (as today).
- An album split out of a folder album gets the folder album's added date. Nothing moves to the top of Recently added
  because of this change or the correction.
- Plays, favourites and playlists stay with the track (same track id). A favourite on the folder album stays on the
  folder album.
- A file whose album tag no other file in the folder has is already an album of its own with its own picture today
  (`IndexSingleFilesBulk`, `ScanLibrary_MixedFolder_EachAlbumKeepsItsOwnEmbeddedArt_NotTheStrayFolderImage`).
  That stays.
- Libraries that are already scanned are corrected once, on the first scan after the update. Only the loose files
  are read again.

Never: a real album (tagged tracks) loses its cover, or a moved track loses plays, favourites or playlists.

## Example (invented)

Folder `Radio Mixes/`, all four files without an album tag, all from 2021:

| File | Title | Embedded picture |
|---|---|---|
| `night-drive.mp3` | Night Drive Mix | blue |
| `harbour.mp3` | Harbour Session | green |
| `rooftop.mp3` | Rooftop Set | none |
| `dub-01.mp3` | Untitled Dub | none |

Before: one album "Radio Mixes", 4 tracks, blue cover (the first file with a picture).

After:

| Album | Tracks | Cover |
|---|---|---|
| Night Drive Mix | Night Drive Mix | blue |
| Harbour Session | Harbour Session | green |
| Radio Mixes | Rooftop Set, Untitled Dub | none |

If all four had the same blue picture: one album "Radio Mixes" with the blue cover, as today.

If three had the same blue picture and the fourth a cut one: the three blue files become three albums with the blue
cover, and the fourth stays in "Radio Mixes" with no cover. One file without a usable picture is enough to split the
others out, since "Radio Mixes" would else show a cover that file doesn't have.

With a `cover.jpg` (yellow) in `Radio Mixes/`: the same three albums, and "Radio Mixes" shows the yellow image.

"Night Drive Mix" and "Harbour Session" get the added date "Radio Mixes" had (say 3 March 2024), so they stay where
"Radio Mixes" was in Recently added.

## How it works

### Builds on #470

#470 (black and half-black covers) is being built at the same time. It adds `AtlFile.Read` in place of every
`new ATL.Track(path)`, makes `AlbumArtworkSource.Picture` release the file after it reads the pictures, makes
`ArtworkImage.Decode` refuse a picture that doesn't decode completely, and makes `PickArtwork` try the tracks with a
picture in album order until one extracts. This task starts from main once #470 is merged (rebase if it merges
while this is built), and:

- reads the folder's stored loose siblings with `AtlFile.Read`, never `new ATL.Track(path)`;
- gets each loose file's picture only through `AlbumArtworkSource.Picture`, so no file stays open;
- counts a picture that doesn't decode completely (`ArtworkImage.Decode` throws) as no picture: such a file stays in
  the folder album, and it doesn't count as a different picture when the others all match;
- leaves #470's `PickArtwork` order as it is. A loose file's own album has one track, so it tries that track's
  picture; the folder album uses that order when it keeps a picture.

The decision needs every loose file of the folder: their pictures and whether they all match. A rescan reads only
changed files, so when one loose file in a folder is read, the folder's other loose files are read too. Then the
decision is made at index time with all of them in hand, and the result is the same as a first scan of that folder.
No picture data is stored in the database.

### New: `src/lib/Coral.Services/Indexer/LooseFiles.cs`

A static class, pure, no database (like `AlbumJoins.Plan`):

- `static bool IsLoose(ATL.Track track)`: the album tag is empty.
- `static LoosePlan Plan(IReadOnlyList<ATL.Track> folderTracks, bool folderHasImage)`: for the loose files of one
  folder, `record LoosePlan(IReadOnlySet<string> OwnAlbum, bool FolderAlbumKeepsPicture)` by path.
  - The picture of a file is `AlbumArtworkSource.Picture(track)` (#470: it releases the file), compared by a SHA-256
    of its bytes. A picture that doesn't decode completely (`ArtworkImage.Decode`) counts as none.
  - Every loose file has a usable picture and it is the same one: `OwnAlbum` empty, the folder album keeps that
    picture. One file with no usable picture (none, or a cut one) is enough to go to the next case.
  - One loose file alone: the same (a folder of one file is that file's album, as today).
  - Else: each loose file with a picture is in `OwnAlbum`, whether or not the folder has an image.
  - `FolderAlbumKeepsPicture` is false then. The folder album shows the folder's image when the folder holds only
    loose files and has one (`folderHasImage`, from `AlbumFolderImage`, as `PickArtwork(folderIsAlbum: true)` does
    today), else no cover. In a mixed folder (tagged and loose files, not one release) a stray image stays unused,
    as today (`ScanLibrary_ReleaseFolder_WithAnUntaggedBonusFile_KeepsTheFolderImage_AMixesFolderDoesNot`).
- `static string AlbumName(ATL.Track track)`: the title, else the file name without its extension.
- `static string GroupKey(string path)`: `file:<normalized path>`, so two loose "Intro" files by one album artist in
  two folders never share an album.

### `IndexerService.cs`

- `IndexDirectory`: after `AdoptUntaggedFiles`, when a read file is loose, read the folder's stored loose siblings that
  were not read now with `AtlFile.Read` (paths from the database, `OwnAlbumTagged == false`, or the old `AlbumJoins.Tagged` rule for
  tracks scanned before it was kept), run `AdoptUntaggedFiles` again on the whole set, then `LooseFiles.Plan`.
- `GetAlbumBulk`: a file in `OwnAlbum` gets the name `LooseFiles.AlbumName` and the key `LooseFiles.GroupKey`. Its
  album artist tag, year and totals stay as tagged. `SetOwnRelease` stores these, so `AlbumJoins` keeps it as it is
  (`OwnAlbumTagged` is false: no rule joins it).
- `IndexSingleFilesBulk` / `IndexAlbumBulk`: a loose file's own album picks its art from that file (as
  `PickArtwork(folderIsAlbum: false)` does). The folder album of loose files picks art only when
  `FolderAlbumKeepsPicture`, or the folder's image as above; else, when it has artwork and every track on it is loose
  and it is not a joined album, its artwork is removed (a new `_albumsWithoutArtwork` set, handled next to `ProcessPendingArtworksAsync`). A real album
  never matches this: it has tagged tracks.
- Added date: when a file moves to a new own album, that album gets the `CreatedAt` of the album the track was on
  (the folder album). In a first scan there is no old album, so it gets its file's date as every new album does
  (#453, `NewAlbum` and `_albumDates`). A file that goes back to the folder album leaves the folder album's date as it
  is. So neither the scan nor the one-time correction puts an album at the top of Recently added.
- Moving a track between albums uses the existing regroup path (`IndexTrackBulk` on a changed album, `_albumMoves`), so
  plays, playlists and track favourites stay (same track id). An album favourite stays on the folder album, which
  keeps its id. Only when every file of a folder album splits out, so the folder album is left empty, does its
  favourite follow its tracks by the existing rule (to the album most of them went to). Empty albums and their
  artwork are deleted by the existing cleanup.
- `StoredSiblings`: a stored track with `OwnAlbumTagged == false` counts as untagged (its album may now be named after
  its title, so the "named after the folder" test alone is wrong for it).
- `DeleteMissingTracks`: when a loose file goes, the folder's other loose files are marked to be read again
  (`UpdatedAt = DateTime.MinValue`, as `AlbumJoins.Apply` does), since "all the same picture" may now hold.

### The one-time correction

- `MusicLibrary.LooseFilesPending` (bool). A migration adds it with `defaultValue: true`, so every library that
  exists is marked. New libraries get `false` (nothing to correct).
- At the start of `IndexDirectoryGroups`, after `DeleteMissingTracks`: when the flag is set, the loose tracks of the
  library (as above) are grouped by folder and each folder goes through `IndexDirectory` with those files only. This
  works in both scan modes and in Coral.Cli, and reads no other file.
- `FinalizeIndexing` clears the flag with `AlbumJoinsPending`, so a scan stopped halfway does it again next time.
- One new log line: `— → Read {Count} loose files again` (info, once per library).

## Files

- `src/lib/Coral.Services/Indexer/LooseFiles.cs` (new)
- `src/lib/Coral.Services/Indexer/IndexerService.cs`
- `src/lib/Coral.Services/Indexer/AlbumJoins.cs` (make `Tagged` internal to share it)
- Uses, without changing, #470's `AtlFile`, `AlbumArtworkSource.Picture` and `ArtworkImage.Decode`
- `src/lib/Coral.Database.Models/MusicLibrary.cs`, a new migration in `src/lib/Coral.Database/Migrations`
- Tests in `tests/lib/Coral.Services.Tests`

No API, DTO, endpoint or client change, so `openapi.json` and the clients stay as they are.

## Tests

`tests/lib/Coral.Services.Tests`, with the existing `Tag`, `CopyTestFile`, `SolidPng` and `ArtworkColourOf` helpers:

- `LooseFilesTests` (pure): the example folder; all the same picture; one file alone; folder image with only loose
  files; title missing (file name); an adopted bonus file is not loose; a cut picture counts as none (three matching
  pictures plus one cut one: the three become their own albums, the cut one stays in the folder album with no
  cover; the same with one file without a picture in place of the cut one).
- Scans in `IndexerServiceTests.LooseFiles.cs`:
  - The example folder: three albums, covers blue, green and none.
  - The example folder with a cover.jpg: the same three albums, "Radio Mixes" shows the cover.jpg.
  - All the same picture: one album with it.
  - A real release with an untagged bonus file keeps its cover.jpg (the existing test stays green).
  - Rescan after one more mix with a new picture is added to a folder where all had the same picture: the others split
    out too, track ids stay, a play, a playlist entry and a track favourite stay.
  - Rescan after a mix's picture is removed: it goes back to the folder album, its own album is deleted.
  - The one-time correction: a library scanned with the old result (one folder album with the wrong cover, an old
    added date, a favourite on it, flag set) is corrected by one scan that reads only the loose files (checked by the
    files' read times). The split-out albums have the folder album's added date, the favourite stays on the folder
    album, and the flag is cleared.
- A migration test like `TrackOwnReleaseMigrationTests`: existing libraries get `LooseFilesPending = true`.
- The whole `Coral.Services.Tests` suite, and a scan of `/music` with `.kiruna/scratch-api.sh` to check the albums
  and covers of a real library before and after.

## Open questions

- A loose file with a picture becomes a one-track album, so `AlbumTypes` will likely call it a single. I keep that.
- The folder album of loose files still splits by year, as today. I keep that; the task does not ask to change it.
- When every loose file of a folder has its own picture, the folder album is left empty and goes. Its favourite then
  follows its tracks by the existing rule. I assume this, since the folder album no longer exists.
- A loose file whose picture other loose files share (two of four with the same picture) still becomes its own album,
  like any loose file with a picture.
