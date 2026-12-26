using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// Settings › Last.fm: connect an account, see it, disconnect, and the offer to send the last 14 days. Hidden when the
/// server has no Last.fm key. It reads the status every 2 seconds while the user is on Last.fm's page.
/// </summary>
public sealed partial class LastFmViewModel(ShellViewModel shell) : ObservableObject
{
    /// <summary>How often the status is read while it waits; tests make it short.</summary>
    internal static TimeSpan PollEvery { get; set; } = TimeSpan.FromSeconds(2);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(IsConnected), nameof(Title), nameof(Line), nameof(IsError), nameof(PillLabel),
        nameof(HasOffer), nameof(OfferTitle), nameof(OfferLine))]
    private LastFmDto? _status;

    /// <summary>The last Connect couldn't reach Last.fm.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Line), nameof(IsError))] private bool _failed;

    private bool _watching;

    private LastFmState State => Status?.State ?? LastFmState.Unavailable;
    public bool IsShown => State != LastFmState.Unavailable;
    public bool IsConnected => State == LastFmState.Connected;
    public bool IsError => Failed || State == LastFmState.Disconnected;
    public bool HasOffer => IsConnected && Status!.RecentPlays > 0;

    public string Title => State switch
    {
        LastFmState.Waiting => "Waiting for Last.fm",
        LastFmState.Connected => Status!.Username ?? "",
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

    public string OfferTitle => $"Send the last {Status?.RecentDays} days";

    public string OfferLine =>
        $"{Status?.RecentPlays:N0} {(Status?.RecentPlays == 1 ? "play" : "plays")}. Last.fm shows a play twice if another app sent it too.";

    public async Task Load()
    {
        if (shell.Api is not { } api) return;
        await Read(api);
        if (State == LastFmState.Waiting && !_watching) Watch(api).Forget();
    }

    private async Task Read(ICoralApi api)
    {
        try
        {
            Status = await api.LastFm();
        }
        catch (Exception e)
        {
            // An older server has no Last.fm: no card. While the server is away, the card stays as it is.
            Guard.Log("last.fm", e);
            if (e is not CoralApiException { Unreachable: true }) Status = null;
        }
    }

    /// <summary>Until the user allowed Coral or the server stops waiting (10 minutes).</summary>
    private async Task Watch(ICoralApi api)
    {
        _watching = true;
        while (State == LastFmState.Waiting && shell.Api == api)
        {
            await Task.Delay(PollEvery);
            await Read(api);
        }
        _watching = false;
    }

    [RelayCommand]
    private Task Pill() => Act(async api =>
    {
        if (State is LastFmState.Waiting or LastFmState.Connected)
        {
            await api.DisconnectLastFm();
            return;
        }
        try
        {
            shell.OpenLink((await api.ConnectLastFm()).Url);
        }
        catch (CoralApiException e) when (e.Status == HttpStatusCode.FailedDependency)
        {
            // Not a failure: the card says it.
            Failed = true;
        }
    });

    [RelayCommand] private Task Skip() => Act(api => api.AnswerLastFmOffer(false));
    [RelayCommand] private Task Send() => Act(api => api.AnswerLastFmOffer(true));

    /// <summary>Runs a call, then reads the status again.</summary>
    private Task Act(Func<ICoralApi, Task> call) => shell.Guarded(async () =>
    {
        if (shell.Api is not { } api) return;
        Failed = false;
        await call(api);
        await Load();
    });
}
