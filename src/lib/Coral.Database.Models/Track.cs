namespace Coral.Database.Models;

public class Track : BaseTable
{
    public int? TrackNumber { get; set; }
    public int? DiscNumber { get; set; }
    /// <summary>The track's 0-based position in its album, set after each scan (AlbumTrackOrder).</summary>
    public int SortIndex { get; set; }
    public int DurationInSeconds { get; set; }

    public string Title { get; set; } = null!;
    public List<ArtistWithRole> Artists { get; set; } = null!;

    /// <summary>The same credits as Artists, with their order. Sort by AppearanceOrder when showing them.</summary>
    public List<TrackArtist> ArtistLinks { get; set; } = null!;

    /// <summary>The artist tag exactly as it is in the file, e.g. "Pola &amp; Bryson". Null until read.</summary>
    public string? ArtistTag { get; set; }
    public Guid AlbumId { get; set; }
    public Album Album { get; set; } = null!;

    // The album this track's own tags make (see GetAlbumBulk): its name, year, totals and group key, and the album
    // artist tag and compilation flag. Usually the same as Album's. A joined album (AlbumJoins) holds one value for
    // all its tracks, and these let a track go back to its own album when the join no longer holds.
    // On an Unknown Album, which has no year and totals, the year and totals are the file's own.
    // Null OwnAlbumName: not written yet.
    public string? OwnAlbumName { get; set; }
    public int? OwnReleaseYear { get; set; }
    public int? OwnDiscTotal { get; set; }
    public int? OwnTrackTotal { get; set; }
    public string? OwnGroupKey { get; set; }
    public string? OwnAlbumArtistTag { get; set; }
    public bool OwnIsCompilation { get; set; }
    /// <summary>The file has an album tag (else OwnAlbumName is its folder's name). Null: scanned before it was kept.</summary>
    public bool? OwnAlbumTagged { get; set; }
    /// <summary>
    /// For a file without an album tag: the choice (<see cref="MusicLibrary.AlbumsWithoutName"/>) its folder was last
    /// grouped by. After a change of the choice, only files that have another one are left to do. Null: not known.
    /// </summary>
    public AlbumsWithoutName? GroupedBy { get; set; }

    // The label, catalog number, UPC and release date this track's own tags give (ReleaseTags). Its album's are the
    // ones most of its tracks have (AlbumReleaseInfo), so they don't depend on which file a scan reads first.
    /// <summary>
    /// A RecordLabels id, kept without a foreign key: SQLite adds one by building Tracks again, which drops its search
    /// triggers. A scan deletes a label only when no album and no track has it (UnusedLabels).
    /// </summary>
    public Guid? OwnLabelId { get; set; }
    public string? OwnCatalogNumber { get; set; }
    public string? OwnUpc { get; set; }
    /// <summary>"2021", "2021-05" or "2021-05-14": as much of the date as the tag has. Null without a date or year.</summary>
    public string? OwnReleaseDate { get; set; }
    /// <summary>The first genre the genre tag lists.</summary>
    public Guid? GenreId { get; set; }
    public Genre? Genre { get; set; }

    /// <summary>Every genre the genre tag lists, Genre first. Sort GenreLinks by AppearanceOrder when showing them.</summary>
    public List<Genre> Genres { get; set; } = null!;
    public List<TrackGenre> GenreLinks { get; set; } = null!;

    public string? Comment { get; set; }
    public string? Isrc { get; set; }

    /// <summary>The key as a Camelot code ("8A" is A minor, "8B" C major). Null when unknown.</summary>
    public string? MusicalKey { get; set; }

    /// <summary>Where <see cref="MusicalKey"/> came from. A tag always wins over an estimate.</summary>
    public MusicalKeySource? MusicalKeySource { get; set; }

    /// <summary>Beats per minute, from the file's BPM tag or estimated. Null when unknown.</summary>
    public double? Bpm { get; set; }

    /// <summary>Where <see cref="Bpm"/> came from. A tag always wins over an estimate.</summary>
    public BpmSource? BpmSource { get; set; }

    /// <summary>Mood scores from 0 to 1 (MusiCNN's mood heads). Null until the track is analysed with the mood models.</summary>
    public float? MoodAggressive { get; set; }
    public float? MoodRelaxed { get; set; }
    public float? MoodHappy { get; set; }

    /// <summary>
    /// Valence and energy, each from about 1 to 9 (Essentia's DEAM head; energy is its arousal), stored as the model
    /// gives them. Null until analysed with the DEAM model or imported. An analysis never replaces a value that is set.
    /// </summary>
    public float? Valence { get; set; }
    public float? Energy { get; set; }

    public Guid AudioFileId { get; set; }
    public AudioFile AudioFile { get; set; } = null!;

    public string SearchText { get; set; } = string.Empty;

    public override string ToString()
    {
        var artistString = string.Join(", ", Artists.Where(a => a.Role == ArtistRole.Main).Select(a => a.Artist.Name));
        var releaseYear = Album.ReleaseYear != null ? $"({Album.ReleaseYear})" : "";
        var label = Album.Label != null ? $"({Album.Label.Name} - {Album.CatalogNumber})" : "";
        return $"{artistString} - {Title} - {Album.Name} {releaseYear} {label}";
    }
}
