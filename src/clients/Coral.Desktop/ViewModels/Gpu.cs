using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>The NVIDIA GPU files' text, as Coral.Web's lib/gpu.ts writes it.</summary>
public static class GpuText
{
    public const string Footer = "Analysis is about 2 times faster on the GPU. The files come from NVIDIA and Microsoft.";

    /// <summary>"1.8 GB", "620 MB": one decimal below 10.</summary>
    public static string Bytes(long n)
    {
        var gb = n >= 1_000_000_000;
        var v = gb ? n / 1e9 : n / 1e6;
        var unit = gb ? "GB" : "MB";
        return $"{v.ToString(v < 10 ? "#,0.#" : "#,0", CultureInfo.InvariantCulture)} {unit}";
    }

    /// <summary>"41% · 352 MB of 839 MB"</summary>
    public static string DownloadLine(GpuDownloadDto d) =>
        $"{(int)Math.Floor(100.0 * d.DoneBytes / Math.Max(1, d.TotalBytes))}% · {Bytes(d.DoneBytes)} of {Bytes(d.TotalBytes)}";

    public static double Fraction(GpuDownloadDto d) => Math.Clamp((double)d.DoneBytes / Math.Max(1, d.TotalBytes), 0, 1);

    /// <summary>The archive being downloaded; before the first progress, the first archive at 0.</summary>
    public static GpuDownloadDto? Current(GpuStatusDto s) => s.Download ?? (s.Files.Count > 0
        ? new GpuDownloadDto { Item = s.Files[0].Title, Index = 1, Count = s.Files.Count, DoneBytes = 0, TotalBytes = s.Files[0].Bytes }
        : null);

    public static string Failed(GpuFailureDto? reason) => reason switch
    {
        GpuFailureDto.Checksum => "The files were damaged. Try again.",
        GpuFailureDto.Space => "The server is out of space.",
        _ => "The download stopped. Try again.",
    };

    /// <summary>The Sound analysis card's line under the GPU's name.</summary>
    public static string Line(GpuStatusDto s) => s.State switch
    {
        GpuStateDto.DriverTooOld => $"Update the NVIDIA driver to version {s.MinDriver} or newer.",
        GpuStateDto.Available => $"Download {Bytes(s.DownloadBytes)} of files to use it.",
        GpuStateDto.Downloading => Current(s) is { } d ? $"{DownloadLine(d)} · File {d.Index} of {d.Count}" : "",
        GpuStateDto.RestartNeeded => "Restart Coral to use it.",
        GpuStateDto.InUse => "Analysis runs on this GPU.",
        GpuStateDto.NotUsed => "Coral can’t use this GPU. Analysis runs on the CPU.",
        GpuStateDto.Failed => Failed(s.Reason),
        GpuStateDto.RemoveRestart => "Restart Coral to remove the files.",
        _ => "",
    };

    /// <summary>The card's pill, or null for none.</summary>
    public static string? Pill(GpuStateDto state) => state switch
    {
        GpuStateDto.Available => "Download",
        GpuStateDto.Failed => "Try again",
        GpuStateDto.Downloading => "Cancel",
        GpuStateDto.RestartNeeded or GpuStateDto.InUse or GpuStateDto.NotUsed => "Remove",
        _ => null,
    };

    public static bool HasFooter(GpuStateDto state) => state is GpuStateDto.Available or GpuStateDto.Failed or GpuStateDto.Downloading;
}

/// <summary>A row of Files to download: the title and size, what it does, then "Owner · source".</summary>
public sealed record GpuFileRow(string Title, string Size, string Does, string From)
{
    public static IReadOnlyList<GpuFileRow> Of(IReadOnlyList<GpuFileDto> files) =>
        files.Select(f => new GpuFileRow(f.Title, GpuText.Bytes(f.Bytes), f.Does, $"{f.Owner} · {f.Source}")).ToList();
}

/// <summary>The Downloading lines: "Downloading: cuBLAS", the bar, "41% · 352 MB of 839 MB" and "File 3 of 5".</summary>
public sealed record GpuProgress(string Item, double Fraction, string Line, string FileLine)
{
    public static GpuProgress? Of(GpuStatusDto? s) => s is null || GpuText.Current(s) is not { } d ? null
        : new GpuProgress($"Downloading: {d.Item}", GpuText.Fraction(d), GpuText.DownloadLine(d), $"File {d.Index} of {d.Count}");
}

/// <summary>
/// "Files to download", from Sound analysis' Download: the files, Cancel / Download. Esc and the scrim close it as
/// Cancel.
/// </summary>
public sealed partial class GpuFilesDialog(IReadOnlyList<GpuFileDto> files, Func<Task> download) : ObservableObject
{
    public IReadOnlyList<GpuFileRow> Files { get; } = GpuFileRow.Of(files);

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(DownloadCommand))] private bool _busy;

    private bool CanDownload() => !Busy;

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private async Task Download()
    {
        // Can't fail: Act shows its own failure.
        Busy = true;
        try
        {
            await download();
        }
        finally
        {
            Busy = false;
        }
    }
}

/// <summary>
/// Settings › Sound analysis › GPU (admins): the GPU's name, its state's line and pill. Hidden when the server has no
/// NVIDIA GPU the files can use, and for non-admins. It reads the status every second while the files download.
/// </summary>
public sealed partial class GpuGroupViewModel(ShellViewModel shell, Func<bool> isOpen) : ObservableObject
{
    /// <summary>How often the status is read while it downloads; tests make it short.</summary>
    internal static TimeSpan PollEvery { get; set; } = TimeSpan.FromSeconds(1);

    [ObservableProperty] private GpuStatusDto? _status;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(PillCommand))] private bool _busy;
    private bool _watching;

    public bool IsVisible => Status is { State: not GpuStateDto.None };
    public string Name => Status?.Gpu ?? "";
    public bool InUse => Status?.State == GpuStateDto.InUse;
    public string Line => Status is { } s ? GpuText.Line(s) : "";
    public bool IsFailed => Status?.State == GpuStateDto.Failed;
    public bool IsDownloading => Status?.State == GpuStateDto.Downloading;
    public GpuProgress? Progress => IsDownloading ? GpuProgress.Of(Status) : null;
    // A Mac's own GPU needs no files: nothing to download or remove.
    public string? PillLabel => Status is { BuiltIn: false } s ? GpuText.Pill(s.State) : null;
    public bool HasPill => PillLabel is not null;
    public bool HasFooter => Status is { } s && GpuText.HasFooter(s.State);

    partial void OnStatusChanged(GpuStatusDto? value)
    {
        foreach (var name in new[] { nameof(IsVisible), nameof(Name), nameof(InUse), nameof(Line), nameof(IsFailed), nameof(IsDownloading),
                     nameof(Progress), nameof(PillLabel), nameof(HasPill), nameof(HasFooter) })
            OnPropertyChanged(name);
        if (value?.State == GpuStateDto.Downloading && !_watching) Watch().Forget();
    }

    public async Task Load()
    {
        if (!shell.IsAdmin || shell.Api is not { } api) return;
        try
        {
            Status = await api.Gpu();
        }
        catch (CoralApiException e) when (e.Status == System.Net.HttpStatusCode.Forbidden)
        {
            // Not a failure: only admins see the GPU.
            Status = null;
        }
        catch (Exception e)
        {
            shell.Failed(e);
        }
    }

    private async Task Watch()
    {
        _watching = true;
        try
        {
            while (isOpen() && Status?.State == GpuStateDto.Downloading && shell.Api is { } api)
            {
                await Task.Delay(PollEvery);
                if (!isOpen()) break;
                Status = await api.Gpu();
            }
        }
        catch (CoralApiException e)
        {
            shell.Failed(e);
        }
        finally
        {
            _watching = false;
        }
    }

    private bool CanPill() => !Busy;

    // Can't fail: Act goes through Guarded, and the dialogs show their own failure.
    [RelayCommand(CanExecute = nameof(CanPill))]
    private async Task Pill()
    {
        if (Status is not { } s || shell.Api is not { } api) return;
        switch (s.State)
        {
            case GpuStateDto.Available:
                GpuFilesDialog? dialog = null;
                dialog = new GpuFilesDialog(s.Files, async () =>
                {
                    await Act(api.StartGpuDownload, starts: true);
                    if (shell.Modal == dialog) shell.Modal = null;
                });
                shell.Modal = dialog;
                break;
            case GpuStateDto.Failed:
                await Act(api.StartGpuDownload, starts: true);
                break;
            case GpuStateDto.Downloading:
                await Act(api.CancelGpuDownload);
                break;
            case GpuStateDto.RestartNeeded or GpuStateDto.InUse or GpuStateDto.NotUsed:
                shell.Modal = new ConfirmDialog("Remove the files?", "Analysis runs on the CPU after Coral restarts.", "Remove", async () =>
                {
                    await api.RemoveGpuFiles();
                    shell.Modal = null;
                    await Load();
                });
                break;
        }
    }

    /// <summary>Runs a call, then reads the status again.</summary>
    private async Task Act(Func<CancellationToken, Task> call, bool starts = false)
    {
        Busy = true;
        await shell.Guarded(async () =>
        {
            await call(default);
            // Downloading at once, before the server has its first progress.
            if (starts && Status is { } s) Status = s with { State = GpuStateDto.Downloading, Download = null };
        });
        Busy = false;
        await Load();
    }
}

/// <summary>What the offer draws.</summary>
public enum GpuOfferView { Offer, Files, Downloading, Restart, Gone, Failed }

/// <summary>Where the offer starts: the question, or following a download that already runs or waits for the restart.</summary>
public enum GpuOfferStart { Offer, Watch }

/// <summary>The offer's waits; tests make them short.</summary>
public sealed record GpuOfferTimings(TimeSpan Poll, TimeSpan RestartPoll, TimeSpan RestartWait)
{
    public static GpuOfferTimings Default { get; } = new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60));
}

/// <summary>Who shows the offer: told while the server restarts, so the app holds its offline state.</summary>
public interface IServerRestartHost
{
    void RestartStarted();

    /// <summary>The server answered again (<paramref name="back"/>), or the wait ran out.</summary>
    void RestartEnded(bool back);

    /// <summary>The server runs inside this app, so the app is what restarts (<see cref="RestartApp"/>).</summary>
    bool ServerIsInThisApp { get; }

    /// <summary>Closes Coral and starts it again. False when it can't: nothing closes, and the user has to.</summary>
    bool RestartApp();
}

/// <summary>
/// The GPU offer, asked after a music folder is added while its scan waits (the add answered <c>gpuOffer</c>), as on
/// Coral.Web. Yes shows the files, Download fetches them with progress, then the server restarts once and the scan
/// runs on the GPU. No, Cancel or a failed download let the scan run on the CPU, and the server doesn't ask again.
/// Only its buttons answer it: Esc and the scrim do nothing. It needs only the API, so any screen can open it.
/// </summary>
public sealed partial class GpuOfferDialog : ObservableObject
{
    private enum Step { Offer, Files, Watch, Restarting, Gone, Failed, Done }

    private readonly ICoralApi _api;
    private readonly Action _close;
    private readonly IServerRestartHost? _host;
    private readonly GpuOfferTimings _timings;
    private Step _step;
    private bool _closed;
    private int _watch;

    public GpuOfferDialog(ICoralApi api, long downloadBytes, GpuOfferStart start, Action close, IServerRestartHost? host = null,
        GpuOfferTimings? timings = null)
    {
        _api = api;
        _close = close;
        _host = host;
        _timings = timings ?? GpuOfferTimings.Default;
        Body = $"Coral can scan your library faster with your GPU. This needs {GpuText.Bytes(downloadBytes)} of space. Coral must restart once.";
        _step = start == GpuOfferStart.Offer ? Step.Offer : Step.Watch;
        Begin().Forget();
    }

    /// <summary>"Use your GPU?"'s body, with the pinned download size.</summary>
    public string Body { get; }

    [ObservableProperty] private GpuStatusDto? _status;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(YesCommand), nameof(NoCommand), nameof(DownloadCommand), nameof(CancelFilesCommand),
        nameof(CancelDownloadCommand), nameof(RestartCommand))]
    private bool _busy;

    public bool IsClosed => _closed;

    public GpuOfferView View => _step switch
    {
        Step.Offer => GpuOfferView.Offer,
        Step.Files => GpuOfferView.Files,
        Step.Restarting => GpuOfferView.Restart,
        Step.Watch when Status?.State == GpuStateDto.RestartNeeded => GpuOfferView.Restart,
        Step.Gone => GpuOfferView.Gone,
        Step.Failed => GpuOfferView.Failed,
        _ when Status?.State == GpuStateDto.Failed => GpuOfferView.Failed,
        _ => GpuOfferView.Downloading,
    };

    public bool IsOffer => View == GpuOfferView.Offer;
    public bool IsFiles => View == GpuOfferView.Files;
    public bool IsDownloading => View == GpuOfferView.Downloading;
    public bool IsRestart => View == GpuOfferView.Restart;
    public bool IsGone => View == GpuOfferView.Gone;
    public bool IsFailed => View == GpuOfferView.Failed;

    /// <summary>The 520px dialog: Files to download and the download.</summary>
    public bool IsWide => IsFiles || IsDownloading;

    public bool IsRestarting => _step == Step.Restarting;
    public string RestartBody => IsRestarting ? "Coral is restarting. The scan starts after that." : "The download is done. Restart Coral to start the scan.";

    public IReadOnlyList<GpuFileRow> Files => GpuFileRow.Of(Status?.Files ?? []);
    public GpuProgress? Progress => GpuProgress.Of(Status);

    partial void OnStatusChanged(GpuStatusDto? value)
    {
        Changed();
        // Cancelled in Settings meanwhile: the server let the scan run.
        if (_step == Step.Watch && value is { State: not (GpuStateDto.Downloading or GpuStateDto.RestartNeeded or GpuStateDto.Failed) }) Close();
    }

    private void Changed()
    {
        foreach (var name in new[] { nameof(View), nameof(IsOffer), nameof(IsFiles), nameof(IsDownloading), nameof(IsRestart), nameof(IsGone),
                     nameof(IsFailed), nameof(IsWide), nameof(IsRestarting), nameof(RestartBody), nameof(Files), nameof(Progress) })
            OnPropertyChanged(name);
        DownloadCommand.NotifyCanExecuteChanged();
        RestartCommand.NotifyCanExecuteChanged();
    }

    private void Go(Step step)
    {
        if (_closed) return;
        _step = step;
        Changed();
        if (step == Step.Watch) Watch(++_watch).Forget();
        else if (step == Step.Restarting) WaitForRestart(++_watch).Forget();
        else _watch++;
    }

    private async Task Begin()
    {
        try
        {
            Status = await _api.Gpu();
        }
        catch (Exception e)
        {
            Guard.Log("gpu offer", e);
        }
        if (_step == Step.Watch) Watch(++_watch).Forget();
    }

    /// <summary>While it downloads, the status every second; it stops at the restart, a failure or any other step.</summary>
    private async Task Watch(int watch)
    {
        while (!_closed && watch == _watch && Status?.State is null or GpuStateDto.Downloading)
        {
            await Task.Delay(_timings.Poll);
            if (_closed || watch != _watch) return;
            try
            {
                Status = await _api.Gpu();
            }
            catch (Exception e)
            {
                Guard.Log("gpu offer", e);
            }
        }
    }

    /// <summary>Restart: waits until the server answers again from a new start, else says to start it again.</summary>
    private async Task WaitForRestart(int watch)
    {
        var sawDown = false;
        var started = Stopwatch.StartNew();
        while (!_closed && watch == _watch)
        {
            await Task.Delay(_timings.RestartPoll);
            if (_closed || watch != _watch) return;
            var status = await Probe();
            if (_closed || watch != _watch) return;
            if (status is null) sawDown = true;
            else if (sawDown || status.State != GpuStateDto.RestartNeeded)
            {
                Console.Error.WriteLine("[Coral] gpu offer: the server is back");
                _host?.RestartEnded(back: true);
                Close();
                return;
            }
            if (started.Elapsed > _timings.RestartWait)
            {
                Console.Error.WriteLine("[Coral] gpu offer: the server didn't come back");
                _host?.RestartEnded(back: false);
                Go(Step.Gone);
                return;
            }
        }
    }

    /// <summary>
    /// Runs an answer. A failure keeps a download that runs or waits for the restart (started elsewhere, or its answer
    /// was lost); else the scans run on the CPU, as the failed step says.
    /// </summary>
    private async Task Run(Func<Task> action, Step? next = null)
    {
        Busy = true;
        try
        {
            await action();
            if (next is { } n) Go(n);
        }
        catch (Exception e)
        {
            Guard.Log("gpu offer", e);
            var now = await Probe();
            if (now?.State is GpuStateDto.Downloading or GpuStateDto.RestartNeeded)
            {
                Status = now;
                Go(Step.Watch);
                return;
            }
            try
            {
                await _api.DeclineGpuOffer();
            }
            catch (Exception e2)
            {
                Guard.Log("gpu offer: decline after a failure", e2);
            }
            Go(Step.Failed);
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>The status, or null for no answer. Nothing it meets ends the restart wait early.</summary>
    private async Task<GpuStatusDto?> Probe()
    {
        try
        {
            return await _api.ProbeGpu();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] gpu offer: probe: {(e is CoralApiException ? e.Message : e)}");
            return null;
        }
    }

    private bool CanAct() => !Busy;
    private bool CanDownload() => !Busy && Status is not null;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void Yes() => Go(Step.Files);

    // Can't fail: Run logs every error and shows the failed step.
    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task No() => await Decline();

    // Can't fail: Run logs every error and shows the failed step.
    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task CancelFiles() => await Decline();

    /// <summary>No and Cancel close the offer, also when the answer failed (the server then lets the scans run).</summary>
    private async Task Decline()
    {
        await Run(() => _api.DeclineGpuOffer());
        Close();
    }

    // Can't fail: Run logs every error and shows the failed step.
    [RelayCommand(CanExecute = nameof(CanDownload))]
    private async Task Download() => await Run(async () =>
    {
        await _api.StartGpuDownload();
        if (Status is { } s) Status = s with { State = GpuStateDto.Downloading, Download = null };
    }, Step.Watch);

    // Can't fail: Run logs every error and shows the failed step.
    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task CancelDownload()
    {
        await Run(async () =>
        {
            await _api.CancelGpuDownload();
            await _api.DeclineGpuOffer();
        });
        Close();
    }

    private bool CanRestart() => !Busy && _step != Step.Restarting;

    // Can't fail: Attempt and Run log every error, and a step says what to do.
    [RelayCommand(CanExecute = nameof(CanRestart))]
    private async Task Restart()
    {
        if (_host is { ServerIsInThisApp: true })
        {
            // No wait for an answer: Coral closes, and the next start runs the held scans.
            var restarts = false;
            Guard.Attempt(() => restarts = _host.RestartApp(), "restart Coral");
            _step = restarts ? Step.Restarting : Step.Gone;
            _watch++;
            Changed();
            return;
        }
        _host?.RestartStarted();
        await Run(() => _api.RestartServer(), Step.Restarting);
        if (_step != Step.Restarting && _step != Step.Done) _host?.RestartEnded(back: false);
    }

    /// <summary>OK on Gone and Failed.</summary>
    [RelayCommand]
    private void Ok() => Close();

    /// <summary>Enter: the step's primary button.</summary>
    public void Confirm()
    {
        switch (View)
        {
            case GpuOfferView.Offer when YesCommand.CanExecute(null): YesCommand.Execute(null); break;
            case GpuOfferView.Files when DownloadCommand.CanExecute(null): DownloadCommand.Execute(null); break;
            case GpuOfferView.Restart when !IsRestarting && RestartCommand.CanExecute(null): RestartCommand.Execute(null); break;
            case GpuOfferView.Gone or GpuOfferView.Failed: Close(); break;
        }
    }

    /// <summary>Sign out: its waits stop, and it answers nothing.</summary>
    internal void Stop()
    {
        _closed = true;
        _watch++;
    }

    private void Close()
    {
        if (_closed) return;
        _closed = true;
        _step = Step.Done;
        _watch++;
        _close();
    }
}

/// <summary>An offer that waits for another dialog to close.</summary>
public sealed record PendingGpuOffer(long Bytes, GpuOfferStart Start, Action? Closed);

public sealed partial class ShellViewModel : IServerRestartHost
{
    /// <summary>
    /// The GPU offer restarts the server (often another computer). Meanwhile the app keeps its online look: no offline
    /// card or pill, and the dialog stays.
    /// </summary>
    public bool ServerRestarting { get; private set; }

    private bool _heldOfferClosed;
    private PendingGpuOffer? _pendingOffer;

    /// <summary>Closes Coral and starts it again (App.axaml.cs); false when this copy can't.</summary>
    internal Func<bool>? RestartApp { get; set; }

    bool IServerRestartHost.ServerIsInThisApp => OnThisComputer;

    bool IServerRestartHost.RestartApp()
    {
        Console.Error.WriteLine("[Coral] Coral restarts for the GPU files");
        return RestartApp?.Invoke() ?? false;
    }

    void IServerRestartHost.RestartStarted()
    {
        Console.Error.WriteLine("[Coral] the server restarts for the GPU files");
        ServerRestarting = true;
    }

    void IServerRestartHost.RestartEnded(bool back)
    {
        ServerRestarting = false;
        if (!back) return;
        // What failed to load while it was away loads again.
        if (Offline) Online();
        else if (CurrentPage is { Error: not null } page) page.Reload().Forget();
    }

    /// <summary>The waits the offer uses; tests make them short.</summary>
    internal GpuOfferTimings? GpuOfferTimings { get; set; }

    /// <summary>
    /// Opens the GPU offer (after a folder is added, or while scans wait). Another dialog open at the time goes first:
    /// the offer opens when it closes. <paramref name="closed"/> runs when the offer closes.
    /// </summary>
    public void OpenGpuOffer(long downloadBytes, GpuOfferStart start, Action? closed = null)
    {
        if (Api is not { } api || Modal is GpuOfferDialog) return;
        if (Modal is not null)
        {
            _pendingOffer = new PendingGpuOffer(downloadBytes, start, closed);
            return;
        }
        GpuOfferDialog? dialog = null;
        dialog = new GpuOfferDialog(api, downloadBytes, start, () =>
        {
            ServerRestarting = false;
            if (Modal == dialog) Modal = null;
            closed?.Invoke();
        }, this, GpuOfferTimings);
        Modal = dialog;
    }

    /// <summary>Sign out: the offer and its waits end; the next user starts fresh.</summary>
    private void ForgetGpuOffer()
    {
        (Modal as GpuOfferDialog)?.Stop();
        _pendingOffer = null;
        _heldOfferClosed = false;
        ServerRestarting = false;
    }

    partial void OnModalChanged(object? oldValue, object? newValue) => (oldValue as AddMusicWizard)?.Close();

    partial void OnModalChanged(object? value)
    {
        if (value is not null) return;
        if (_pendingOffer is { } p)
        {
            _pendingOffer = null;
            OpenGpuOffer(p.Bytes, p.Start, p.Closed);
        }
        else if (_addMusicWaits)
        {
            _addMusicWaits = false;
            OpenAddMusic();
        }
    }

    /// <summary>
    /// For admins, after sign-in: while folders' scans wait for the GPU answer, the offer opens at the step the server
    /// is at. Closed by hand, it stays closed until no scan waits.
    /// </summary>
    public async Task CheckHeldScans()
    {
        if (!IsAdmin || Api is not { } api || Modal is GpuOfferDialog) return;
        GpuStatusDto s;
        try
        {
            s = await api.Gpu();
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] gpu: {e.Message}");
            return;
        }
        if (s.HeldScans == 0)
        {
            _heldOfferClosed = false;
            return;
        }
        if (_heldOfferClosed || Api != api) return;
        GpuOfferStart? start = s.State switch
        {
            GpuStateDto.Available => GpuOfferStart.Offer,
            GpuStateDto.Downloading or GpuStateDto.RestartNeeded => GpuOfferStart.Watch,
            _ => null,
        };
        if (start is not { } st) return;
        OpenGpuOffer(s.DownloadBytes, st, () =>
        {
            _heldOfferClosed = true;
            if (CurrentPage is MusicFoldersPageViewModel folders) folders.Reload().Forget();
        });
    }
}
