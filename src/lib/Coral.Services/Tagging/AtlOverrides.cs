using System.Globalization;

namespace Coral.Services.Tagging;

/// <summary>
/// Puts the values a user changed only in Coral into a file as ATL read it, in memory, before the scan uses it: the
/// scan then groups, credits and stores what Coral shows, as if the file held it. Nothing is written to the file.
/// </summary>
public static class AtlOverrides
{
    // The names the scan reads these by (MusicalKeys, AlbumIdentity, ReleaseTags): all go, the first gets the value
    private static readonly Dictionary<string, string[]> Fields = new()
    {
        [TagKeys.Key] = ["INITIALKEY", "TKEY", "KEY"],
        [TagKeys.Compilation] = ["COMPILATION", "TCMP", "cpil", "itunescompilation"],
        [TagKeys.Upc] = ["UPC", "BARCODE", "EAN"],
        [TagKeys.Label] = ["LABEL", "ORGANIZATION"],
        [TagKeys.CatalogNumber] = ["CATALOGNUMBER", "CATALOG", "LABELNO"],
    };

    /// <param name="overrides">Key → value; null removes the tag.</param>
    public static void Apply(ATL.Track track, IReadOnlyDictionary<string, string?> overrides)
    {
        foreach (var (key, value) in overrides)
        {
            // "_cover": a cover waiting to be written, not a tag
            if (key.StartsWith('_'))
                continue;
            switch (key)
            {
                case TagKeys.Title:
                    track.Title = value ?? "";
                    break;
                case TagKeys.Artist:
                    track.Artist = value ?? "";
                    break;
                case TagKeys.Album:
                    track.Album = value ?? "";
                    break;
                case TagKeys.AlbumArtist:
                    track.AlbumArtist = value ?? "";
                    break;
                case TagKeys.Genre:
                    track.Genre = value ?? "";
                    break;
                case TagKeys.Comment:
                    track.Comment = value ?? "";
                    break;
                case TagKeys.Isrc:
                    track.ISRC = value ?? "";
                    break;
                case TagKeys.CatalogNumber:
                    track.CatalogNumber = value ?? "";
                    SetField(track, key, value);
                    break;
                case TagKeys.Date:
                    SetDate(track, value);
                    break;
                case TagKeys.Track:
                    track.TrackNumberStr = value ?? "";
                    break;
                case TagKeys.TrackTotal:
                    track.TrackTotal = Number(value);
                    break;
                case TagKeys.Disc:
                    track.DiscNumber = Number(value);
                    break;
                case TagKeys.DiscTotal:
                    track.DiscTotal = Number(value);
                    break;
                case TagKeys.Bpm:
                    track.BPM = float.TryParse(value?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var bpm) ? bpm : null;
                    RemoveField(track, "BPM");
                    break;
                case TagKeys.Label:
                    track.Publisher = value ?? "";
                    SetField(track, key, value);
                    break;
                default:
                    SetField(track, key, value);
                    break;
            }
        }
    }

    private static int? Number(string? value) =>
        int.TryParse(value?.Split('/')[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static void SetDate(ATL.Track track, string? value)
    {
        var text = value?.Trim() ?? "";
        // The whole date as typed, for the scan's full-date reading
        Indexer.AtlFile.DateOverrides.AddOrUpdate(track, text);
        if (DateTime.TryParseExact(text, ["yyyy-MM-dd", "yyyy-MM"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && text.Length > 4)
            track.Date = date;
        else if (text.Length >= 4 && int.TryParse(text[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var year))
            track.Year = year;
        else
            track.Date = DateTime.MinValue;
    }

    private static void SetField(ATL.Track track, string key, string? value)
    {
        var names = Fields.TryGetValue(key, out var known) ? known : [key.ToUpperInvariant()];
        foreach (var name in names)
            RemoveField(track, name);
        if (value != null)
            track.AdditionalFields[names[0]] = value;
    }

    private static void RemoveField(ATL.Track track, string name)
    {
        foreach (var existing in track.AdditionalFields.Keys.Where(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)).ToList())
            track.AdditionalFields.Remove(existing);
    }
}
