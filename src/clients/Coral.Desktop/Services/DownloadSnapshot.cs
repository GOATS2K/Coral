using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

/// <summary>The file downloading now.</summary>
/// <param name="Size">The server's size; null for a transcode.</param>
/// <param name="Speed">Bytes per second, averaged over the file; 0 until there is one.</param>
internal sealed record RunningTrack(Guid Id, long? Size, long Written = 0, double Speed = 0);

/// <summary>
/// The downloads as the window draws them. <see cref="DownloadWorker"/> makes one after each change, with everything worked
/// out, and it never changes. While a file downloads only <see cref="Running"/> is new.
/// </summary>
internal sealed partial record DownloadSnapshot
{
    private readonly IReadOnlyDictionary<Guid, string> _local;
    private readonly Dictionary<string, DownloadProgress> _progress;
    private readonly Dictionary<string, long> _sizes;
    private readonly HashSet<Guid> _albums, _artists;

    public DownloadSnapshot(DownloadList list, DriveSpace? space)
    {
        Items = list.Items;
        Owner = list.Owner;
        Location = list.Location;
        LocationProblem = list.LocationProblem;
        Refused = list.Refused;
        Space = space;
        _local = list.Local;
        _progress = Items.ToDictionary(i => i.Key, i => ProgressOf(i, list));
        // The server's sizes; a transcode's size is known only once it's on disk (else rows read 0 KB).
        _sizes = Items.ToDictionary(i => i.Key, i => i.Entries.Sum(e => e.Size ?? (list.IsOnDisk(e) ? list.SizeOf(e) : 0)));
        // Oldest first: the first one is downloading, the rest wait.
        Downloading = Items.Where(i => !_progress[i.Key].Complete).Reverse().ToList();
        Done = Items.Where(i => _progress[i.Key].Complete).ToList();
        Busy = Downloading.Any(i => !list.IsStalled(i));
        LocalEntries = Items.SelectMany(i => i.Entries).Where(e => _local.ContainsKey(e.Track.Id)).ToList();
        LocalTracks = LocalEntries.DistinctBy(e => e.Track.Id).Select(e => e.Track).ToList();
        _albums = LocalTracks.Select(t => t.Album.Id).ToHashSet();
        _artists = LocalTracks.SelectMany(t => t.Artists).Select(a => a.Id).ToHashSet();
        BytesOnDisk = LocalEntries.Where(list.IsOnDisk).DistinctBy(e => e.Track.Id).Sum(list.SizeOf);
    }

    public IReadOnlyList<DownloadItem> Items { get; }
    public DownloadOwner? Owner { get; }
    public string Location { get; }
    public string? LocationProblem { get; }
    public string? Refused { get; }
    public DriveSpace? Space { get; }
    public RunningTrack? Running { get; init; }

    public IReadOnlyList<DownloadItem> Downloading { get; }
    public IReadOnlyList<DownloadItem> Done { get; }
    public bool Busy { get; }
    public long BytesOnDisk { get; }
    /// <summary>Every track on disk.</summary>
    public IReadOnlyList<SimpleTrackDto> LocalTracks { get; }
    /// <summary>The entries of those tracks, one per download that has them.</summary>
    private IReadOnlyList<DownloadEntry> LocalEntries { get; }

    public string? Local(Guid trackId) => _local.GetValueOrDefault(trackId);

    public DownloadItem? Find(DownloadScope scope, Guid id) => Items.FirstOrDefault(i => i.Scope == scope && i.ScopeId == id);

    public bool HasLocal(DownloadScope scope, Guid id) => scope switch
    {
        DownloadScope.Track => _local.ContainsKey(id),
        DownloadScope.Album => _albums.Contains(id),
        DownloadScope.Artist => _artists.Contains(id),
        _ => _progress.GetValueOrDefault(DownloadItem.KeyOf(scope, id)) is { Done: > 0 },
    };

    // MARK: Progress

    private static DownloadProgress ProgressOf(DownloadItem item, DownloadList list)
    {
        int done = 0, failed = 0;
        long bytesDone = 0, bytesTotal = 0;
        foreach (var e in item.Entries)
        {
            bytesTotal += e.Size ?? 0;
            if (list.IsOnDisk(e))
            {
                done++;
                bytesDone += e.Size ?? 0;
            }
            else if (e.Status is "Failed" or "Unavailable" || e.Error is not null) failed++;
        }
        return new DownloadProgress(done, item.Entries.Count, bytesDone, bytesTotal, failed);
    }

    public DownloadProgress Progress(DownloadItem item)
    {
        var p = _progress.GetValueOrDefault(item.Key) ?? new DownloadProgress(0, item.Entries.Count, 0, 0, 0);
        return Running is { Written: > 0 } r && !_local.ContainsKey(r.Id) && item.Entries.Any(e => e.Track.Id == r.Id)
            ? p with { BytesDone = p.BytesDone + r.Written } : p;
    }

    public double OverallFraction
    {
        get
        {
            var all = Downloading.Select(Progress).ToList();
            long done = all.Sum(p => p.BytesDone), total = all.Sum(p => p.BytesTotal);
            return total > 0 ? (double)done / total : all.Count > 0 ? all.Average(p => p.Fraction) : 0;
        }
    }

    public long Size(DownloadItem item) => _sizes.GetValueOrDefault(item.Key);

    // MARK: Search

    [GeneratedRegex(@"[\p{L}\p{Nd}]+")]
    private static partial Regex Word();

    /// <summary>A text's words as search compares them: lower case, without accents.</summary>
    private static List<string> Words(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(c));
        return Word().Matches(plain.ToString()).Select(m => m.Value).ToList();
    }

    /// <summary>
    /// The tracks on disk that match a search, by the server's rule: each word of the search starts a word of the
    /// track's search text. A track with no saved search text matches on its title, artists, album and genres.
    /// </summary>
    public IReadOnlyList<SimpleTrackDto> Find(string search)
    {
        var asked = Words(search);
        if (asked.Count == 0) return [];
        return LocalEntries.GroupBy(e => e.Track.Id)
            // Two downloads can hold a track, and only one of them its search text.
            .Select(g => g.FirstOrDefault(e => !string.IsNullOrEmpty(e.SearchText)) ?? g.First())
            .Where(e =>
            {
                var words = Words(string.IsNullOrEmpty(e.SearchText) ? OwnText(e.Track) : e.SearchText);
                return asked.All(a => words.Any(w => w.StartsWith(a, StringComparison.Ordinal)));
            })
            .Select(e => e.Track).ToList();
    }

    private static string OwnText(SimpleTrackDto t) =>
        string.Join(' ', [t.Title, t.Album.Name, .. t.Artists.Select(a => a.Name), .. t.Genres.Select(g => g.Name), t.Genre?.Name ?? ""]);
}
