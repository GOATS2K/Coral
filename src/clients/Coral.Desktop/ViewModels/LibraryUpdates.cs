using Coral.Desktop.Playback;

namespace Coral.Desktop.ViewModels;

/// <summary>The library changed on the server (new tags, new files): the open page shows it, in place.</summary>
public sealed partial class ShellViewModel
{
    private ILibraryHub? _library;
    private CancellationTokenSource _libraryStop = new();

    /// <summary>Goes up with each change of the library. A page loaded under an older one loads again when it shows.</summary>
    internal int LibraryVersion { get; private set; }

    /// <summary>The time, for how fresh a page is; tests set it.</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    internal async Task ListenToLibrary(ILibraryHub hub)
    {
        var ui = SynchronizationContext.Current;
        await StopListening();
        _library = hub;
        var stop = _libraryStop = new CancellationTokenSource();
        try
        {
            await hub.Start(() =>
            {
                if (ui is null) Changed();
                else ui.Post(_ => Changed(), null);
            }, stop.Token);
        }
        catch (OperationCanceledException)
        {
        }

        void Changed()
        {
            if (!stop.IsCancellationRequested) LibraryChanged();
        }
    }

    private async Task StopListening()
    {
        await _libraryStop.CancelAsync();
        if (_library is not { } hub) return;
        _library = null;
        await hub.DisposeAsync();
    }

    /// <summary>A scan saved its changes: the open page and the sidebar show them now, other pages when they show again.</summary>
    internal void LibraryChanged()
    {
        if (Api is null) return;
        LibraryVersion++;
        if (Offline) return;
        _ = CurrentPage?.EnsureLoaded();
        _ = LoadSidebar();
    }

    /// <summary>Back at the window after some time: the open page asks again, for whatever changed unheard.</summary>
    public void WindowFocused()
    {
        if (CurrentPage is not { ShowsLibrary: true, IsFresh: false } page) return;
        _ = page.Refresh();
    }
}
