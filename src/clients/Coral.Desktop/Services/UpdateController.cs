using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Coral.Configuration;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Services;

/// <summary>What the controller needs from the app. Tests give fakes.</summary>
public sealed record UpdateControllerOptions
{
    /// <summary>Runs an action on the UI thread (the view model's changes).</summary>
    public Action<Action> Post { get; init; } = a => a();
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;
    /// <summary>The daily check (UpdateCheck.Enabled). The button works either way.</summary>
    public bool Daily { get; init; } = true;
    public TimeSpan FirstCheck { get; init; } = TimeSpan.FromMinutes(1);
    public TimeSpan Every { get; init; } = TimeSpan.FromDays(1);
    /// <summary>When Coral last checked, and saving it.</summary>
    public DateTimeOffset? LastChecked { get; init; }
    public Action<DateTimeOffset> SaveChecked { get; init; } = _ => { };
    /// <summary>
    /// The standalone server's version the new app must be able to talk to, or null when there is none to check (the
    /// built-in server ships with the app) or it isn't known.
    /// </summary>
    public Func<Task<string?>> ServerVersion { get; init; } = () => Task.FromResult<string?>(null);
    /// <summary>Restart: save where the music is, pause, and close Coral (after <see cref="IUpdater.InstallOnExit"/>).</summary>
    public Action<UpdateRelease> Restart { get; init; } = _ => { };
    /// <summary>Opens the release's page in the browser.</summary>
    public Action<string> OpenRelease { get; init; } = _ => { };
    /// <summary>The version a restart for an update expected, when this start came after one (resume.json).</summary>
    public string? Expected { get; init; }
    public Action<string> Log { get; init; } = line => Console.Error.WriteLine($"[Coral] updates: {line}");
}

/// <summary>
/// Settings › Updates: checks when asked and once a day, downloads after a click, installs at a restart the user asks
/// for. One loop owns the state (fed by a channel, no locks); the view model only shows it.
/// </summary>
public sealed class UpdateController : IAsyncDisposable
{
    private abstract record Message;
    private sealed record CheckNow(bool User, bool ThenDownload = false) : Message;
    private sealed record DownloadNow : Message;
    private sealed record CancelDownload : Message;
    private sealed record RestartNow : Message;
    private sealed record OpenPage : Message;
    private sealed record Downloaded(int Run, Exception? Error) : Message;
    private sealed record Flush(TaskCompletionSource Done) : Message;

    private readonly UpdatesViewModel _view;
    private readonly IUpdater _updater;
    private readonly UpdateControllerOptions _options;
    private readonly Channel<Message> _messages = Channel.CreateUnbounded<Message>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private readonly Task _daily;

    // Owned by the loop.
    private UpdateState _state;
    private UpdateRelease? _release;
    private DateTimeOffset? _checked;
    private CancellationTokenSource? _download;
    private int _downloadRun;

    public UpdateController(UpdatesViewModel view, IUpdater updater, UpdateControllerOptions? options = null)
    {
        _view = view;
        _updater = updater;
        _options = options ?? new UpdateControllerOptions();
        _checked = _options.LastChecked;
        _view.Act = Pill;
        var off = updater.OffReason;
        if (off is not null) _options.Log($"off: {off}");
        else _options.Log(_options.Daily ? "on, and checks once a day" : "on; the daily check is off (UpdateCheck.Enabled)");
        _state = off is not null ? UpdateState.Off
            : _options.Expected is { } expected && expected != updater.Current ? UpdateState.NotInstalled
            : UpdateState.Idle;
        if (_state == UpdateState.NotInstalled) _options.Log($"the update to {_options.Expected} didn't install; this is {updater.Current}");
        Show(_state, next: _state == UpdateState.NotInstalled ? _options.Expected : null);
        _loop = Task.Run(Loop);
        _daily = off is null && _options.Daily ? Task.Run(Daily) : Task.CompletedTask;
    }

    /// <summary>The card's pill, by what it shows.</summary>
    public void Pill()
    {
        Message? m = _view.State switch
        {
            UpdateState.Idle or UpdateState.UpToDate or UpdateState.CheckFailed => new CheckNow(User: true),
            UpdateState.Available or UpdateState.DownloadStopped or UpdateState.Damaged or UpdateState.NoSpace => new DownloadNow(),
            UpdateState.NotInstalled => new CheckNow(User: true, ThenDownload: true),
            UpdateState.Downloading => new CancelDownload(),
            UpdateState.Ready => new RestartNow(),
            UpdateState.CantUpdateHere => new OpenPage(),
            _ => null,
        };
        if (m is not null) _messages.Writer.TryWrite(m);
    }

    /// <summary>For tests and the hidden --update-from: check now, as the button does.</summary>
    public void Check() => _messages.Writer.TryWrite(new CheckNow(User: true));

    private async Task Daily()
    {
        try
        {
            var since = _checked is { } c ? _options.Now() - c : TimeSpan.MaxValue;
            var first = since >= _options.Every ? _options.FirstCheck : _options.Every - since;
            await Task.Delay(first < _options.FirstCheck ? _options.FirstCheck : first, _stop.Token);
            while (true)
            {
                _messages.Writer.TryWrite(new CheckNow(User: false));
                await Task.Delay(_options.Every, _stop.Token);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task Loop()
    {
        try
        {
            await foreach (var m in _messages.Reader.ReadAllAsync(_stop.Token))
            {
                try
                {
                    await Handle(m);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    _options.Log($"unexpected: {e}");
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task Handle(Message m)
    {
        switch (m)
        {
            case CheckNow c:
                await CheckRelease(c.User);
                if (c.ThenDownload && _state == UpdateState.Available) StartDownload();
                break;
            case DownloadNow when _release is not null:
                StartDownload();
                break;
            case DownloadNow:
                await CheckRelease(user: true);
                if (_state == UpdateState.Available) StartDownload();
                break;
            case CancelDownload:
                _download?.Cancel();
                break;
            case Downloaded d when d.Run == _downloadRun:
                Finished(d.Error);
                break;
            case RestartNow when _state == UpdateState.Ready && _release is { } r:
                _options.Log($"restarting to install {r.Version}");
                try
                {
                    _updater.InstallOnExit();
                }
                catch (Exception e)
                {
                    _options.Log($"the update didn't start: {e.Message}");
                    Show(UpdateState.NotInstalled, r.Version);
                    break;
                }
                _options.Restart(r);
                break;
            case Flush f:
                f.Done.TrySetResult();
                break;
            case OpenPage when _release is { } r:
                _options.OpenRelease(ReleasePage(r.Version));
                break;
        }
    }

    public static string ReleasePage(string version) => $"https://github.com/GOATS2K/Coral/releases/tag/v{version}";

    private async Task CheckRelease(bool user)
    {
        if (_state is UpdateState.Off or UpdateState.Downloading or UpdateState.Ready) return;
        if (user) Show(UpdateState.Checking);
        UpdateRelease? release;
        try
        {
            release = await _updater.Check(_stop.Token);
        }
        catch (Exception e) when (e is not OperationCanceledException || !_stop.IsCancellationRequested)
        {
            _options.Log($"couldn't check: {e.Message}");
            // The daily check stays quiet: what the card showed stays.
            if (user) Show(UpdateState.CheckFailed);
            return;
        }
        _checked = _options.Now();
        _options.SaveChecked(_checked.Value);
        _release = release;
        if (release is null)
        {
            _options.Log($"{_updater.Current} is up to date");
            if (user || _state is UpdateState.Idle or UpdateState.UpToDate) Show(user ? UpdateState.UpToDate : UpdateState.Idle);
            return;
        }
        _options.Log($"{release.Version} is available ({release.Size} bytes)");
        Show(await StateFor(release), release.Version);
    }

    /// <summary>Available, or why it can't be installed here.</summary>
    private async Task<UpdateState> StateFor(UpdateRelease release)
    {
        if (await ServerTooOld(release)) return UpdateState.NeedsNewerServer;
        _place = _updater.Place();
        return _place == UpdatePlace.Writable ? UpdateState.Available : UpdateState.CantUpdateHere;
    }

    private UpdatePlace _place;

    /// <summary>The new app works with the server when the server's major is the same and its minor is as high.</summary>
    private async Task<bool> ServerTooOld(UpdateRelease release)
    {
        string? server;
        try
        {
            server = await _options.ServerVersion();
        }
        catch (Exception e)
        {
            _options.Log($"couldn't read the server's version: {e.Message}");
            server = null;
        }
        return server is not null && CoralVersion.TryParse(server, out var s) && CoralVersion.TryParse(release.Version, out var app)
               && !s.Supports(app);
    }

    private void StartDownload()
    {
        if (_release is not { } release || _state is UpdateState.Downloading or UpdateState.Ready) return;
        if (_updater.Place() is not UpdatePlace.Writable and var place)
        {
            _place = place;
            Show(UpdateState.CantUpdateHere, release.Version);
            return;
        }
        // The download and its unpacking.
        if (_updater.FreeBytes() is { } free && free < 2 * release.Size)
        {
            _options.Log($"not enough space: {free} bytes free, {2 * release.Size} needed");
            Show(UpdateState.NoSpace, release.Version);
            return;
        }
        var run = ++_downloadRun;
        _download?.Dispose();
        _download = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var token = _download.Token;
        Show(UpdateState.Downloading, release.Version, fraction: 0);
        Task.Run(async () =>
        {
            Exception? error = null;
            try
            {
                await _updater.Download(p => Progress(run, release, p), token);
            }
            catch (Exception e)
            {
                error = e;
            }
            _messages.Writer.TryWrite(new Downloaded(run, error));
        }).Forget();
    }

    private void Progress(int run, UpdateRelease release, int percent) => _options.Post(() =>
    {
        if (run != Volatile.Read(ref _downloadRun) || _view.State != UpdateState.Downloading) return;
        _view.Fraction = percent / 100.0;
        _view.Line = UpdateText.Downloading(percent, release.Size);
    });

    private void Finished(Exception? error)
    {
        var version = _release?.Version;
        switch (error)
        {
            case null:
                _options.Log($"{version} is downloaded and checked");
                Show(UpdateState.Ready, version);
                break;
            case OperationCanceledException:
                _options.Log("the download was cancelled");
                Show(UpdateState.Available, version);
                break;
            case UpdateDownloadException { Failure: var failure } e:
                _options.Log($"the download failed ({failure}): {e.Message}");
                Show(failure switch
                {
                    DownloadFailure.Damaged => UpdateState.Damaged,
                    DownloadFailure.NoSpace => UpdateState.NoSpace,
                    _ => UpdateState.DownloadStopped,
                }, version);
                break;
            default:
                _options.Log($"the download failed: {error}");
                Show(UpdateState.DownloadStopped, version);
                break;
        }
    }

    /// <summary>Puts a state on the card, with its line.</summary>
    private void Show(UpdateState state, string? next = null, double fraction = 0)
    {
        _state = state;
        var release = _release;
        var line = UpdateText.Line(state, _checked, _options.Now(), release, next, _place);
        var notes = release is not null && release.Version == next ? UpdateText.Notes(release.Notes, UpdateText.ThisSystem) : [];
        _options.Post(() =>
        {
            _view.Current = _updater.Current;
            _view.Next = next;
            _view.Line = line;
            _view.Notes = notes;
            _view.Fraction = fraction;
            _view.State = state;
        });
    }

    /// <summary>Completes once the loop has handled everything sent before it (tests).</summary>
    internal Task Settled()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _messages.Writer.TryWrite(new Flush(done));
        return done.Task;
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _messages.Writer.TryComplete();
        try
        {
            await Task.WhenAll(_loop, _daily);
        }
        catch (OperationCanceledException) { }
        _download?.Dispose();
        _stop.Dispose();
    }
}

/// <summary>Release notes as the card's list.</summary>
internal static partial class ReleaseNotes
{
    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")]
    internal static partial Regex Link();

    // GitHub's generated notes: "* Title by @someone in https://github.com/…/pull/12".
    [GeneratedRegex(@"\s+by @[\w-]+(\[bot\])?\s+in\s+https?://\S+$")]
    internal static partial Regex ByIn();

    [GeneratedRegex(@"\s+in\s+https?://\S+$")]
    internal static partial Regex In();

    /// <summary>A heading that Coral shows: "Features", "Bug fixes" or "What's new" (any level, either apostrophe).</summary>
    [GeneratedRegex(@"^#{1,6}\s+(Features|Bug fixes|What[’']s new)\s*$", RegexOptions.IgnoreCase)]
    internal static partial Regex Section();

    /// <summary>The system an item is for: "Windows: Added …" (docs/releases/README.md).</summary>
    [GeneratedRegex(@"^(Windows|Mac|Linux):\s+")]
    internal static partial Regex System();

    /// <summary>*italic* and _italic_.</summary>
    [GeneratedRegex(@"(?<![\w*])[*_]([^*_]+)[*_](?![\w*])")]
    internal static partial Regex Emphasis();
}
