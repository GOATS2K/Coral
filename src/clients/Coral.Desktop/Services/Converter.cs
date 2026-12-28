using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

/// <param name="Preset">Its <see cref="ConvertPreset.Existing"/> is Skip or Replace: the user was asked before.</param>
/// <param name="Folder">The folder the user chose. It exists.</param>
/// <param name="Names">Every track, also the ones that get no file.</param>
internal sealed record ConvertJob(ICoralApi Api, ConvertPreset Preset, string Folder, IReadOnlyList<ConvertName> Names);

/// <param name="First">A file it made, to open the folder with.</param>
/// <param name="Stopped">The user cancelled.</param>
internal sealed record ConvertResult(int Made, int Skipped, IReadOnlyList<FileResultDto> Failed, string? First, bool Stopped);

/// <summary>
/// Fetches the new files from the server and writes them into the chosen folder. One conversion at a time; the next one waits.
/// Each file is written beside its place under a name of Coral's own, and gets its name when it is whole. Only the chosen folder
/// is ever written in, and a file that could be a source is never replaced.
/// </summary>
internal sealed partial class Converter
{
    public const string NoFolder = "Can’t find the folder.";
    private const string NoServer = "Can’t reach the server.";
    private const int AtOnce = 4;

    /// <summary>Coral's unfinished files, and only those: a crash or a pulled stick leaves them.</summary>
    [GeneratedRegex(@"\A\.coral-[0-9a-f]{32}\.part\z")]
    private static partial Regex PartName();

    /// <summary>This file fails, the others go on.</summary>
    private sealed class FileException(string reason) : Exception(reason);

    /// <param name="Name">As <see cref="ConvertNames.Same"/> gives it. A track whose file is a link has several.</param>
    private sealed record Source(string Name, Guid Track);

    private enum Outcome { Made, Skipped }

    private readonly WorkLoop _loop = new("Convert", () => { }, () => { });

    public Converter() => _loop.Start();

    /// <summary>For tests: how an unfinished file is opened.</summary>
    internal Func<string, Stream> Create { get; init; } = path => new FileStream(path, FileMode.CreateNew, FileAccess.Write);

    /// <param name="progress">Told on background threads: how many tracks are done.</param>
    public Task<ConvertResult> Run(ConvertJob job, Action<int> progress, CancellationToken stop) => _loop.Do(() => Convert(job, progress, stop));

    private async Task<ConvertResult> Convert(ConvertJob job, Action<int> progress, CancellationToken stop)
    {
        var failed = new ConcurrentDictionary<int, FileResultDto>();
        var others = new ConcurrentDictionary<string, bool>();
        var sources = job.Names.SelectMany(n => n.Track.SourceNames, (n, name) => new Source(ConvertNames.Same(name), n.Track.TrackId))
            .ToLookup(s => s.Name, s => s.Track);
        var outcomes = new ConcurrentDictionary<int, Outcome>();
        var done = 0;
        string? ended = null;
        using var end = CancellationTokenSource.CreateLinkedTokenSource(stop);

        void Fail(int index, string name, string reason) => failed.TryAdd(index, new FileResultDto
        {
            TrackId = job.Names[index].Track.TrackId, FileName = name, Outcome = FileOutcome.NotSaved, Reason = reason.TrimEnd('.') + ".", CanSaveInCoral = false,
        });

        if (!stop.IsCancellationRequested)
        {
            progress(0);
            DeleteLeftovers(job);
        }
        try
        {
            await Parallel.ForEachAsync(job.Names.Index(), new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = end.Token }, async (item, ct) =>
            {
                var (index, name) = item;
                var doing = name.Track.FileName;
                try
                {
                    if (name.Problem is { } problem) throw new FileException(problem);
                    outcomes[index] = await MakeTrack(job, name, sources, ct);
                    foreach (var other in name.Track.OtherFiles)
                    {
                        doing = other;
                        await CopyOther(job, name, other, others, ct);
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    if (e is not FileException) Guard.Log($"convert {doing}", e);
                    var reason = Reason(e, job);
                    Fail(index, doing, reason.Text);
                    if (reason.Ends)
                    {
                        Interlocked.CompareExchange(ref ended, reason.Text, null);
                        await end.CancelAsync();
                    }
                }
                progress(Interlocked.Increment(ref done));
            });
        }
        catch (OperationCanceledException)
        {
            // It ended by itself: what isn't done failed for the same reason. Fail keeps a file's own reason
            if (!stop.IsCancellationRequested)
                foreach (var (index, name) in job.Names.Index().Where(n => !outcomes.ContainsKey(n.Index))) Fail(index, name.Track.FileName, ended!);
        }
        var made = outcomes.Where(o => o.Value == Outcome.Made).Select(o => o.Key).Order().ToList();
        return new ConvertResult(made.Count, outcomes.Count - made.Count, failed.OrderBy(f => f.Key).Select(f => f.Value).ToList(),
            made.Count > 0 ? job.Names[made[0]].PathIn(job.Folder) : null, stop.IsCancellationRequested);
    }

    /// <param name="Ends">Every file left would fail for the same reason: the conversion ends.</param>
    private sealed record Why(string Text, bool Ends = false);

    private static Why Reason(Exception e, ConvertJob job) => e switch
    {
        FileException => new(e.Message),
        CoralApiException { Unreachable: true } => new(NoServer, Ends: true),
        CoralApiException { Status: System.Net.HttpStatusCode.ServiceUnavailable } => new($"The server can’t make {job.Preset.FormatName} files."),
        CoralApiException => new("Coral can’t read this file."),
        IOException io when VelopackUpdater.IsDiskFull(io) => new("The disk is full.", Ends: true),
        _ when !Directory.Exists(job.Folder) => new(NoFolder, Ends: true),
        // Read-only, or no permission
        _ => new("Coral may not change files in this folder."),
    };

    private async Task<Outcome> MakeTrack(ConvertJob job, ConvertName name, ILookup<string, Guid> sources, CancellationToken ct)
    {
        var target = name.PathIn(job.Folder);
        var replaces = job.Preset.Existing == ExistingFile.Replace;
        if (!replaces && File.Exists(target)) return Outcome.Skipped;
        return await Write(job, name, target, stream => job.Api.ConvertTrack(name.Track.TrackId, job.Preset, stream, ct), !replaces ? null : async part =>
        {
            // The file there can be a picked source itself. Only the source's own folder can have Coral's new part file
            foreach (var source in sources[ConvertNames.Same(name.Name)])
                if (await IsBeside(job.Api, source, part, ct)) throw new FileException("This is the source file.");
        }) ? Outcome.Made : Outcome.Skipped;
    }

    /// <summary>When the server can't say, the file there stays.</summary>
    private static async Task<bool> IsBeside(ICoralApi api, Guid track, string part, CancellationToken ct)
    {
        try
        {
            return await api.IsBesideTrack(track, part, ct);
        }
        catch (CoralApiException e)
        {
            Guard.Log($"look for {part}", e);
            throw new FileException(NoServer);
        }
    }

    /// <summary>A file next to the source. One that is there already stays: it can be another album's own cover.</summary>
    private async Task CopyOther(ConvertJob job, ConvertName name, string other, ConcurrentDictionary<string, bool> others, CancellationToken ct)
    {
        var target = Path.Combine(name.FolderIn(job.Folder), Coral.Services.Tagging.TagTemplate.Clean(other));
        if (others.TryAdd(ConvertNames.Same(target), true) && !File.Exists(target))
            await Write(job, name, target, stream => job.Api.ConvertOtherFile(name.Track.TrackId, other, stream, ct), mayReplace: null);
    }

    /// <summary>Writes the file in the finished file's own folder, then gives it its name.</summary>
    /// <param name="mayReplace">
    /// Right before the rename, when a file has the name: gets the unfinished file's name, and throws when the one there must
    /// stay. Null: it always stays.
    /// </param>
    /// <returns>False when a file is there and stays.</returns>
    private async Task<bool> Write(ConvertJob job, ConvertName name, string target, Func<Stream, Task> fetch, Func<string, Task>? mayReplace)
    {
        // Never the chosen folder itself: gone, it is a stick that was pulled out
        if (!Directory.Exists(job.Folder)) throw new DirectoryNotFoundException(job.Folder);
        var folder = Directory.CreateDirectory(name.FolderIn(job.Folder)).FullName;
        var part = Path.Combine(folder, $".coral-{Guid.NewGuid():N}.part");
        try
        {
            await using (var stream = Create(part))
            {
                await fetch(stream);
                if (stream is FileStream file) file.Flush(flushToDisk: true);
            }
            var replaces = File.Exists(target);
            if (replaces && mayReplace is null) return false;
            if (replaces) await mayReplace!(Path.GetFileName(part));
            File.Move(part, target, overwrite: replaces);
            return true;
        }
        finally
        {
            Guard.Attempt(() => File.Delete(part), $"delete {part}");
        }
    }

    private static void DeleteLeftovers(ConvertJob job)
    {
        foreach (var folder in job.Names.Where(n => n.Problem is null).Select(n => n.FolderIn(job.Folder)).Distinct().Where(Directory.Exists))
            Guard.Attempt(() =>
            {
                foreach (var part in Directory.EnumerateFiles(folder, ".coral-*.part").Where(f => PartName().IsMatch(Path.GetFileName(f)))) File.Delete(part);
            }, $"clean {folder}");
    }
}
