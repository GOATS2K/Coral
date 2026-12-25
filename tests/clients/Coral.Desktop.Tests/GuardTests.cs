using System.Net;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>What a failed click says, once, and what it leaves.</summary>
[Collection(nameof(Snapshots))]
public class GuardTests
{
    private static readonly CoralApiException Gone = CoralApiException.UnreachableServer(new HttpRequestException("down"));
    private static readonly CoralApiException Refused = new(new ApiError { Error = "You can’t change this." }, HttpStatusCode.Forbidden);
    private static readonly IOException DiskFull = new("No space left on device", 28);

    private static readonly Dictionary<string, Exception> Failures = new()
    {
        ["Couldn’t reach the server."] = Gone,
        ["You can’t change this."] = Refused,
        ["This computer is out of space."] = DiskFull,
        ["Something went wrong."] = new InvalidOperationException("a bug"),
    };

    [AvaloniaTheory]
    [InlineData("Couldn’t reach the server.")]
    [InlineData("You can’t change this.")]
    [InlineData("This computer is out of space.")]
    [InlineData("Something went wrong.")]
    public async Task A_failed_click_says_why_once_and_is_undone(string says)
    {
        var e = Failures[says];
        var (shell, toasts) = await Shell();
        var undone = 0;
        await shell.Guarded(() => throw e, () => undone++);
        Assert.Equal(says, Assert.Single(toasts));
        Assert.Equal(1, undone);
        Assert.Equal(e == Gone, shell.Offline);
        // Again, already offline: the second click says why too.
        await shell.Guarded(() => throw e);
        Assert.Equal(2, toasts.Count);
    }

    [AvaloniaFact]
    public async Task A_cancelled_click_is_undone_and_says_nothing()
    {
        var (shell, toasts) = await Shell();
        var undone = false;
        await shell.Guarded(() => throw new OperationCanceledException(), () => undone = true);
        Assert.True(undone);
        Assert.Empty(toasts);
    }

    [AvaloniaFact]
    public async Task No_toast_while_the_server_restarts_on_purpose()
    {
        var (shell, toasts) = await Shell();
        ((IServerRestartHost)shell).RestartStarted();
        await shell.Guarded(() => throw Gone);
        Assert.Empty(toasts);
        Assert.False(shell.Offline);
    }

    [Fact]
    public async Task A_rollback_or_a_message_that_throws_goes_no_further()
    {
        var told = false;
        Assert.False(await Guard.Run(() => throw new InvalidOperationException("first"), "test", _ => told = true, () => throw new InvalidOperationException("rollback")));
        Assert.True(told);
        Assert.False(await Guard.Run(() => throw new InvalidOperationException("first"), "test", _ => throw new InvalidOperationException("tell")));
        Assert.True(await Guard.Run(() => Task.CompletedTask, "test"));
    }

    [AvaloniaTheory]
    [InlineData("Couldn’t reach the server.")]
    [InlineData("You can’t change this.")]
    [InlineData("This computer is out of space.")]
    [InlineData("Something went wrong.")]
    public async Task The_Tracks_page_has_its_own_lines(string failure)
    {
        var e = Failures[failure];
        var api = Make.Api();
        Make.ServeTracks(api, [Make.Track("One"), Make.Track("Two")]);
        var (shell, toasts) = await Shell(api);
        var page = new TracksPageViewModel(shell);
        shell.Navigate(page);
        await Until(() => page.Tracks.Count == 2);
        api.TrackPage(default, "", 0, 0, default).ReturnsForAnyArgs<TrackPageDto>(_ => throw e);
        api.Shuffle("", 0, default).ReturnsForAnyArgs<IReadOnlyList<SimpleTrackDto>>(_ => throw e);

        page.PlayCommand.Execute(null);
        await Until(() => toasts.Count > 0);
        page.ShufflePlayCommand.Execute(null);
        await Until(() => toasts.Count > 1);
        Assert.Equal(["Can’t play. Try again.", "Can’t shuffle. Try again."], toasts);
        Assert.Empty(shell.Player.Queue);
    }

    [AvaloniaTheory]
    [InlineData("Couldn’t reach the server.")]
    [InlineData("You can’t change this.")]
    [InlineData("This computer is out of space.")]
    [InlineData("Something went wrong.")]
    public async Task Start_radio_has_its_own_line(string failure)
    {
        var e = Failures[failure];
        var api = Make.Api();
        api.RadioForTrack(default).ReturnsForAnyArgs<IReadOnlyList<SimpleTrackDto>>(_ => throw e);
        var (shell, toasts) = await Shell(api);
        await shell.StartRadio(Make.Track("One"));
        Assert.Equal("Can’t start radio. Try again.", Assert.Single(toasts));
    }

    [AvaloniaFact]
    public async Task A_dialog_shows_its_failure_inside()
    {
        string? Shown(Exception e)
        {
            var dialog = new ConfirmDialog("Delete?", "", "Delete", () => throw e);
            dialog.ConfirmCommand.Execute(null);
            return dialog.Error;
        }
        // A dialog has room for what to check.
        Assert.Equal(Gone.Message, Shown(Gone));
        Assert.Equal(Refused.Message, Shown(Refused));
        Assert.Equal("Something went wrong.", Shown(new InvalidOperationException("a bug")));
        await Task.CompletedTask;
    }

    /// <summary>Save tracklist edits run one after another; one that fails must not stop the next.</summary>
    [AvaloniaFact]
    public async Task A_tracklist_is_saved_after_a_save_that_broke()
    {
        var api = Make.Api();
        var track = Make.Track("Night Ferry Mix", seconds: 3587);
        var mix = new MixDto
        {
            Track = new TrackDto
            {
                Id = track.Id, Title = track.Title, DurationInSeconds = track.DurationInSeconds, TrackNumber = 1, DiscNumber = 1, Artists = track.Artists, Genres = [],
                Favorited = false, Format = track.Format,
                Album = new SimpleAlbumDto { Id = track.Album.Id, Name = "Album", Artists = [], ReleaseYear = 2025, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false },
            },
            State = MixState.Ready, Revision = 1, Edited = false,
            Tunes = [new MixTuneDto { Id = Guid.NewGuid(), Start = 0, End = 200, Title = "Slow Harbour", Maybe = false, Over = false, ByUser = false, Matches = [] }],
        };
        var saves = 0;
        api.Mix(default).ReturnsForAnyArgs(mix);
        api.SaveTunes(default, null!, default).ReturnsForAnyArgs(_ => ++saves == 1 ? throw new InvalidOperationException("a bug") : Task.FromResult(mix));
        var (shell, toasts) = await Shell(api);
        shell.Navigate(new MixPageViewModel(shell, mix.Track.Id));
        await Until(() => shell.CurrentPage is MixPageViewModel { Mix: not null });

        // The edit itself throws, which nothing expects.
        await Assert.ThrowsAsync<InvalidOperationException>(() => shell.EditTunes(mix.Track.Id, _ => throw new InvalidOperationException("a bug"), "Edited"));
        Assert.Equal(SaveResult.Failed, await shell.EditTunes(mix.Track.Id, t => t, "Edited"));
        Assert.Equal(ShellViewModel.TracklistNotSaved, Assert.Single(toasts));
        Assert.Equal(SaveResult.Saved, await shell.EditTunes(mix.Track.Id, t => t, "Edited"));
    }

    /// <summary>The merge dialogs' own lines, whatever failed. Only an unreachable server says what to check.</summary>
    [AvaloniaTheory]
    [InlineData("Couldn’t reach the server.")]
    [InlineData("You can’t change this.")]
    [InlineData("This computer is out of space.")]
    [InlineData("Something went wrong.")]
    public async Task The_merge_dialogs_have_their_own_lines(string failure)
    {
        var e = Failures[failure];
        string Line(string own) => e == Gone ? Gone.Message : own;
        NamedArtist[] artists = [new(Guid.NewGuid(), "Ana", 2), new(Guid.NewGuid(), "ana", 1)];

        var dialog = new MergeArtistsDialog(artists, (_, _) => throw e);
        await dialog.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(Line("Couldn’t merge these artists."), dialog.Error);

        var previewFails = true;
        var wizard = new MergeWizardDialog(null, _ => Task.FromResult<IReadOnlyList<NamedArtist>>(artists),
            (_, _) => previewFails ? throw e : Task.FromResult(new MergePreviewDto("Ana", 0, 0, [])), (_, _) => throw e) { Query = "ana" };
        await Until(() => wizard.Searched().IsCompleted && wizard.Matches.Count == 2);
        foreach (var artist in wizard.Matches.ToList()) wizard.TickCommand.Execute(artist);
        await wizard.NextCommand.ExecuteAsync(null);
        await wizard.NextCommand.ExecuteAsync(null);
        Assert.Equal(Line("Couldn’t load the releases."), wizard.Error);

        previewFails = false;
        wizard.BackCommand.Execute(null);
        await wizard.NextCommand.ExecuteAsync(null);
        Assert.Null(wizard.Error);
        await wizard.MergeCommand.ExecuteAsync(null);
        Assert.Equal(Line("Couldn’t merge these artists."), wizard.Error);
    }

    /// <summary>These show their own failure, and it is in the log too.</summary>
    [AvaloniaTheory]
    [InlineData("quick search")]
    [InlineData("reach the server")]
    public async Task What_shows_its_own_failure_also_logs_it(string what)
    {
        var api = Make.Api();
        api.Search("", default, 0, default).ReturnsForAnyArgs<SearchResult>(_ => throw Gone);
        var (shell, _) = await Shell(api);
        api.Me(default).ReturnsForAnyArgs<UserDto>(_ => throw Gone);
        var stderr = Console.Error;
        var log = new StringWriter();
        Console.SetError(TextWriter.Synchronized(log));
        try
        {
            if (what == "quick search")
            {
                var search = new QuickSearchViewModel(shell);
                shell.Modal = search;
                search.Query = "one";
                await Until(() => search.Error is not null);
            }
            else await shell.RetryOfflineCommand.ExecuteAsync(null);
        }
        finally
        {
            Console.SetError(stderr);
        }
        Assert.Contains($"[Coral] {what}: ", log.ToString());
        Assert.Contains(Gone.Message, log.ToString());
    }

    /// <summary>The server answered, so quick search doesn't blame it for a bug of Coral's.</summary>
    [AvaloniaFact]
    public async Task Quick_search_says_something_went_wrong_for_a_bug()
    {
        var api = Make.Api();
        api.Search("", default, 0, default).ReturnsForAnyArgs<SearchResult>(_ => throw new InvalidOperationException("a bug"));
        var (shell, _) = await Shell(api);
        var search = new QuickSearchViewModel(shell);
        shell.Modal = search;
        search.Query = "one";
        await Until(() => search.Error is not null);
        Assert.Equal("Something went wrong.", search.Error);
    }

    /// <summary>A shell, and the text of every toast it shows.</summary>
    private sealed record Watched(ShellViewModel Shell, List<string> Toasts);

    private static async Task<Watched> Shell(ICoralApi? api = null)
    {
        var ui = await ViewShell.Create(api);
        List<string> toasts = [];
        ui.Shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.Toast) && ui.Shell.Toast is { } toast) toasts.Add(toast.Text);
        };
        return new Watched(ui.Shell, toasts);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5);
        }
        Assert.True(condition());
    }
}
