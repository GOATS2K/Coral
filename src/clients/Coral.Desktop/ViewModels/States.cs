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
    [ObservableProperty] private bool _offline;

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

    /// <summary>A server call failed: unreachable shows the card; anything else is logged.</summary>
    public void Failed(CoralApiException e)
    {
        if (e.Unreachable) GoOffline();
        else Console.Error.WriteLine($"[Coral] {e.Message}");
    }

    public void GoOffline()
    {
        if (Offline || ServerRestarting) return;
        OnPropertyChanged(nameof(OfflineTitle));
        Offline = true;
        _ = WatchOffline(++_offlineWatch);
    }

    private async Task WatchOffline(int watch)
    {
        while (Offline && watch == _offlineWatch)
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            if (watch == _offlineWatch && await Reachable()) Online();
        }
    }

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
        // The library on this computer: connect to a Coral server that has its data folder, or start the built-in one.
        if (UsesThisComputer && !await ReconnectThisComputer()) return false;
        try
        {
            await api.Me();
            return true;
        }
        catch (CoralApiException e)
        {
            return !e.Unreachable;
        }
    }

    private void Online()
    {
        Offline = false;
        _offlineWatch++;
        if (CurrentPage is { Error: not null } page) _ = page.Reload();
    }
}
