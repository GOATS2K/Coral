using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Coral.Desktop.ViewModels;

/// <summary>What the Settings › Last.fm card shows.</summary>
public enum LastFmState
{
    /// <summary>The server has no Last.fm key: no card.</summary>
    Unavailable,
    NotConnected,
    /// <summary>The Last.fm page is open in the browser.</summary>
    Waiting,
    Connected,
    /// <summary>Last.fm no longer accepts the connection: the user has to connect again.</summary>
    Disconnected,
}

/// <summary>Settings › Last.fm: connect an account, see it, disconnect, and the offer to send the last 14 days.</summary>
public sealed partial class LastFmViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(IsConnected), nameof(Title), nameof(Line), nameof(IsError), nameof(PillLabel), nameof(HasOffer))]
    private LastFmState _state;

    /// <summary>The connected Last.fm account.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Title))] private string _username = "";

    /// <summary>The last Connect couldn't reach Last.fm.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Line), nameof(IsError))] private bool _failed;

    /// <summary>The plays of the last 14 days, while the user hasn't answered the offer to send them.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasOffer), nameof(OfferLine))] private int? _recentPlays;

    public bool IsShown => State != LastFmState.Unavailable;
    public bool IsConnected => State == LastFmState.Connected;
    public bool IsError => Failed || State == LastFmState.Disconnected;
    public bool HasOffer => IsConnected && RecentPlays > 0;

    public string Title => State switch
    {
        LastFmState.Waiting => "Waiting for Last.fm",
        LastFmState.Connected => Username,
        LastFmState.Disconnected => "No longer connected",
        _ => "Not connected",
    };

    public string Line => Failed ? "Couldn’t reach Last.fm. Try again." : State switch
    {
        LastFmState.Waiting => "Allow Coral on the Last.fm page.",
        LastFmState.Connected => "Coral sends the tracks you play to Last.fm.",
        LastFmState.Disconnected => "Connect again to send your plays.",
        _ => "Coral can send the tracks you play to Last.fm.",
    };

    public string PillLabel => State switch
    {
        LastFmState.Waiting => "Cancel",
        LastFmState.Connected => "Disconnect",
        _ => "Connect",
    };

    public string OfferLine =>
        $"{RecentPlays:N0} {(RecentPlays == 1 ? "play" : "plays")}. Last.fm shows a play twice if another app sent it too.";

    // The buttons do nothing until the design is approved.
    [RelayCommand] private void Pill() { }
    [RelayCommand] private void Skip() { }
    [RelayCommand] private void Send() { }
}
