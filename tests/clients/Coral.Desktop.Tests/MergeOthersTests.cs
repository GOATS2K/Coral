using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// Desktop QA (106): Settings › Manage artists › "+ Merge other artists…" did nothing. The whole flow in a real window,
/// by mouse and keyboard only: open the wizard, search, tick two, Next, Next, Merge.
/// </summary>
[Collection(nameof(Snapshots))]
public class MergeOthersTests
{
    private static ArtistListItemDto Dto(Guid id, string name, int releases) => new() { Id = id, Name = name, ReleaseCount = releases, Favorited = false };

    [AvaloniaFact]
    public async Task MergeOtherArtistsWorksByMouseAndKeyboard()
    {
        var api = Make.Api();
        Guid kay = Guid.NewGuid(), kayUpper = Guid.NewGuid(), rule = Guid.NewGuid();
        api.ArtistNames(Arg.Any<CancellationToken>()).Returns(new ArtistNames([], [], []));
        api.SearchArtists(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(c => Task.FromResult<IReadOnlyList<ArtistListItemDto>>(c.Arg<string>().StartsWith("kay", StringComparison.OrdinalIgnoreCase)
                ? [Dto(kay, "Kaytranada", 1), Dto(kayUpper, "KAYTRANADA", 8)]
                : []));
        api.MergePreview(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(new MergePreviewDto("KAYTRANADA", 1, 2,
        [
            new MergePreviewReleaseDto(Guid.NewGuid(), "Iced Tea", AlbumType.Single, 2022, 1, "Kaytranada", true),
            new MergePreviewReleaseDto(Guid.NewGuid(), "99.9%", AlbumType.Album, 2016, 15, "KAYTRANADA", false),
        ]));
        api.MergeArtists(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(rule);

        var player = new Player(new FakeEngine(), () => api) { Autoplay = false };
        var shell = new ShellViewModel(player, new SessionStore(Path.Combine(TestTemp.Root, "coral-merge-others", Guid.NewGuid().ToString("N"))), null) { Api = api };
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        window.Activate();
        try
        {
            var page = new ArtistNamesPageViewModel(shell);
            shell.Navigate(page);
            await page.EnsureLoaded();
            await MergeOthersUi.Settle();

            // The row, clicked on its empty right half (most of the 48px row) as a user would.
            var row = window.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && MergeOthersUi.Name(b) == "Merge other artists…");
            await MergeOthersUi.Click(window, row, new Point(row.Bounds.Width * 0.75, row.Bounds.Height / 2));
            var wizard = Assert.IsType<MergeWizardDialog>(shell.Modal);
            var dialog = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("dialog") && b.IsEffectivelyVisible);
            Assert.Equal("Choose artists to merge", wizard.Title);
            Assert.Equal("0 artists chosen", wizard.Chosen);

            // Typed into the search field, which has focus on open.
            var field = dialog.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "MergeSearch");
            Assert.True(field.IsFocused, "the search field has focus on open");
            window.KeyTextInput("kay");
            await MergeOthersUi.Settle();
            Assert.Equal("kay", wizard.Query);
            await wizard.Searched();
            await MergeOthersUi.Settle();
            await api.Received().SearchArtists("kay", MergeWizardDialog.Limit, Arg.Any<CancellationToken>());
            var rows = dialog.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("picker") && b.IsEffectivelyVisible).ToList();
            Assert.Equal(["Kaytranada", "KAYTRANADA"], rows.Select(MergeOthersUi.Name));

            foreach (var r in rows) await MergeOthersUi.Click(window, r, new Point(r.Bounds.Width / 2, r.Bounds.Height / 2));
            Assert.Equal("2 artists chosen", wizard.Chosen);

            await MergeOthersUi.Click(window, MergeOthersUi.ButtonIn(dialog, "Next"));
            Assert.Equal(2, wizard.Step);
            Assert.Equal(kayUpper, wizard.Kept?.Id);
            await MergeOthersUi.Click(window, MergeOthersUi.ButtonIn(dialog, "Next"));
            Assert.Equal(3, wizard.Step);
            Assert.Equal("1 of 2 releases will change artist.", wizard.Lead);

            await MergeOthersUi.Click(window, MergeOthersUi.ButtonIn(dialog, "Merge"));
            await api.Received(1).MergeArtists(kayUpper, Arg.Is<IReadOnlyList<Guid>>(o => o.Single() == kay), Arg.Any<CancellationToken>());
            Assert.Null(shell.Modal);
            Assert.Equal("Merged into KAYTRANADA", shell.Toast?.Text);
            await api.Received(2).ArtistNames(Arg.Any<CancellationToken>());
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// The cause of 106: at the window's smallest size (1024 x 640) eight results pushed the wizard past the window and
    /// Next with it (y 784 of 640), so ticking led nowhere. Now the dialog stays inside the window and scrolls to Next.
    /// </summary>
    [AvaloniaFact]
    public async Task InASmallWindowTheWizardScrollsToNext()
    {
        var api = Make.Api();
        api.ArtistNames(Arg.Any<CancellationToken>()).Returns(new ArtistNames([], [], []));
        api.SearchArtists(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<IReadOnlyList<ArtistListItemDto>>(
            Enumerable.Range(0, MergeWizardDialog.Limit).Select(i => Dto(Guid.NewGuid(), $"Artist {i}", i)).ToList()));
        var player = new Player(new FakeEngine(), () => api) { Autoplay = false };
        var shell = new ShellViewModel(player, new SessionStore(Path.Combine(TestTemp.Root, "coral-merge-others", Guid.NewGuid().ToString("N"))), null) { Api = api };
        var window = new MainWindow { DataContext = shell, Width = 1024, Height = 640 };
        window.Show();
        window.Activate();
        try
        {
            var page = new ArtistNamesPageViewModel(shell);
            shell.Navigate(page);
            await page.EnsureLoaded();
            await MergeOthersUi.Settle();
            shell.Modal = null;
            page.MergeOthersCommand.Execute(null);
            var wizard = Assert.IsType<MergeWizardDialog>(shell.Modal);
            await MergeOthersUi.Settle();
            window.KeyTextInput("artist");
            await MergeOthersUi.Settle();
            await wizard.Searched();
            await MergeOthersUi.Settle();
            var dialog = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("dialog") && b.IsEffectivelyVisible);
            var rows = dialog.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("picker")).ToList();
            Assert.Equal(MergeWizardDialog.Limit, rows.Count);
            var bottom = dialog.TranslatePoint(new Point(0, dialog.Bounds.Height), window)!.Value.Y;
            Assert.True(bottom <= window.Height, $"the dialog ends at {bottom}, past the window's {window.Height}");

            foreach (var r in rows.Take(2)) await MergeOthersUi.Click(window, r);
            var next = MergeOthersUi.ButtonIn(dialog, "Next");
            next.BringIntoView();
            await MergeOthersUi.Settle();
            var at = next.TranslatePoint(new Point(0, next.Bounds.Height), window)!.Value.Y;
            Assert.True(at <= bottom, $"Next ends at {at}, under the dialog's {bottom}");
            if (Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_OUT") is { Length: > 0 } dir)
                window.CaptureRenderedFrame()?.Save(Path.Combine(dir, "merge-wizard-1024x640.png"));
            await MergeOthersUi.Click(window, next);
            Assert.Equal(2, wizard.Step);
        }
        finally
        {
            window.Close();
        }
    }
}

internal static class MergeOthersUi
{
    internal static string? Name(Control c) => Avalonia.Automation.AutomationProperties.GetName(c) is { Length: > 0 } n ? n : (c as ContentControl)?.Content as string;

    internal static Button ButtonIn(Visual dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == text);

    internal static async Task Click(Window window, Control target, Point? within = null)
    {
        var at = target.TranslatePoint(within ?? new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseMove(at);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        await Settle();
    }

    internal static async Task Settle()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
        Dispatcher.UIThread.RunJobs();
    }
}

/// <summary>
/// The same flow against a real server, merged and then undone. Opt-in: CORAL_NAMES_SERVER (with CORAL_SNAPSHOT_USER and
/// CORAL_SNAPSHOT_PASSWORD), a scratch server whose library has artists matching CORAL_MERGE_QUERIES ("ne,ma").
/// </summary>
[Collection(nameof(Snapshots))]
public class MergeOthersLiveTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("CORAL_NAMES_SERVER");

    [AvaloniaFact]
    public async Task MergeOtherArtistsAgainstARealServer()
    {
        if (Server is null) return;
        var uri = new Uri(Server);
        var login = await CoralApi.Login(uri, Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_USER")!, Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_PASSWORD")!, null);
        var api = new CoralApi(uri, new Tokens(login.AccessToken!, login.RefreshToken), _ => { }, () => { });
        var queries = (Environment.GetEnvironmentVariable("CORAL_MERGE_QUERIES") ?? "ne,ma").Split(',');

        var player = new Player(new FakeEngine(), () => api) { Autoplay = false };
        var shell = new ShellViewModel(player, new SessionStore(Path.Combine(TestTemp.Root, "coral-merge-others-live", Guid.NewGuid().ToString("N"))), null) { Api = api };
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        window.Activate();
        try
        {
            var page = new ArtistNamesPageViewModel(shell);
            shell.Navigate(page);
            await page.EnsureLoaded();
            await MergeOthersUi.Settle();
            var row = window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && MergeOthersUi.Name(b) == "Merge other artists…");
            await MergeOthersUi.Click(window, row, new Point(row.Bounds.Width * 0.75, row.Bounds.Height / 2));
            var wizard = Assert.IsType<MergeWizardDialog>(shell.Modal);
            var dialog = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("dialog") && b.IsEffectivelyVisible);
            foreach (var q in queries)
            {
                var field = dialog.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "MergeSearch");
                await MergeOthersUi.Click(window, field);
                window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
                window.KeyTextInput(q);
                await MergeOthersUi.Settle();
                await wizard.Searched();
                await MergeOthersUi.Settle();
                var first = dialog.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("picker") && b.IsEffectivelyVisible);
                Assert.True(first is not null, $"no results for \"{q}\" (query \"{wizard.Query}\")");
                await MergeOthersUi.Click(window, first, new Point(first.Bounds.Width / 2, first.Bounds.Height / 2));
            }
            Assert.Equal("2 artists chosen", wizard.Chosen);
            await MergeOthersUi.Click(window, MergeOthersUi.ButtonIn(dialog, "Next"));
            await MergeOthersUi.Click(window, MergeOthersUi.ButtonIn(dialog, "Next"));
            for (var i = 0; i < 50 && wizard.Preview is null && wizard.Error is null; i++) await MergeOthersUi.Settle();
            Assert.Null(wizard.Error);
            Console.WriteLine($"[live] {wizard.Title}: {wizard.Lead}");
            await MergeOthersUi.Click(window, MergeOthersUi.ButtonIn(dialog, "Merge"));
            for (var i = 0; i < 50 && shell.Toast is null && wizard.Error is null; i++) await MergeOthersUi.Settle();
            Assert.Null(wizard.Error);
            Assert.Null(shell.Modal);
            Assert.StartsWith("Merged into ", shell.Toast?.Text);
            Assert.NotEmpty(page.Merged);
            await shell.Toast!.UndoAction!();
        }
        finally
        {
            window.Close();
        }
    }
}
