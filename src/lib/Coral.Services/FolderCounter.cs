using System.Collections.Concurrent;
using System.Diagnostics;
using Coral.Services.Indexer;

namespace Coral.Services;

/// <summary>How many music files a folder has so far.</summary>
/// <param name="Done">The count ended: every folder was read, or <paramref name="Error"/> says why not.</param>
public sealed record FolderCount(string Path, int Found, bool Done, string? Error);

/// <summary>
/// Counts the music in a folder that isn't in Coral yet, as a scan would find it (<see cref="FolderFiles"/>,
/// <see cref="DirectoryScanner.IsAudioPath"/>). It opens no file. The first request starts the count, and it stops by
/// itself when nobody asks any more.
/// </summary>
public sealed class FolderCounter : IDisposable
{
    /// <summary>A count nobody asked about for this long stops.</summary>
    private readonly TimeSpan _stopAfter;

    /// <summary>A finished count answers this long after the last request. Then the folder is counted again.</summary>
    private readonly TimeSpan _keepFor;

    /// <summary>
    /// Playback first: after this much work the count rests as long as it worked, up to <see cref="LongestRest"/>. A
    /// disk is never busy with it for long.
    /// </summary>
    private static readonly TimeSpan PieceOfWork = TimeSpan.FromMilliseconds(5);
    private static readonly TimeSpan LongestRest = TimeSpan.FromMilliseconds(100);

    private readonly ConcurrentDictionary<string, Count> _counts = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stopped = new();
    private readonly TimeProvider _time;
    private readonly Func<string, Action, CancellationToken, IEnumerable<FileInfo>> _list;

    public FolderCounter() : this(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1))
    {
    }

    /// <param name="time">Says how long ago somebody asked.</param>
    /// <param name="list">Lists the folder (<see cref="FolderFiles.AllForACount"/>).</param>
    public FolderCounter(TimeSpan stopAfter, TimeSpan keepFor, TimeProvider? time = null,
        Func<string, Action, CancellationToken, IEnumerable<FileInfo>>? list = null)
    {
        _time = time ?? TimeProvider.System;
        _list = list ?? FolderFiles.AllForACount;
        _stopAfter = stopAfter;
        _keepFor = keepFor;
    }

    /// <summary>Counts still running.</summary>
    public int Running => _counts.Values.Count(c => !c.Done);

    /// <summary>The count of this folder, by the path as the client spells it. Starts it when there is none.</summary>
    public FolderCount Ask(string path)
    {
        foreach (var (key, old) in _counts)
        {
            if (old.Done && old.SinceAsked > _keepFor)
                _counts.TryRemove(new KeyValuePair<string, Count>(key, old));
        }

        var started = new Count(_time);
        var count = _counts.GetOrAdd(path, started);
        count.Asked();
        if (ReferenceEquals(count, started))
        {
            // A thread of its own: listing blocks, on a network drive for a long time
            new Thread(() => Run(path, count)) { IsBackground = true, Name = "Folder count", Priority = ThreadPriority.BelowNormal }
                .Start();
        }
        return new FolderCount(path, count.Found, count.Done, count.Error);
    }

    private void Run(string path, Count count)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_stopped.Token);
        var working = Stopwatch.StartNew();
        try
        {
            var folder = LibraryPaths.Normalize(path);
            if (!Directory.Exists(folder))
            {
                count.End(MusicFolderChecks.NotFound);
                return;
            }
            foreach (var file in _list(folder, Rest, stop.Token))
            {
                if (DirectoryScanner.IsAudioPath(file.Name))
                    count.Add();
            }
            count.End(null);
        }
        catch (OperationCanceledException)
        {
            _counts.TryRemove(new KeyValuePair<string, Count>(path, count));
        }
        catch (ArgumentException)
        {
            // Not a path at all
            count.End(MusicFolderChecks.NotFound);
        }
        catch (FolderClosedException e)
        {
            count.End(e.Message);
        }
        catch (Exception)
        {
            count.End(MusicFolderChecks.CantOpen);
        }

        void Rest()
        {
            if (count.SinceAsked > _stopAfter)
                stop.Cancel();
            stop.Token.ThrowIfCancellationRequested();
            if (working.Elapsed < PieceOfWork)
                return;
            Thread.Sleep(working.Elapsed < LongestRest ? working.Elapsed : LongestRest);
            working.Restart();
        }
    }

    public void Dispose() => _stopped.Cancel();

    /// <summary>One count. Its thread writes what it found; requests read it and say when they asked.</summary>
    private sealed class Count(TimeProvider time)
    {
        private readonly ListingCount _found = new();
        private long _askedAt = time.GetTimestamp();
        private volatile Ending? _ending;

        private sealed record Ending(string? Error);

        public int Found => _found.Value;
        public bool Done => _ending != null;
        public string? Error => _ending?.Error;
        public TimeSpan SinceAsked => time.GetElapsedTime(Volatile.Read(ref _askedAt));

        public void Asked() => Volatile.Write(ref _askedAt, time.GetTimestamp());
        public void Add() => _found.Add();
        public void End(string? error) => _ending = new Ending(error);
    }
}
