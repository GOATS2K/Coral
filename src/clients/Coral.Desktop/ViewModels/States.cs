using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

public sealed partial class ShellViewModel
{
    // MARK: Server unreachable mid-session

    /// <summary>
    /// The server stopped answering: a 56px card above the page's h1. What's loaded keeps playing; Coral checks
    /// again every few seconds and the card goes away on its own once the server answers.
    /// </summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(DropBlocked))] private bool _offline;

    partial void OnOfflineChanged(bool value)
    {
        Downloads.Offline = value;
        OnPropertyChanged(nameof(ShowOfflineCard));
        OnPropertyChanged(nameof(ShowOfflinePill));
        OnPropertyChanged(nameof(OfflineExplanation));
    }

    /// <summary>The unreachable card, only where there are no downloads (embedded mode).</summary>
    public bool ShowOfflineCard => Offline && !HasDownloads;

    /// <summary>The Offline pill.</summary>
    public bool ShowOfflinePill => Offline && HasDownloads;

    /// <summary>The pill's popover and accessibility label.</summary>
    public string OfflineExplanation =>
        $"Coral can’t reach {Api?.Base.Authority ?? "the server"}. Only downloaded music plays until Coral reaches the server.";

    /// <summary>The desktop names the server it can't reach.</summary>
    public string OfflineTitle => UsesThisComputer
        ? Local?.Current is RunningConnection r ? $"Can’t reach {r.Address.Authority}." : "Can’t reach Coral."
        : Api?.Base is { } b ? $"Can’t reach {b.Authority}." : "Can’t reach the server.";
    [ObservableProperty] private bool _retrying;
    private int _offlineWatch;

    /// <summary>
    /// Work in the background failed: unreachable shows the card, anything else is logged. What the user asked for
    /// goes through <see cref="Guarded"/>, which also says why.
    /// </summary>
    public void Failed(Exception e)
    {
        Guard.Log("in the background", e);
        if (e is CoralApiException { Unreachable: true }) GoOffline();
    }

    public void GoOffline()
    {
        if (Offline || ServerRestarting) return;
        OnPropertyChanged(nameof(OfflineTitle));
        Offline = true;
        WatchOffline(++_offlineWatch).Forget();
    }

    private async Task WatchOffline(int watch)
    {
        while (Offline && watch == _offlineWatch)
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            if (watch == _offlineWatch && await Reachable()) Online();
        }
    }

    // Can't fail: Reachable logs every error and answers false, and Online only starts work.
    [RelayCommand]
    private async Task RetryOffline()
    {
        Retrying = true;
        try
        {
            if (await Reachable()) Online();
        }
        finally
        {
            Retrying = false;
        }
    }

    private async Task<bool> Reachable()
    {
        if (Api is not { } api) return false;
        try
        {
            // The library on this computer: connect to a Coral server that has its data folder, or start the built-in one.
            if (UsesThisComputer && !await ReconnectThisComputer()) return false;
            await api.Me();
            return true;
        }
        catch (CoralApiException e)
        {
            // Every 5 seconds while the server is gone: the message is enough.
            Console.Error.WriteLine($"[Coral] reach the server: {e.Message}");
            return !e.Unreachable;
        }
        catch (Exception e)
        {
            // The watch goes on and asks again.
            Guard.Log("reach the server", e);
            return false;
        }
    }

    private void Online()
    {
        Offline = false;
        _offlineWatch++;
        // The server can be back with its update.
        CheckServerUpdate().Forget();
        if (CurrentPage is { Error: not null } page) page.Reload().Forget();
    }
}
