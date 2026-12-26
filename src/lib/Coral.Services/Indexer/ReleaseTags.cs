using System.Text.RegularExpressions;
using Coral.Services.Helpers;

namespace Coral.Services.Indexer;

/// <summary>
/// The label, catalog number, UPC and release date of a file's tags, by every name the formats use. ATL maps some
/// of them (Publisher: Vorbis PUBLISHER, ID3v2 TPUB, MP4 ©pub; CatalogNumber: CATALOGNUMBER, LABELNO), but matches
/// names by case, so an M4A's "label" or "catalognumber" stays in AdditionalFields, as do LABEL, ORGANIZATION, UPC,
/// BARCODE and EAN.
/// </summary>
/// <param name="Date">"2021", "2021-05" or "2021-05-14" (see <see cref="ReleaseTags.ParseDate"/>).</param>
public record ReleaseTags(string? Label, string? CatalogNumber, string? Upc, string? Date)
{
    /// <summary>A track number above this is no number: some programs save leftover memory there.</summary>
    public const int MaxTrackNumber = 9999;

    private static readonly string[] LabelNames = ["LABEL", "ORGANIZATION"];
    private static readonly string[] CatalogNames = ["CATALOGNUMBER", "CATALOG", "LABELNO"];
    private static readonly string[] UpcNames = ["UPC", "BARCODE", "EAN"];

    public static ReleaseTags Read(ATL.Track track) => Read(track, track.Year);

    /// <param name="track">The file as ATL read it.</param>
    /// <param name="groupYear">The year its album is grouped by (a scan may take it from the folder's other files).</param>
    public static ReleaseTags Read(ATL.Track track, int? groupYear) => new(
        // LABEL is the most specific name, Publisher can also be a music publisher
        Label: Field(track, LabelNames) ?? Clean(track.Publisher),
        CatalogNumber: Clean(track.CatalogNumber) ?? Field(track, CatalogNames),
        Upc: ParseUpc(Field(track, UpcNames)),
        Date: ParseDate(AtlFile.DateText(track), groupYear));

    /// <summary>The ISRC. ATL leaves the one most programs write in an M4A ("----:com.apple.iTunes:ISRC") in AdditionalFields.</summary>
    public static string? Isrc(ATL.Track track) =>
        TextSanitizer.SanitizeForUtf8(string.IsNullOrWhiteSpace(track.ISRC) ? Field(track, ["ISRC"]) : track.ISRC);

    /// <summary>A track number above <see cref="MaxTrackNumber"/> counts as none.</summary>
    public static int? TrackNumber(int? number) => number > MaxTrackNumber ? null : number;

    private static string? Field(ATL.Track track, string[] names)
    {
        foreach (var name in names)
        {
            // In any case, and in the order the file has them when it has one name twice ("LABEL" and "label")
            foreach (var (key, value) in track.AdditionalFields)
            {
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase) && Clean(value) is { } clean)
                    return clean;
            }
        }
        return null;
    }

    /// <summary>
    /// The first value, trimmed; null when empty. ATL joins the values of a tag written twice with U+02F5, and taggers
    /// write two values in one tag as "One;Two".
    /// </summary>
    private static string? Clean(string? value)
    {
        var first = value?.Split(['˵', ';'])[0].Trim();
        return string.IsNullOrEmpty(first) ? null : TextSanitizer.SanitizeForUtf8(first);
    }

    /// <summary>8 to 14 digits (UPC-E, UPC-A, EAN-13, GTIN-14), with spaces and dashes taken out; else none.</summary>
    internal static string? ParseUpc(string? value)
    {
        var digits = value?.Replace(" ", "").Replace("-", "");
        return digits is { Length: >= 8 and <= 14 } && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    // YYYY, then MM, then DD, with -, / or . between them or nothing; a time may follow (T10:30, " 10:30:00")
    private static readonly Regex DateRegex = new(
        @"^(?<y>\d{4})(?:(?<s>[-/.]?)(?<m>\d{2})(?:\k<s>(?<d>\d{2}))?)?(?:[T ].*)?$", RegexOptions.Compiled);

    /// <summary>
    /// As much of the date as the text has: "2021", "2021-05" or "2021-05-14". The year ATL groups the album by wins:
    /// a date of another year gives that year alone. A month or day that can't exist leaves the year alone, so a date
    /// never makes up a month or a day. ATL gives no year for a date that can't exist ("2021-02-30"): its own year
    /// then counts, and ATL's grouping is left as it is.
    /// </summary>
    /// <param name="text">The tag as written (<see cref="AtlFile.DateText"/>).</param>
    /// <param name="atlYear">The year ATL read, which albums are grouped by. Null or 0: none.</param>
    public static string? ParseDate(string? text, int? atlYear)
    {
        var groupYear = atlYear is > 0 ? atlYear : null;
        var match = text == null ? null : DateRegex.Match(text.Trim());
        if (match is not { Success: true })
            return groupYear?.ToString("D4");

        var year = int.Parse(match.Groups["y"].Value);
        if (year < 1)
            return groupYear?.ToString("D4");
        if (groupYear != null && groupYear != year)
            return groupYear.Value.ToString("D4");

        var y = year.ToString("D4");
        if (!match.Groups["m"].Success)
            return y;
        var month = int.Parse(match.Groups["m"].Value);
        if (month is < 1 or > 12)
            return y;
        if (!match.Groups["d"].Success)
            return $"{y}-{month:D2}";
        var day = int.Parse(match.Groups["d"].Value);
        return day >= 1 && day <= DateTime.DaysInMonth(year, month) ? $"{y}-{month:D2}-{day:D2}" : y;
    }
}
