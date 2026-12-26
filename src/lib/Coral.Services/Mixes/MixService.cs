using System.Text.RegularExpressions;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Mapping;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Diacritics.Extensions;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Mixes;

public enum MixOutcome
{
    Done,
    TrackNotFound,
    TooShort,
    NoTracklist,
    /// <summary>A start time is outside the mix.</summary>
    BadTime,
    /// <summary>The tracklist changed since the revision the save names.</summary>
    Changed,
}

/// <param name="Marked">Null unless the outcome is Done.</param>
public sealed record MixMarkAnswer(MixOutcome Outcome, MixMarkedDto? Marked = null);

/// <summary>Mixes and their tracklists, as the apps read and change them. Every user sees and edits the same ones.</summary>
public interface IMixService
{
    Task<MixListDto> List();
    Task<MixPageDto> Page(int offset, int limit);
    /// <summary>Puts tracks in Mixes or takes them out: all or none. A tracklist's lines stay stored.</summary>
    Task<MixMarkAnswer> Mark(IReadOnlyList<Guid> trackIds, bool isMix);
    /// <summary>Null without a tracklist.</summary>
    Task<MixDto?> Get(Guid trackId);
    /// <summary>Makes tracklists: Coral looks for the tunes. One that was removed comes back with its lines.</summary>
    Task<MixOutcome> Make(IReadOnlyList<Guid> trackIds);
    Task<MixOutcome> FindAgain(Guid trackId);
    Task<MixOutcome> Save(Guid trackId, MixTunesUpdateDto update);
    /// <summary>Reads pasted text and finds its tunes in the library. Saves nothing. Null without a tracklist.</summary>
    Task<MixImportDto?> Import(Guid trackId, string text);
    /// <summary>The tracklist as text. Null without one.</summary>
    Task<string?> Text(Guid trackId);
    /// <summary>Removes the tracklist, or hides the offer. The lines stay stored.</summary>
    Task<MixOutcome> Hide(Guid trackId);
    /// <summary>Undo for a hidden offer. A tracklist that was removed keeps its lines and stays hidden.</summary>
    Task OfferAgain(Guid trackId);
    /// <summary>The mixes a track plays in, and when.</summary>
    Task<List<MixAppearanceDto>> MixesWith(Guid trackId);
}

public partial class MixService(
    CoralDbContext context,
    LibraryLearning learning,
    MixQueue queue,
    IMixEvents events,
    IAlbumMappingHelper albums,
    IFavoritedMappingHelper favorites) : IMixService
{
    /// <summary>Longer tracks can get a tracklist: sound analysis takes the others as tunes.</summary>
    public const int MinDurationSeconds = AnalysisRequests.MaxDurationSeconds + 1;

    /// <summary>From here on a track is in Mixes, except for spoken word.</summary>
    public const int SuggestFromSeconds = 30 * 60;

    public const string CantSearch = "Coral can’t look for tracks right now. Check the server log.";

    private static readonly MixState[] NoTracklist = [MixState.NotAMix, MixState.Removed, MixState.Marked];

    /// <summary>The tracks in Mixes: what a user said or made a tracklist for, else the long ones that aren't speech.</summary>
    private async Task<IQueryable<Track>> InMixes()
    {
        var spoken = (await context.Genres.Select(g => new { g.Id, g.Name }).ToListAsync()).Where(g => SpokenWord.Is(g.Name)).Select(g => g.Id).ToList();
        return context.Tracks.Where(t => context.MixTracklists.Any(m => m.TrackId == t.Id)
            ? context.MixTracklists.Any(m => m.TrackId == t.Id && m.State != MixState.NotAMix)
            : t.DurationInSeconds >= SuggestFromSeconds && !t.Genres.Any(g => spoken.Contains(g.Id)));
    }

    public async Task<MixListDto> List()
    {
        var inMixes = await InMixes();
        var mixes = await context.MixTracklists.Where(m => m.TrackId != null && !NoTracklist.Contains(m.State))
            .Select(m => new MixSummaryDto { TrackId = m.TrackId!.Value, State = m.State }).ToListAsync();
        var search = queue.InSearch;
        return new MixListDto
        {
            Mixes = mixes.Select(m => m.State == MixState.Searching && m.TrackId == search?.TrackId ? m with { Progress = search.Progress } : m).ToList(),
            Suggested = await inMixes.Where(t => !context.MixTracklists.Any(m => m.TrackId == t.Id && m.State != MixState.Marked))
                .Select(t => t.Id).ToListAsync(),
            InMixes = await inMixes.Select(t => t.Id).ToListAsync(),
        };
    }

    public async Task<MixPageDto> Page(int offset, int limit)
    {
        var inMixes = await InMixes();
        var ids = await inMixes.OrderByDescending(t => t.DurationInSeconds).ThenBy(t => t.Id).Skip(offset).Take(limit).Select(t => t.Id).ToListAsync();
        var tracks = await Tracks(ids.Select(id => (Guid?)id));
        return new MixPageDto { Total = await inMixes.CountAsync(), Tracks = ids.Where(tracks.ContainsKey).Select(id => tracks[id]).ToList() };
    }

    public async Task<MixMarkAnswer> Mark(IReadOnlyList<Guid> trackIds, bool isMix)
    {
        var asked = trackIds.Distinct().ToList();
        var inMixes = await InMixes();
        for (var tries = 3; ; tries--)
        {
            if (await context.Tracks.CountAsync(t => asked.Contains(t.Id)) < asked.Count) return new MixMarkAnswer(MixOutcome.TrackNotFound);
            var before = await inMixes.Where(t => asked.Contains(t.Id)).Select(t => t.Id).ToListAsync();
            try
            {
                var outcome = await Set(isMix ? asked : before, old => !isMix ? MixState.NotAMix
                    : old is not null and not { State: MixState.NotAMix } ? old.State
                    : old?.Tunes.Count > 0 ? MixState.Ready : MixState.Marked, tries: 1);
                if (outcome != MixOutcome.Done) return new MixMarkAnswer(outcome);
            }
            catch (DbUpdateException) when (tries > 1)
            {
                // Something else changed one of them at this moment: what changes is worked out again
                context.ChangeTracker.Clear();
                continue;
            }
            var albumIds = context.Tracks.Where(t => asked.Contains(t.Id)).Select(t => t.AlbumId);
            return new MixMarkAnswer(MixOutcome.Done, new MixMarkedDto
            {
                Changed = isMix ? asked.Except(before).ToList() : before,
                More = isMix ? [] : await inMixes.Where(t => albumIds.Contains(t.AlbumId)).Select(t => t.Id).ToListAsync(),
            });
        }
    }

    public async Task<MixDto?> Get(Guid trackId)
    {
        if (await Shown(trackId) is not { } mix) return null;
        var tracks = await Tracks(mix.Tunes.SelectMany(t => t.Matches.Select(m => (Guid?)m.TrackId).Append(t.TrackId)).Append(trackId));
        var closed = learning.StoreClosed();
        var learned = mix.State == MixState.Learning && !closed ? await learning.ReadAsync() : null;
        return new MixDto
        {
            Track = tracks[trackId],
            State = mix.State,
            Revision = mix.Revision,
            Edited = mix.Edited,
            Learning = learned == null ? null : new MixLearningDto
            {
                Done = learned.Done, Total = learned.Total, SecondsLeft = learning.Speed.SecondsLeft(learned.Missing.Count),
            },
            Problem = closed && mix.State is (MixState.Learning or MixState.Waiting) ? CantSearch : null,
            Tunes = Lines(mix.Tunes, mix.DurationInSeconds, tracks),
        };
    }

    public async Task<MixOutcome> Make(IReadOnlyList<Guid> trackIds)
    {
        var start = await StartState();
        // One that was removed comes back with the lines it had
        var outcome = await Set(trackIds, old => old != null && !NoTracklist.Contains(old.State) ? old.State
            : old?.Tunes.Count > 0 ? MixState.Ready : start);
        queue.Wake();
        return outcome;
    }

    /// <summary>Sets the tracks' states, and adds the ones that are no mix yet.</summary>
    /// <param name="state">The new state, from the mix as it is (null: none yet).</param>
    private async Task<MixOutcome> Set(IReadOnlyList<Guid> trackIds, Func<MixTracklist?, MixState> state, int tries = 3)
    {
        var tracks = await context.Tracks.Where(t => trackIds.Contains(t.Id))
            .Select(t => new { t.Id, t.DurationInSeconds, t.AudioFile.FileSizeInBytes, t.AudioFile.FilePath }).ToListAsync();
        if (tracks.Count < trackIds.Distinct().Count()) return MixOutcome.TrackNotFound;
        var known = await context.MixTracklists.Where(m => m.TrackId != null && trackIds.Contains(m.TrackId.Value))
            .Include(m => m.Tunes).ToDictionaryAsync(m => m.TrackId!.Value);
        if (tracks.Any(t => t.DurationInSeconds < MinDurationSeconds && known.GetValueOrDefault(t.Id) is null or { State: MixState.NotAMix }))
            return MixOutcome.TooShort;
        foreach (var track in tracks)
        {
            var mix = known.GetValueOrDefault(track.Id);
            var to = state(mix);
            if (mix?.State == to) continue;
            mix ??= context.MixTracklists.Add(new MixTracklist
            {
                TrackId = track.Id, DurationInSeconds = track.DurationInSeconds,
                FileSizeInBytes = track.FileSizeInBytes, FileName = Path.GetFileName(track.FilePath),
            }).Entity;
            // A search that read the list before a user took it away can't bring it back
            if (to is MixState.Removed or MixState.NotAMix) mix.Revision++;
            mix.State = to;
            mix.UpdatedAt = DateTime.UtcNow;
        }
        try
        {
            await context.SaveChangesAsync();
        }
        catch (DbUpdateException) when (tries > 1)
        {
            // Another device did the same, or a search saved its result, at this moment
            context.ChangeTracker.Clear();
            return await Set(trackIds, state, tries - 1);
        }
        foreach (var track in tracks) await events.Changed(track.Id);
        return MixOutcome.Done;
    }

    public async Task<MixOutcome> FindAgain(Guid trackId)
    {
        var start = await StartState();
        var changed = await context.MixTracklists
            .Where(m => m.TrackId == trackId && (m.State == MixState.Ready || m.State == MixState.Failed || m.State == MixState.SearchFailed))
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.State, start).SetProperty(m => m.UpdatedAt, DateTime.UtcNow));
        // One that waits or runs already is fine
        if (changed == 0) return await Shown(trackId) == null ? MixOutcome.NoTracklist : MixOutcome.Done;
        queue.Wake();
        await events.Changed(trackId);
        return MixOutcome.Done;
    }

    /// <summary>Learning until the library is known, so the mix's page tells how far it is from the start.</summary>
    private async Task<MixState> StartState() =>
        learning.StoreClosed() || !(await learning.ReadAsync()).Complete ? MixState.Learning : MixState.Waiting;

    public async Task<MixOutcome> Save(Guid trackId, MixTunesUpdateDto update)
    {
        if (await Shown(trackId, track: true) is not { } mix) return MixOutcome.NoTracklist;
        if (mix.Revision != update.Revision) return MixOutcome.Changed;
        if (update.Tunes.Any(t => t.Start < 0 || t.Start > mix.DurationInSeconds)) return MixOutcome.BadTime;

        var known = await context.TunesAsync(update.Tunes.SelectMany(t => t.Matches.Select(m => (Guid?)m).Append(t.TrackId)).OfType<Guid>());
        var before = mix.Tunes.ToDictionary(t => t.Id);
        var after = new List<MixTune>();
        foreach (var sent in update.Tunes.OrderBy(t => t.Start))
        {
            var old = sent.Id is { } id && before.Remove(id, out var line) ? line : null;
            var tune = old ?? new MixTune();
            // A track that is gone leaves its name
            var info = sent.TrackId is { } track ? known.GetValueOrDefault(track) : null;
            var title = info?.Title ?? Name(sent.Title);
            var artist = title == null ? null : info?.Artist ?? Name(sent.Artist);
            var sameTune = tune.TrackId is { } was && was == info?.Id || tune.TrackId == info?.Id && tune.Artist == artist && tune.Title == title;
            var changed = !sameTune || tune.StartSeconds != sent.Start || tune.Maybe != sent.Maybe || tune.Over != sent.Over;
            tune.ByUser = update.Undo ? sent.ByUser
                // A new line with no name is free: Coral may name it later
                : old == null ? title != null
                : old.ByUser || changed;
            tune.StartSeconds = sent.Start;
            tune.TrackId = info?.Id;
            tune.Artist = artist;
            tune.Title = title;
            tune.Maybe = sent.Maybe && title != null;
            tune.Over = sent.Over;
            tune.Order = after.Count;
            tune.SetMatches(sent.Matches.Where(known.ContainsKey).Distinct().ToList());
            if (old == null) mix.Tunes.Add(tune);
            after.Add(tune);
        }
        foreach (var gone in before.Values) mix.Tunes.Remove(gone);

        mix.Edited = !update.Undo || update.Edited;
        // A search always leaves a line, so this list never had one that ended: Undo of an import asks for it again
        var searchAgain = !mix.Edited && after.Count == 0 && mix.State != MixState.Searching;
        if (searchAgain) mix.State = await StartState();
        // An edited list is never searched by itself, and a search that failed matters no more
        else if (mix.State is MixState.Learning or MixState.Waiting or MixState.Failed or MixState.SearchFailed) mix.State = MixState.Ready;
        mix.Revision++;
        try
        {
            await context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return MixOutcome.Changed;
        }
        if (searchAgain) queue.Wake();
        await events.Changed(trackId);
        return MixOutcome.Done;
    }

    private static string? Name(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    public async Task<MixImportDto?> Import(Guid trackId, string text)
    {
        if (await Shown(trackId) is not { } mix) return null;
        var read = TracklistText.Parse(text, mix.DurationInSeconds);
        var library = await InLibrary(read.Tunes.Select(t => t.Title).OfType<string>().SelectMany(t => new[] { t, TracklistText.WithoutLabel(t) }));
        var tunes = new List<MixTune>();
        foreach (var line in read.Tunes)
        {
            // "[Label]" goes when the library has no track with it in its title
            var title = line.Title == null ? null : TracklistText.WithoutLabel(line.Title);
            var match = line.Title == null ? null : Find(library, line.Artist ?? "", line.Title) ?? Find(library, line.Artist ?? "", title!);
            tunes.Add(new MixTune
            {
                StartSeconds = line.Start, Over = line.Over, TrackId = match?.Id,
                Artist = match?.Artist ?? line.Artist, Title = match?.Title ?? title, Maybe = line.Maybe,
            });
        }
        return new MixImportDto
        {
            Tunes = Lines(tunes, mix.DurationInSeconds, await Tracks(tunes.Select(t => t.TrackId))),
            WithoutTime = read.WithoutTime,
        };
    }

    [GeneratedRegex(@"[(\[](?:feat|ft)\.?\s[^)\]]*[)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Featured();

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex NoLetter();

    /// <summary>A name to compare: lower case, letters and digits only, no accents and no "(feat. …)".</summary>
    private static string Plain(string name) =>
        NoLetter().Replace(Featured().Replace(name, " ").ToLowerInvariant().RemoveDiacritics(), " ").Trim();

    /// <summary>
    /// The library's tracks with one of these titles, by <see cref="Plain"/> title, the one added first in front. Every title
    /// is read once and compared here, where accents and signs don't count: a query for each line took 200 ms.
    /// </summary>
    private async Task<ILookup<string, TuneInfo>> InLibrary(IEnumerable<string> titles)
    {
        var wanted = titles.Select(Plain).Where(t => t.Length > 0).ToHashSet();
        var all = wanted.Count == 0 ? [] : await context.Tracks.Select(t => new { t.Id, t.Title }).ToListAsync();
        var ids = all.Where(t => wanted.Contains(Plain(t.Title))).Select(t => t.Id).ToList();
        return (await context.Tracks.Where(t => ids.Contains(t.Id)).OrderBy(t => t.CreatedAt).ThenBy(t => t.Id).ReadTunesAsync())
            .ToLookup(t => Plain(t.Title));
    }

    private static TuneInfo? Find(ILookup<string, TuneInfo> library, string artist, string title)
    {
        var by = Plain(artist);
        return library[Plain(title)].FirstOrDefault(t => t.Artist.Split(", ").Select(Plain).Any(a => a.Length > 0 && $" {by} ".Contains($" {a} ")));
    }

    public async Task<string?> Text(Guid trackId) => await Shown(trackId) is { } mix
        ? TracklistText.Format(mix.Tunes.OrderBy(t => t.Order).Select(t => new TextTune(t.StartSeconds, t.Over, t.Artist, t.Title, t.Maybe)))
        : null;

    public Task<MixOutcome> Hide(Guid trackId) => Set([trackId], old => old is null or { State: MixState.NotAMix or MixState.Marked } ? MixState.NotAMix : MixState.Removed);

    public Task OfferAgain(Guid trackId) => Mark([trackId], true);

    public async Task<List<MixAppearanceDto>> MixesWith(Guid trackId)
    {
        var lines = await context.MixTunes.AsNoTracking()
            .Where(t => t.TrackId == trackId && t.MixTracklist.TrackId != null && !NoTracklist.Contains(t.MixTracklist.State))
            .Select(t => new { t.Id, MixId = t.MixTracklistId }).ToListAsync();
        var ids = lines.Select(l => l.MixId).Distinct().ToList();
        var mixes = await context.MixTracklists.AsNoTracking().Include(m => m.Tunes).Where(m => ids.Contains(m.Id)).ToListAsync();
        var tracks = await Tracks(mixes.Select(m => m.TrackId));
        return mixes.SelectMany(m =>
        {
            var tunes = m.Tunes.OrderBy(t => t.Order).ToList();
            return tunes.Select((t, i) => new { Tune = t, Index = i }).Where(t => t.Tune.TrackId == trackId).Select(t => new MixAppearanceDto
            {
                Mix = tracks[m.TrackId!.Value], Start = t.Tune.StartSeconds, End = tunes.End(t.Index, m.DurationInSeconds),
            });
        }).ToList();
    }

    private async Task<MixTracklist?> Shown(Guid trackId, bool track = false)
    {
        var mixes = context.MixTracklists.Include(m => m.Tunes).ThenInclude(t => t.Matches);
        return await (track ? mixes : mixes.AsNoTracking()).FirstOrDefaultAsync(m => m.TrackId == trackId && !NoTracklist.Contains(m.State));
    }

    private async Task<Dictionary<Guid, TrackDto>> Tracks(IEnumerable<Guid?> ids)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        var tracks = await context.Tracks.Where(t => wanted.Contains(t.Id)).ProjectToTrackDto().ToDictionaryAsync(t => t.Id);
        await albums.MapAlbums(tracks.Values.Select(t => t.Album));
        await favorites.MapFavoritedToTracks(tracks.Values);
        return tracks;
    }

    private static List<MixTuneDto> Lines(IEnumerable<MixTune> tunes, int duration, IReadOnlyDictionary<Guid, TrackDto> tracks)
    {
        var lines = tunes.OrderBy(t => t.Order).ToList();
        return lines.Select((t, i) => new MixTuneDto
        {
            Id = t.Id,
            Start = t.StartSeconds,
            End = lines.End(i, duration),
            Track = t.TrackId is { } id ? tracks.GetValueOrDefault(id) : null,
            Artist = t.Artist,
            Title = t.Title,
            Maybe = t.Maybe,
            Over = t.Over,
            ByUser = t.ByUser,
            Matches = t.Matches.OrderBy(m => m.Position).Select(m => tracks.GetValueOrDefault(m.TrackId)).OfType<TrackDto>().ToList(),
        }).ToList();
    }
}
