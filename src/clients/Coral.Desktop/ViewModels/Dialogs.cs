using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// New playlist / Rename playlist: a 420px dialog with a 72px tile (note glyph, or the playlist's mosaic) next to
/// the "Playlist name" field. The primary button stays disabled until the name has text.
/// </summary>
public sealed partial class PlaylistNameDialog(string title, string confirmLabel, string name, IReadOnlyList<Uri>? mosaic, Func<string, Task> confirm)
    : ObservableObject
{
    public string Title { get; } = title;
    public string ConfirmLabel { get; } = confirmLabel;
    public IReadOnlyList<Uri>? Mosaic { get; } = mosaic;
    public bool HasMosaic => Mosaic is { Count: > 0 };

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))] private string _name = name;
    [ObservableProperty] private string? _error;

    private bool CanConfirm() => !string.IsNullOrWhiteSpace(Name);

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task Confirm()
    {
        Error = null;
        try
        {
            await confirm(Name.Trim());
        }
        catch (CoralApiException e)
        {
            Error = e.Message;
        }
    }
}

/// <summary>
/// "Rename this computer" (from Sessions): the playlist name dialog with the name field (prefilled, focused) and the footnote.
/// An empty name restores the system default, so Save is always available. When saving fails the dialog stays open
/// and the footnote becomes the error.
/// </summary>
public sealed partial class RenameDeviceDialog(string name, Func<string?, Task> save) : ObservableObject
{
    public const string Failed = "Couldn’t rename this computer. Try again.";

    [ObservableProperty] private string _name = name;
    [ObservableProperty] private string? _error;

    [RelayCommand]
    private async Task Save()
    {
        Error = null;
        try
        {
            await save(string.IsNullOrWhiteSpace(Name) ? null : Name.Trim());
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Console.Error.WriteLine($"[Coral] rename this computer: {e.Message}");
            Error = Failed;
        }
    }
}

/// <summary>
/// libmpv couldn't be found, loaded or started. Shown on every launch where it fails, once signed in, over Home.
/// The detail box says where Coral looked, which file didn't load and why, or what libmpv said. "Show log" reveals
/// the log file and keeps the dialog open; Continue, Enter and Esc close it, and the can't-play banner carries on.
/// </summary>
public sealed partial class AudioEngineDialog(AudioEngineFailure failure, Action showLog)
{
    private const string Lead = "Coral needs libmpv to play music.";
    private const string Elsewhere = "You can browse and play on your other devices.";

    public AudioEngineFailure Failure { get; } = failure;

    public string Title => Failure.Kind switch
    {
        AudioEngineProblem.LoadFailed => "Coral can’t load libmpv",
        AudioEngineProblem.StartFailed => "Coral can’t start libmpv",
        _ => "Coral can’t find libmpv",
    };

    public string Body => Failure.Kind switch
    {
        AudioEngineProblem.LoadFailed => $"{Lead} It didn’t load, so music can’t play on this computer. {Elsewhere}",
        AudioEngineProblem.StartFailed => $"{Lead} It didn’t start, so music can’t play on this computer. {Elsewhere}",
        _ => $"Coral needs libmpv to play music on this computer. {Elsewhere}",
    };

    /// <summary>The detail box's first line (600, text colour); null when nothing said anything.</summary>
    public string? DetailHead => Failure.Kind switch
    {
        AudioEngineProblem.LoadFailed => Failure.Path ?? Failure.FileName,
        AudioEngineProblem.StartFailed => Failure.Detail is null ? null : "libmpv said",
        _ => $"Looked for {Failure.FileName} in",
    };

    public bool HasDetailHead => DetailHead is not null;

    /// <summary>The detail box's second line (secondary); null leaves the head alone.</summary>
    public string? DetailBody => Failure.Kind switch
    {
        AudioEngineProblem.LoadFailed => Reason(Failure.Reason),
        AudioEngineProblem.StartFailed => Failure.Detail ?? "It couldn’t create a player.",
        _ => Places(Failure.Searched),
    };

    public bool HasDetailBody => DetailBody is not null;

    internal static string? Reason(LoadFailureReason reason) => reason switch
    {
        LoadFailureReason.WrongProcessor => "It was built for a different processor.",
        LoadFailureReason.MissingDependency => "It’s missing a library it needs.",
        LoadFailureReason.Blocked => "The system blocked it.",
        LoadFailureReason.OlderVersion => "It’s an older version Coral can’t use.",
        _ => null,
    };

    /// <summary>"C:\Program Files\Coral and the system’s library path"; "A, B and C".</summary>
    internal static string Places(IReadOnlyList<string> searched)
    {
        var names = searched.Select(p => p.Length == 0 ? "the system’s library path" : p).ToList();
        return names.Count switch
        {
            0 => "the system’s library path",
            1 => names[0],
            _ => $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}",
        };
    }

    /// <summary>The last line: on Linux libmpv comes from the distribution's packages.</summary>
    public string Fix => FixFor(Failure, OperatingSystem.IsLinux());

    internal static string FixFor(AudioEngineFailure f, bool linux) => (linux, f.Kind) switch
    {
        (false, _) or (_, AudioEngineProblem.StartFailed) => "Reinstall Coral to fix it.",
        (_, AudioEngineProblem.LoadFailed) when f.Reason == LoadFailureReason.OlderVersion => "Update libmpv with your package manager, then reopen Coral.",
        _ => "Install libmpv with your package manager, then reopen Coral.",
    };

    /// <summary>The can't-play banner's line for the same failure.</summary>
    internal static string BannerFor(AudioEngineFailure? f, bool linux)
    {
        var kind = f?.Kind ?? AudioEngineProblem.NotFound;
        var what = kind switch
        {
            AudioEngineProblem.LoadFailed => "Coral can’t load libmpv.",
            AudioEngineProblem.StartFailed => "Coral can’t start libmpv.",
            _ => "Coral can’t find libmpv.",
        };
        if (!linux || kind == AudioEngineProblem.StartFailed) return $"{what} Reinstall Coral to fix it.";
        return kind == AudioEngineProblem.LoadFailed && f?.Reason == LoadFailureReason.OlderVersion
            ? $"{what} Update it with your package manager."
            : $"{what} Install it with your package manager.";
    }

    [RelayCommand] private void ShowLog() => showLog();
}

/// <summary>
/// Delete: "Delete &lt;name&gt;?", the iOS body, Cancel and a destructive button. A question over another dialog
/// (Discard your changes?) names its Cancel and goes back to that dialog with <paramref name="back"/>.
/// </summary>
public sealed partial class ConfirmDialog(string title, string body, string confirmLabel, Func<Task> confirm, string cancelLabel = "Cancel", object? back = null)
    : ObservableObject
{
    public string Title { get; } = title;
    public string Body { get; } = body;
    public bool HasBody => Body.Length > 0;
    public string ConfirmLabel { get; } = confirmLabel;
    public string CancelLabel { get; } = cancelLabel;

    /// <summary>The dialog that Cancel and Esc go back to, or null to close.</summary>
    public object? Back { get; } = back;

    [ObservableProperty] private string? _error;

    [RelayCommand]
    private async Task Confirm()
    {
        Error = null;
        try
        {
            await confirm();
        }
        catch (CoralApiException e)
        {
            Error = e.Message;
        }
    }
}

public sealed partial class ShellViewModel
{
    /// <summary>Sign out's question when there are downloads on this computer: signing out deletes them.</summary>
    /// <param name="bytes">What the downloads take on disk.</param>
    internal static ConfirmDialog SignOutQuestion(long bytes, Func<Task> signOut) => new("Sign out?",
        $"Signing out also removes {DownloadFormat.Size(bytes)} of downloads from {DownloadFormat.ThisComputer}.", "Sign out", signOut);

    /// <summary>Playlists' "New playlist" pill: create, then open the new playlist.</summary>
    [RelayCommand]
    private void NewPlaylist()
    {
        // Offline: greyed at .4, and a click says why.
        if (Offline)
        {
            ShowOfflineNewPlaylist();
            return;
        }
        Modal = new PlaylistNameDialog("New playlist", "Create", "", null, async name =>
        {
            var p = await Api!.CreatePlaylist(name, null);
            Modal = null;
            await LoadSidebar();
            OpenPlaylist(p.Id, p.Name);
        });
    }

    /// <summary>Add to playlist › New playlist: the tracks go into it and the toast says so.</summary>
    private async Task NewPlaylistWith(Func<Task<IReadOnlyList<SimpleTrackDto>>> tracks)
    {
        await Task.CompletedTask;
        if (Offline)
        {
            ShowOfflineNewPlaylist();
            return;
        }
        Modal = new PlaylistNameDialog("New playlist", "Create", "", null, async name =>
        {
            var list = await tracks();
            var p = await Api!.CreatePlaylist(name, list.Select(t => t.Id).ToList());
            Modal = null;
            await LoadSidebar();
            ShowToast(new ToastViewModel(list.Count > 0 ? AlbumArt(list[0].Album.Id) : null, $"Added to {p.Name}", null));
        });
    }

    private async Task OpenRename(Guid id) => await Guarded(async () =>
    {
        var p = await Api!.Playlist(id);
        Modal = new PlaylistNameDialog("Rename playlist", "Save", p.Name, Mosaic(p.Artworks), async name =>
        {
            await Api!.RenamePlaylist(id, name);
            Modal = null;
            await LoadSidebar();
            if (CurrentPage is PlaylistPageViewModel page && page.Id == id) page.Title = name;
        });
    });

    private void OpenDelete(Guid id, string name) =>
        Modal = new ConfirmDialog($"Delete {name}?", $"Deletes {name} on every device. The tracks stay in your library.", "Delete playlist", async () =>
        {
            await Api!.DeletePlaylist(id);
            Modal = null;
            await LoadSidebar();
            GoPlaylists();
        });
}
