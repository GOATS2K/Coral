using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>Settings › Last.fm on the fake API, drawn by the real view. With CORAL_VIEW_OUT set, each state is saved as lastfm-*.png.</summary>
[Collection(nameof(Snapshots))]
public class LastFmTests
{
    private static readonly string? Dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    private static LastFmDto Is(LastFmState state, int? plays = null) => new()
    {
        State = state, Username = state is LastFmState.Connected or LastFmState.Disconnected ? "kiruna_music" : null, RecentPlays = plays, RecentDays = 14,
    };

    /// <summary>A server whose Last.fm status a test sets.</summary>
    private sealed class Server
    {
        public LastFmDto Status = Is(LastFmState.NotConnected);
        public readonly ICoralApi Api = Make.Api();

        public Server()
        {
            LastFmViewModel.PollEvery = TimeSpan.FromMilliseconds(20);
            Api.LastFm(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Status));
            Api.ConnectLastFm(Arg.Any<CancellationToken>()).Returns(_ =>
            {
                Status = Is(LastFmState.Waiting);
                return Task.FromResult(new LastFmConnectDto { Url = "https://www.last.fm/api/auth/?api_key=k&token=t" });
            });
            Api.DisconnectLastFm(Arg.Any<CancellationToken>()).Returns(_ => { Status = Is(LastFmState.NotConnected); return Task.CompletedTask; });
            Api.AnswerLastFmOffer(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => { Status = Status with { RecentPlays = null }; return Task.CompletedTask; });
        }
    }

    [AvaloniaFact]
    public async Task ConnectsThroughThePage_AnswersTheOffer_AndDisconnects()
    {
        var server = new Server();
        var shell = (await ViewShell.Create(server.Api, name: "lastfm")).Shell;
        var opened = new List<string>();
        shell.OpenLink = opened.Add;
        var card = new LastFmViewModel(shell);
        await card.Load();
        Assert.Equal(("Not connected", "Connect"), (card.Title, card.PillLabel));

        await card.PillCommand.ExecuteAsync(null);
        Assert.Equal(["https://www.last.fm/api/auth/?api_key=k&token=t"], opened);
        Assert.Equal(("Waiting for Last.fm", "Cancel"), (card.Title, card.PillLabel));

        server.Status = Is(LastFmState.Connected, 86);
        await Gpus.Pump(() => card.IsConnected);
        Assert.Equal(("kiruna_music", "Disconnect", true), (card.Title, card.PillLabel, card.HasOffer));
        Assert.Equal(("Send the last 14 days", "86 plays. Last.fm shows a play twice if another app sent it too."), (card.OfferTitle, card.OfferLine));

        await card.SendCommand.ExecuteAsync(null);
        await server.Api.Received(1).AnswerLastFmOffer(true, Arg.Any<CancellationToken>());
        Assert.False(card.HasOffer);
        await card.PillCommand.ExecuteAsync(null);
        Assert.Equal("Not connected", card.Title);
    }

    [AvaloniaFact]
    public async Task LastFmAway_IsSaidInTheCard_WithNoToast()
    {
        var server = new Server();
        server.Api.ConnectLastFm(Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "no" }, HttpStatusCode.FailedDependency));
        var shell = (await ViewShell.Create(server.Api, name: "lastfm-away")).Shell;
        var card = new LastFmViewModel(shell);
        await card.Load();
        await card.PillCommand.ExecuteAsync(null);
        Assert.Equal(("Not connected", "Couldn’t reach Last.fm. Try again.", true), (card.Title, card.Line, card.IsError));
        Assert.Null(shell.Toast);
    }

    [AvaloniaFact]
    public async Task AnOlderServer_ShowsNoCard()
    {
        var server = new Server();
        server.Api.LastFm(Arg.Any<CancellationToken>()).ThrowsAsync(new System.Text.Json.JsonException("no state"));
        var shell = (await ViewShell.Create(server.Api, name: "lastfm-old")).Shell;
        var card = new LastFmViewModel(shell);
        await card.Load();
        Assert.False(card.IsShown);
    }

    [AvaloniaFact]
    public async Task TheCardDrawsEachState()
    {
        var server = new Server();
        var ui = await ViewShell.Create(server.Api, name: "lastfm-view");
        var window = ui.Window();
        var app = Application.Current!;
        try
        {
            var settings = new SettingsPageViewModel(ui.Shell);
            ui.Shell.Navigate(settings);
            await Gpus.Pump(() => settings.LastFm.IsShown && window.GetVisualDescendants().OfType<SettingsView>().Any());
            foreach (var (theme, t) in new[] { (ThemeVariant.Dark, "dark"), (ThemeVariant.Light, "light") })
            {
                app.RequestedThemeVariant = theme;
                foreach (var (name, status, failed, lines) in new (string, LastFmDto, bool, string[])[]
                {
                    ("not-connected", Is(LastFmState.NotConnected), false, ["Not connected", "Coral can send the tracks you play to Last.fm."]),
                    ("failed", Is(LastFmState.NotConnected), true, ["Not connected", "Couldn’t reach Last.fm. Try again."]),
                    ("connected", Is(LastFmState.Connected), false, ["kiruna_music", "Coral sends the tracks you play to Last.fm."]),
                    ("offer", Is(LastFmState.Connected, 86), false, ["kiruna_music", "Send the last 14 days", "86 plays. Last.fm shows a play twice if another app sent it too."]),
                    ("disconnected", Is(LastFmState.Disconnected), false, ["No longer connected", "Connect again to send your plays."]),
                    ("waiting", Is(LastFmState.Waiting), false, ["Waiting for Last.fm", "Allow Coral on the Last.fm page."]),
                    ("hidden", Is(LastFmState.Unavailable), false, []),
                })
                {
                    settings.LastFm.Status = status;
                    settings.LastFm.Failed = failed;
                    foreach (var s in window.GetVisualDescendants().OfType<ScrollViewer>()) s.ScrollToEnd();
                    var card = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("lastFm"));
                    await Gpus.Pump(() => card.IsEffectivelyVisible == lines.Length > 0);
                    var shown = card.GetVisualDescendants().OfType<TextBlock>().Where(b => b.IsEffectivelyVisible).Select(b => b.Text).ToList();
                    foreach (var line in lines) Assert.Contains(line, shown);
                    Assert.Equal(name == "offer", shown.Contains("Skip") || shown.Contains("Send the last 14 days"));
                    if (Dir is not { Length: > 0 }) continue;
                    await Gpus.Pump(() => true);
                    await Task.Delay(300);
                    window.CaptureRenderedFrame()?.Save(System.IO.Path.Combine(Dir, $"lastfm-{name}-{t}.png"));
                }
            }
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Default;
            window.Close();
        }
    }
}
