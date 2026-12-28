using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>
/// Convert on the real music of the <c>coral</c> server (<see cref="RealServer"/>): the menu, the window, the question
/// about files that exist, the progress and the end. Saves convert-*.png to CORAL_VIEW_OUT. Returns at once without a server.
/// </summary>
[Collection(nameof(Snapshots))]
public class ConvertViewTests
{
    private static readonly ConvertPreset Usb = ConvertPreset.ReadyMade[0] with
    {
        Name = "USB stick", Folder = OperatingSystem.IsWindows() ? @"E:\Music" : "/media/usb/Music", Template = "{year?} - {album?}/{track? - }{artist} - {title}",
        Existing = ExistingFile.Skip, OtherFiles = "*.jpg",
    };

    [AvaloniaTheory]
    [InlineData("dark")]
    [InlineData("light")]
    public async Task ConvertDrawsRealMusic(string theme)
    {
        if (RealServer.Url is null) return;
        Motion.Override = true;
        Application.Current!.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var api = await RealServer.SignIn();
        var ui = await ViewShell.Create(api, name: "convert");
        var shell = ui.Shell;
        var window = ui.Window();
        try
        {
            var found = (await api.TrackPage(TrackSort.Title, "Mountains", 0, 50)).Tracks.First(t => t.Album.Name == "Mountains");
            shell.OpenAlbum(found.Album.Id);
            await Pump(() => shell.CurrentPage is AlbumPageViewModel { IsLoading: false, Extras.IsCompleted: true }, 20);
            await Pump(() => false, 2);

            // The album's menu, with Convert › open
            var more = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("circle40") && b.IsEffectivelyVisible
                && Avalonia.Automation.AutomationProperties.GetName(b) is "More" or "More actions");
            var menu = MenuHost.Show(more, shell.MenuFor(shell.CurrentPage)!, atPointer: false);
            await Pump(() => false, 0.3);
            var item = menu.GetVisualDescendants().OfType<MenuItem>().First(i => i.Header as string == "Convert");
            item.IsSelected = true;
            item.IsSubMenuOpen = true;
            await Save(window, $"convert-menu-{theme}.png");
            menu.Close();

            // An album, a loose tune, an MP3 and a file without tags
            var tracks = shell.CurrentPage is AlbumPageViewModel page ? page.Tracks.OfType<TrackRowViewModel>().Take(4).Select(r => r.Track.Id).ToList() : [];
            foreach (var find in new[] { "Rastafari Anthem", "Hustlers", "Lean back" })
                tracks.AddRange((await api.TrackPage(TrackSort.Title, find, 0, 1)).Tracks.Select(t => t.Id));
            var files = await Tracks(api, tracks);
            var dialog = new ConvertDialog(files, [Usb, .. ConvertPreset.ReadyMade], _ => { }, _ => { });
            shell.Modal = dialog;
            await Save(window, $"convert-window-{theme}.png");
            var quality = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "QualityButton");
            var levels = MenuHost.Show(quality, dialog.QualityMenu(), atPointer: false);
            await Save(window, $"convert-window-quality-{theme}.png");
            levels.Close();
            var scroll = window.GetVisualDescendants().OfType<ConvertView>().Single().GetVisualDescendants().OfType<ScrollViewer>().Last(s => s.Extent.Height > s.Viewport.Height + 100);
            dialog.ShowAllCommand.Execute(null);
            await Pump(() => false, 0.2);
            scroll.Offset = new Vector(0, 400);
            await Save(window, $"convert-window-names-{theme}.png");
            scroll.ScrollToEnd();
            await Save(window, $"convert-window-end-{theme}.png");

            // AIFF: a bit depth in place of the quality
            scroll.Offset = default;
            dialog.Presets.First(p => p.Name == "AIFF").PickCommand.Execute(null);
            await Save(window, $"convert-window-aiff-{theme}.png");

            shell.Modal = new FilesExistDialog(10, 13, () => { }, () => { });
            await Save(window, $"convert-exist-{theme}.png");
            shell.Modal = null;

            shell.ShowToast(new ToastViewModel(null, "Converting · 5 of 13", null) { Icon = Icons.Convert, Sticky = true, Progress = 5 / 13.0, Pill = "Cancel", PillAction = () => { }, QuietPill = true });
            await Save(window, $"convert-progress-{theme}.png");
            shell.ShowToast(new ToastViewModel(null, "13 files converted.", null) { Icon = Icons.Convert, Pill = "Open folder", PillAction = () => { }, QuietPill = true });
            await Save(window, $"convert-done-{theme}.png");
            shell.Toast = null;

            FileResultDto Failed(ConvertTrackDto f, string why) => new() { TrackId = f.TrackId, FileName = f.FileName, Outcome = default, Reason = why, CanSaveInCoral = false };
            shell.Modal = new NotSavedDialog([Failed(files[5], "Title is empty."), Failed(files[2], "Coral can’t read this file.")], 11, null, "converted");
            await Save(window, $"convert-failed-{theme}.png");
        }
        finally
        {
            window.Close();
            Motion.Override = null;
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    /// <summary>
    /// The tracks as Convert gets them. The scratch server is main's: until it has Convert, the tags come from the tag editor.
    /// </summary>
    private static async Task<IReadOnlyList<ConvertTrackDto>> Tracks(ICoralApi api, IReadOnlyList<Guid> ids)
    {
        try
        {
            return await api.ConvertTracks(ids, []);
        }
        catch (CoralApiException e) when (e.Status is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.MethodNotAllowed)
        {
            return (await api.ReadTags(ids)).Select(TagFile.From).Select(f => new ConvertTrackDto
            {
                TrackId = f.Id, FileName = f.FileName, SourceNames = [f.FileName], Readable = true, Lossy = Path.GetExtension(f.FileName) is ".mp3" or ".m4a", Tags = f.Tags.ToDictionary(), OtherFiles = [],
            }).ToList();
        }
    }

    private static async Task Save(Window window, string name)
    {
        await Pump(() => false, 0.4);
        if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name));
    }

    private static async Task Pump(Func<bool> until, double seconds)
    {
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(seconds);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(20);
        }
    }
}
