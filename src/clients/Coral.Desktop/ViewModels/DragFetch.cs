using CommunityToolkit.Mvvm.ComponentModel;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>The files of dragged tracks on their way from the server: what the chip outside the window shows.</summary>
public sealed partial class DragFetch(DraggedTracks dragged) : ObservableObject
{
    public string Text { get; } = dragged.Text;
    public Uri? Cover { get; } = dragged.Cover;
    public string Status { get; } = dragged.Count == 1 ? "Getting file" : $"Getting {dragged.Count} files";
    public string Ready { get; } = dragged.Count == 1 ? "Ready. Drag it again." : "Ready. Drag them again.";

    /// <summary>All the files together, 0 to 1.</summary>
    [ObservableProperty] private double _fraction;

    internal CancellationTokenSource Stop { get; } = new();
    /// <summary>All the files are there.</summary>
    internal bool Done { get; set; }
    /// <summary>They couldn't be had, and the toast said why.</summary>
    internal bool Failed { get; set; }
    /// <summary>The tracks were let go outside the window before that: its toast. It follows the progress until it is taken away.</summary>
    internal ToastViewModel? Toast { get; set; }
}

/// <summary>Fetching the files for a drag into another app. The pointer's part is Views/FileDrag.cs, the files' Services/DragFiles.cs.</summary>
public sealed partial class ShellViewModel
{
    /// <returns>The files, all of them; null when they couldn't be had (a toast says why) or the fetch was stopped.</returns>
    internal async Task<IReadOnlyList<string>?> FetchFiles(DragFetch fetch, DraggedTracks dragged)
    {
        var api = Api!;
        IReadOnlyList<string>? files = null;
        try
        {
            files = await Downloads.Drags.Get(api, await dragged.Tracks(), f =>
            {
                fetch.Fraction = Math.Max(fetch.Fraction, f);
                if (fetch.Toast is not null && Toast == fetch.Toast) ShowProgress(fetch);
            }, fetch.Stop.Token);
            fetch.Done = files.Count > 0;
            if (!fetch.Done) Say(dragged.Count == 1 ? "Can’t find this file." : "Can’t find these files.");
        }
        catch (OperationCanceledException)
        {
            // The user gave the drag up, or signed out: no toast
            Console.Error.WriteLine("[Coral] files for a drag: stopped");
        }
        catch (DragFilesException e)
        {
            Guard.Log("files for a drag", e);
            Say(e.Message);
        }
        catch (CoralApiException e)
        {
            Guard.Log("files for a drag", e);
            if (Api == api) Tell(e, e.Unreachable ? null : DragFiles.StoppedText, fetch.Cover);
        }
        fetch.Failed = !fetch.Done;
        if (fetch.Toast is not null)
        {
            if (Toast == fetch.Toast) Toast = null;
            // With the same tracks in the hand again there is nothing to say: that drag has the files too
            if (fetch.Done && Dragged?.HasTracksOf(dragged) != true) ShowReady(fetch);
        }
        return fetch.Done ? files : null;

        void Say(string text) => ShowToast(new ToastViewModel(fetch.Cover, text, null));
    }

    /// <summary>The tracks were let go outside the window too early for a drop. The fetch goes on, for the next drag.</summary>
    internal void KeepFetching(DragFetch fetch)
    {
        if (fetch.Done) ShowReady(fetch);
        else ShowProgress(fetch);
    }

    private void ShowProgress(DragFetch fetch) => ShowToast(fetch.Toast =
        new ToastViewModel(fetch.Cover, fetch.Text, null) { Detail = fetch.Status, Sticky = true, Progress = fetch.Fraction });

    private void ShowReady(DragFetch fetch) => ShowToast(new ToastViewModel(fetch.Cover, fetch.Text, null) { Detail = fetch.Ready });
}
