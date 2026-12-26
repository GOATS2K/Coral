using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using Coral.Desktop.Views.Controls;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// The wizard's dialog in a real window: Enter, and a low window. With CORAL_VIEW_OUT set, each state is saved as a
/// PNG, dark and light: the server's folder list, and "Use this computer" with the system's folder window.
/// </summary>
[Collection(nameof(Snapshots))]
public class AddMusicViewTests
{
    private static readonly string[] LongPaths =
    [
        "/mnt/volumes/backup/music/lossless/albums/drum and bass/singles/Untrue",
        "/mnt/volumes/backup/music/lossless/albums/Break & Total Science - Gun Finger & Acquiesce (2022) [TRIII001] [WEB FLAC]",
    ];

    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    /// <summary>A server with folders of the test library. Each answers its own count.</summary>
    internal static void ServeFolders(ICoralApi api)
    {
        api.RootDirectories(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>(["/"]));
        api.ListDirectories("/", Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>(["/media", "/music", "/srv"]));
        api.CountMusic("/music", Arg.Any<CancellationToken>()).Returns(Task.FromResult(new FolderCount { Path = "/music", Found = 300, Done = true }));
        api.CountMusic("/srv/2001 - All Eyez On Me", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new FolderCount { Path = "", Found = 14, Done = false }));
    }

    internal static async Task Counting(ICoralApi api, AddMusicWizard wizard)
    {
        foreach (var path in new[] { "/music", "/srv/2001 - All Eyez On Me" })
        {
            wizard.Path = path;
            wizard.Enter();
        }
        await wizard.GoCommand.ExecuteAsync(new DirectoryRow("/", "/"));
    }

    internal static async Task Problems(ICoralApi api, AddMusicWizard wizard)
    {
        await wizard.GoCommand.ExecuteAsync(new DirectoryRow("", ""));
        api.AddMusicFolders(Arg.Any<AddMusicFoldersRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<MusicFoldersAddedDto>(
            new CoralApiException(new ApiError { Error = "No folder was added." }, System.Net.HttpStatusCode.BadRequest)
            {
                FolderProblems = [new FolderProblem { Path = "/srv/2001 - All Eyez On Me", Reason = FolderProblemReason.CantOpen, Message = "Coral can’t open this folder." }],
            }));
        await wizard.DoneCommand.ExecuteAsync(null);
    }

    private static T Find<T>(Window window, Func<T, bool> which) where T : Control =>
        window.GetVisualDescendants().OfType<T>().First(c => c.IsEffectivelyVisible && which(c));

    [AvaloniaFact]
    public async Task EnterInTheFieldAddsOnceThenIsDone()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.None));
        api.AddMusicFolders(Arg.Any<AddMusicFoldersRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new MusicFoldersAddedDto { Folders = [] }));
        var ui = await ViewShell.Create(api, name: "add-music-view");
        var window = ui.Window();
        window.Activate();
        try
        {
            ui.Shell.OpenAddMusic();
            var wizard = (AddMusicWizard)ui.Shell.Modal!;
            await Gpus.Pump(() => window.GetVisualDescendants().OfType<AddMusicView>().Any(v => v.IsEffectivelyVisible));
            var field = Find<TextBox>(window, t => t.Watermark == "Choose a folder, or type its path");
            await Gpus.Pump(() => field.IsFocused);
            wizard.Path = "/music";
            // Held down: the key repeats, and only the first one counts.
            for (var i = 0; i < 3; i++) window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            Assert.Equal("/music", Assert.Single(wizard.Picked).Path);
            Assert.Same(wizard, ui.Shell.Modal);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            await Gpus.Pump(() => ui.Shell.Modal is null);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InTheLowestWindowTheButtonsStayInView(bool thisComputer)
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.None));
        ServeFolders(api);
        var ui = await ViewShell.Create(api, name: "add-music-view");
        ui.Shell.UsesThisComputer = thisComputer;
        var window = ui.Window(1040, 640);
        ui.Shell.PickFolders = () => Task.FromResult<IReadOnlyList<string>>(["/a", "/b", "/c", "/d"]);
        try
        {
            ui.Shell.OpenAddMusic();
            var wizard = (AddMusicWizard)ui.Shell.Modal!;
            foreach (var path in new[] { "/music", "/srv", "/media" })
            {
                wizard.Path = path;
                wizard.Enter();
            }
            if (thisComputer) await wizard.ChooseFoldersCommand.ExecuteAsync(null);
            else wizard.Path = "/music/new";
            await Gpus.Pump(() => window.GetVisualDescendants().OfType<AlbumsWithoutNameView>().Any(v => v.IsEffectivelyVisible && v.Bounds.Height > 0));
            await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(100)); // lays out

            var names = Find<AlbumsWithoutNameView>(window, _ => true);
            var done = Find<Button>(window, b => b.Content is "Done");
            double Bottom(Control c) => c.TranslatePoint(new Point(0, c.Bounds.Height), window)!.Value.Y;
            Assert.True(Bottom(done) <= 640 - 24, $"Done ends at {Bottom(done)}");
            Assert.True(Bottom(names) <= done.TranslatePoint(default, window)!.Value.Y, $"the choice ends at {Bottom(names)}");
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>The first problem has the focus and is in view, also in a list much longer than its box.</summary>
    [AvaloniaTheory]
    [InlineData(8, 900)]
    [InlineData(20, 640)]
    public async Task AfterDoneTheFirstProblemHasTheFocusInView(int count, int height)
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.None));
        var ui = await ViewShell.Create(api, name: "add-music-view");
        var window = ui.Window(1040, height);
        window.Activate();
        try
        {
            ui.Shell.OpenAddMusic();
            var wizard = (AddMusicWizard)ui.Shell.Modal!;
            for (var i = 1; i <= count; i++)
            {
                wizard.Path = $"/m/{i}";
                wizard.Enter();
            }
            var bad = wizard.Picked[count - 3];
            api.AddMusicFolders(Arg.Any<AddMusicFoldersRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<MusicFoldersAddedDto>(
                new CoralApiException(new ApiError { Error = "No folder was added." }, System.Net.HttpStatusCode.BadRequest)
                {
                    FolderProblems = wizard.Picked.Skip(count - 3).Select(f => new FolderProblem
                    {
                        Path = f.Path, Reason = FolderProblemReason.CantOpen, Message = "Coral can’t open this folder.",
                    }).ToList(),
                }));
            await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(100));
            // Again: the same problem is shown again.
            for (var i = 0; i < 2; i++)
            {
                await wizard.DoneCommand.ExecuteAsync(null);
                await Gpus.Pump(() => window.FocusManager?.GetFocusedElement() is Border { DataContext: PickedFolder });
                var row = (Border)window.FocusManager!.GetFocusedElement()!;
                Assert.Same(bad, row.DataContext);
                Assert.Equal($"{bad.Path}. Coral can’t open this folder.", Avalonia.Automation.AutomationProperties.GetName(row));
                var ring = row.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("problemRing"));
                Assert.True(ring.IsEffectivelyVisible);
                Assert.Same(window.FindResource(window.ActualThemeVariant, "Text"), ring.BorderBrush);
                var list = row.FindAncestorOfType<ScrollViewer>()!;
                await Gpus.Pump(() => row.TranslatePoint(default, list)!.Value.Y >= -0.5
                    && row.TranslatePoint(new Point(0, row.Bounds.Height), list)!.Value.Y <= list.Bounds.Height + 0.5);
                list.ScrollToHome();
                Find<TextBox>(window, t => t.Watermark == "Choose a folder, or type its path").Focus();
                await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(50));
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task CombineIsAButtonUnderTheLineAndTheFocusGoesToDone()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.None));
        ServeFolders(api);
        var ui = await ViewShell.Create(api, name: "add-music-view");
        var window = ui.Window(1280, 800);
        window.Activate();
        try
        {
            ui.Shell.OpenAddMusic();
            var wizard = (AddMusicWizard)ui.Shell.Modal!;
            wizard.Path = "/music";
            wizard.Enter();
            api.AddMusicFolders(Arg.Any<AddMusicFoldersRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<MusicFoldersAddedDto>(
                new CoralApiException(new ApiError { Error = "No folder was added." }, System.Net.HttpStatusCode.BadRequest)
                {
                    FolderProblems = [new FolderProblem { Path = "/music", Reason = FolderProblemReason.ContainsMusicFolder,
                        Message = "Coral already has /music/House, which is inside this folder.", Folders = ["/music/House"] }],
                }));
            await wizard.DoneCommand.ExecuteAsync(null);
            Button? Combine() => window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Content is "Combine" && b.IsEffectivelyVisible);
            await Gpus.Pump(() => Combine() is { Bounds.Height: > 0 });
            if (Dir is { Length: > 0 }) await Save(window, "wizard-combine.png");
            var at = Combine()!.TranslatePoint(new Point(20, 16), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            await Gpus.Pump(() => Combine() is null);
            Assert.Equal("Done", (window.FocusManager!.GetFocusedElement() as Button)?.Content);
            Find<TextBlock>(window, t => t.Text == "Coral combines it with House. Plays, favourites and playlists stay.");
            if (Dir is { Length: > 0 }) await Save(window, "wizard-combined.png");
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>A long name in the server's folder list is cut at its end: the tooltip has all of it.</summary>
    [AvaloniaFact]
    public async Task ANameInTheFolderListHasATooltip()
    {
        const string name = "Break & Total Science - Gun Finger & Acquiesce (2022) [TRIII001] [WEB FLAC] [24 bit]";
        var api = Gpus.Api(Gpus.Status(GpuStateDto.None));
        api.RootDirectories(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>(["/srv/" + name]));
        var ui = await ViewShell.Create(api, name: "add-music-view");
        var window = ui.Window(1040, 720);
        try
        {
            ui.Shell.OpenAddMusic();
            Button? Row() => window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("dir") && b.IsEffectivelyVisible);
            await Gpus.Pump(() => Row() is not null);
            Assert.Equal(name, ToolTip.GetTip(Row()!));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>A long path: its start is cut, and the folder's own name is whole.</summary>
    [AvaloniaTheory]
    [InlineData("Untrue", 1)]
    [InlineData("Break & Total Science - Gun Finger & Acquiesce (2022) [TRIII001] [WEB FLAC]", 2)]
    public void ALongPathKeepsTheFoldersName(string name, int lines)
    {
        var path = "/mnt/volumes/backup/music/lossless/albums/drum and bass/singles/" + name;
        var shown = new FolderPath { Path = path };
        var window = new Window { Width = 400, Height = 200, Content = new Border { Child = shown } };
        window.Show();
        try
        {
            var parts = shown.GetVisualDescendants().OfType<TextBlock>().ToList();
            Assert.Equal("/" + name, parts[1].Text);
            Assert.Equal(lines, parts[1].TextLayout.TextLines.Count);
            Assert.DoesNotContain(parts[1].TextLayout.TextLines, l => l.HasCollapsed);
            Assert.True(parts[0].TextLayout.TextLines[0].HasCollapsed);
            Assert.True(parts[1].Bounds.Right <= shown.Bounds.Width + 0.5);
            Assert.Equal(path, ToolTip.GetTip(shown));
            Assert.Equal(path, Avalonia.Automation.AutomationProperties.GetName(shown));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Pictures()
    {
        if (Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        var api = Gpus.Api(Gpus.Status(GpuStateDto.None));
        api.MusicFolders(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<MusicFolderDto>>(
            [new MusicFolderDto { Id = Guid.NewGuid(), Path = "/media/Albums", TrackCount = 300, LastScan = DateTimeOffset.UnixEpoch }]));
        ServeFolders(api);
        var ui = await ViewShell.Create(api, name: "add-music-view");
        var shell = ui.Shell;
        shell.Username = "sam";
        var window = ui.Window(1280, 800);
        shell.PickFolders = () => Task.FromResult<IReadOnlyList<string>>(["/home/sam/Music", "/home/sam/Downloads", "/mnt/usb/2001 - All Eyez On Me"]);
        try
        {
            foreach (var (theme, t) in new[] { (ThemeVariant.Dark, "dark"), (ThemeVariant.Light, "light") })
            {
                app.RequestedThemeVariant = theme;
                shell.UsesThisComputer = false;
                shell.Navigate(new MusicFoldersPageViewModel(shell));
                await Save(window, $"folders-{t}.png");

                api.MusicFolders(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<MusicFolderDto>>(
                    LongPaths.Select(p => new MusicFolderDto { Id = Guid.NewGuid(), Path = p, TrackCount = 300, LastScan = DateTimeOffset.UnixEpoch }).ToList()));
                shell.Navigate(new MusicFoldersPageViewModel(shell));
                await Save(window, $"long-paths-{t}.png");
                api.MusicFolders(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<MusicFolderDto>>(
                    [new MusicFolderDto { Id = Guid.NewGuid(), Path = "/media/Albums", TrackCount = 300, LastScan = DateTimeOffset.UnixEpoch }]));
                shell.Navigate(new MusicFoldersPageViewModel(shell));

                shell.OpenAddMusic();
                await Save(window, $"wizard-empty-{t}.png");
                var wizard = (AddMusicWizard)shell.Modal!;
                await Counting(api, wizard);
                await Save(window, $"wizard-counting-{t}.png");
                await Problems(api, wizard);
                await Save(window, $"wizard-error-{t}.png");
                shell.CloseModalCommand.Execute(null);

                var page = (MusicFoldersPageViewModel)shell.CurrentPage!;
                page.OpenCommand.Execute(page.Folders[0]);
                await Save(window, $"music-folder-{t}.png");
                shell.CloseModalCommand.Execute(null);

                shell.UsesThisComputer = true;
                shell.OpenAddMusic();
                await Save(window, $"this-computer-empty-{t}.png");
                wizard = (AddMusicWizard)shell.Modal!;
                await wizard.ChooseFoldersCommand.ExecuteAsync(null);
                await Save(window, $"this-computer-chosen-{t}.png");
                shell.CloseModalCommand.Execute(null);
            }
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Dark;
            window.Close();
            Motion.Override = null;
        }
    }

    private static async Task Save(Window window, string name)
    {
        Directory.CreateDirectory(Dir!);
        await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(400));
        window.CaptureRenderedFrame()?.Save(Path.Combine(Dir!, name));
    }
}
