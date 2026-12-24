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
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// The wizard's dialog in a real window: Enter, and a low window. With CORAL_VIEW_OUT set, each state is saved as a
/// PNG, dark and light: the server's folder list, and "Use this computer" with the system's folder window.
/// </summary>
[Collection(nameof(Snapshots))]
public class AddMusicViewTests
{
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
