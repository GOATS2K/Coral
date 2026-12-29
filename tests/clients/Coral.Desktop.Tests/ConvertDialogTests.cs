using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>The Convert window's presets, and the shell's way from a menu to the converter.</summary>
[Collection(nameof(Snapshots))]
public sealed class ConvertDialogTests
{
    private static ConvertTrackDto Track(string title) => new()
        { TrackId = Guid.NewGuid(), FileName = "s.flac", SourceNames = ["s.flac"], Readable = true, Lossy = false, Tags = new Dictionary<string, string> { ["artist"] = "Moon Band", ["title"] = title }, OtherFiles = [] };

    private readonly List<IReadOnlyList<ConvertPreset>> _saved = [];
    private ConvertPreset? _converted;

    private ConvertDialog Dialog(params ConvertTrackDto[] tracks) => new(tracks, ConvertPreset.ReadyMade, p => _saved.Add(p.ToList()), p => _converted = p)
    {
        PickFolder = () => Task.FromResult<string?>("/stick"),
        Deleted = (gone, index) => _deleted = new(gone, index),
    };

    private sealed record Gone(ConvertPreset Preset, int Index);
    private Gone? _deleted;

    private static void Pick(IReadOnlyList<MenuEntry> menu, string label) => menu.First(m => m.Label == label).Pick!();

    [Fact]
    public void AChangeIsKeptAtOnce_AndShows()
    {
        var dialog = Dialog(Track("Tide"));
        dialog.Name = "USB";
        Pick(dialog.QualityMenu(), "320 kbps");
        Pick(dialog.LossyMenu(), "Convert");
        Pick(dialog.ExistingMenu(), "Replace");
        Pick(dialog.FolderMenu(), "Choose folder…");
        Pick(dialog.Id3Menu(), "2.4");
        dialog.OtherFiles = "*.jpg; *.png";
        dialog.Cover = false;
        var expected = new ConvertPreset("USB", ConvertFormat.Mp3, Bitrate: 320, CopyLossy: false, Existing: ExistingFile.Replace, Folder: "/stick", Id3: 4, OtherFiles: "*.jpg; *.png", Cover: false);
        Assert.Equal(expected, _saved[^1][0]);
        Assert.Equal(["*.jpg", "*.png"], expected.OtherFilePatterns);
        Assert.Equal(("USB", "320 kbps", "/stick"), (dialog.Presets[0].Name, dialog.Quality, dialog.Folder));
        dialog.ConvertCommand.Execute(null);
        Assert.Equal(expected, _converted);
    }

    [Fact]
    public void AnotherFormatHasItsOwnQuality()
    {
        var dialog = Dialog(Track("Tide"));
        dialog.Formats.First(f => f.Label == "FLAC").PickCommand.Execute(null);
        Assert.Equal(("Bit depth", "Same as source", false), (dialog.QualityLabel, dialog.Quality, dialog.HasId3));
        Assert.Equal("Moon Band - Tide.flac", Assert.Single(dialog.NewNames).Name);
        dialog.Formats.First(f => f.Label == "AAC").PickCommand.Execute(null);
        Assert.Equal(("Quality", "256 kbps"), (dialog.QualityLabel, dialog.Quality));
        Assert.Equal("Moon Band - Tide.m4a", Assert.Single(dialog.NewNames).Name);
    }

    [Theory]
    [InlineData("{title", "A { has no }.")]
    [InlineData("", "The template gives no file name.")]
    [InlineData("  ", "The template gives no file name.")]
    [InlineData("{album}/", "The template gives no file name.")]
    [InlineData("{title}/..", "The template gives no file name.")]
    [InlineData("{title}{album?/}", "The template gives no file name.")]
    public void AWrongTemplateSaysWhy_AndNothingStarts(string template, string why)
    {
        var dialog = Dialog(Track("Tide"));
        dialog.Template = template;
        Assert.Equal((why, true, 0), (dialog.TemplateNote, dialog.TemplateIsWrong, dialog.NewNames.Count));
        Assert.False(dialog.ConvertCommand.CanExecute(null));
        dialog.Template = "{title}";
        Assert.True(dialog.ConvertCommand.CanExecute(null));
    }

    [Fact]
    public void ProblemsComeFirst_ThenFourNames_ThenShowAll()
    {
        var dialog = Dialog([.. Enumerable.Range(1, 6).Select(i => Track($"T{i}")), Track("")]);
        Assert.Equal(["Title is empty", "s.flac", "s.flac", "s.flac", "s.flac"], dialog.NewNames.Select(n => n.Below));
        Assert.Equal((true, "Show all 7"), (dialog.HasMoreNames, dialog.ShowAllLabel));
        dialog.ShowAllCommand.Execute(null);
        Assert.Equal((7, false), (dialog.NewNames.Count, dialog.HasMoreNames));
    }

    [Fact]
    public void PresetsAreMadeCopiedAndDeleted_AndUndoPutsOneBack()
    {
        var dialog = Dialog(Track("Tide"));
        dialog.NewCommand.Execute(null);
        Assert.Equal("New preset", dialog.Name);
        Pick(dialog.PresetMenu(dialog.Presets[2]), "Copy");
        Assert.Equal(("AIFF copy", 8), (dialog.Name, dialog.Presets.Count));
        var before = dialog.Presets.Select(p => p.Name).ToList();
        Pick(dialog.PresetMenu(dialog.Presets[^1]), "Delete");
        Assert.Equal(("New preset", 7), (dialog.Name, _saved[^1].Count));
        dialog.PutBack(_deleted!.Preset, _deleted.Index);
        Assert.Equal(before, dialog.Presets.Select(p => p.Name));
        Assert.Equal("New preset", dialog.Name);
        while (dialog.Presets.Count > 1) Pick(dialog.PresetMenu(dialog.Presets[0]), "Delete");
        Assert.Null(dialog.PresetMenu(dialog.Presets[0]).First(m => m.Label == "Delete").Pick);
    }

    private static readonly SimpleTrackDto Song = Make.Track("Tide");

    /// <summary>A signed-in shell whose server makes any file; its preferences are in <paramref name="prefs"/>.</summary>
    private static async Task<ViewShell> Shell(string prefs, string? folder, int bytes = 3)
    {
        var api = Make.Api();
        api.ConvertTracks(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns([Track("Tide"), Track("Low")]);
        api.ConvertTrack(Arg.Any<Guid>(), Arg.Any<ConvertPreset>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(ci => ci.ArgAt<Stream>(2).WriteAsync(new byte[bytes]).AsTask());
        var ui = await ViewShell.Create(api, name: "convert-flow", preferences: new PreferencesStore(prefs));
        ui.Shell.PickFolder = () => Task.FromResult(folder);
        return ui;
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; !done(); i++)
        {
            Assert.True(i < 500, "waited 10 s");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
    }

    private static string NewFolder() => Directory.CreateDirectory(Path.Combine(TestTemp.Root, $"convert-flow-{Guid.NewGuid():N}")).FullName;

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task FromTheMenuToTheFiles_AskingWhenSomeExist()
    {
        string folder = NewFolder(), prefs = NewFolder();
        var ui = await Shell(prefs, folder);
        var shell = ui.Shell;
        MenuEntry Convert(string preset) => shell.TrackMenu(new TrackTarget(Song)).First(m => m.Label == "Convert").Children!.First(c => c.Label == preset);

        Convert("AIFF").Pick!();
        await Until(() => shell.Toast?.Text == "2 files converted.");
        Assert.Equal("Open folder", shell.Toast!.Pill);
        Assert.Equal(["Moon Band - Low.aiff", "Moon Band - Tide.aiff"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
        // A track that is in a playlist twice is one file
        await shell.ConvertTracks(() => Task.FromResult<IReadOnlyList<SimpleTrackDto>>([Song, Song]), ConvertPreset.ReadyMade[2] with { Name = "AIFF", Existing = ExistingFile.Skip });
        await Until(() => shell.Toast?.Text == "0 files converted. 2 skipped.");
        await ui.Api.Received().ConvertTracks(Arg.Is<IReadOnlyList<Guid>>(ids => ids.Count == 1), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
        shell.SavePrefs(shell.Prefs with { ConvertPresets = [ConvertPreset.ReadyMade[2], .. ConvertPreset.ReadyMade.Where(p => p.Name != "AIFF")] });
        // The last used one is first, also after a restart
        Assert.Equal("AIFF", shell.TrackMenu(new TrackTarget(Song)).First(m => m.Label == "Convert").Children![0].Label);
        Assert.Equal(["AIFF", "MP3 V0", "MP3 320", "WAV", "FLAC", "AAC 256"], new PreferencesStore(prefs).Load().ConvertPresets!.Select(p => p.Name));

        File.Delete(Path.Combine(folder, "Moon Band - Low.aiff"));
        Convert("AIFF").Pick!();
        await Until(() => shell.Modal is FilesExistDialog);
        var ask = (FilesExistDialog)shell.Modal!;
        Assert.Equal(("1 file exists already", "Skip makes the other 1. Replace makes all 2."), (ask.Title, ask.Body));
        ask.SkipCommand.Execute(null);
        await Until(() => shell.Toast?.Text == "1 file converted. 1 skipped.");
        Assert.Null(shell.Modal);
    }

    [Avalonia.Headless.XUnit.AvaloniaTheory]
    [InlineData("open")]
    [InlineData("closed")]
    [InlineData("another")]
    public async Task UndoOfADelete_KeepsWhatChangedMeanwhile(string window)
    {
        var ui = await Shell(NewFolder(), NewFolder());
        var shell = ui.Shell;
        async Task<ConvertDialog> Open()
        {
            await shell.ConvertTracks(() => Task.FromResult<IReadOnlyList<SimpleTrackDto>>([Song]), null);
            return Assert.IsType<ConvertDialog>(shell.Modal);
        }
        var dialog = await Open();
        Pick(dialog.PresetMenu(dialog.Presets.Single(p => p.Name == "AIFF")), "Delete");
        Assert.Equal("AIFF deleted", shell.Toast!.Text);
        if (window != "open") shell.CloseModalCommand.Execute(null);
        if (window == "another") dialog = await Open();
        if (window != "closed")
        {
            dialog.Name = "Changed";
            dialog.NewCommand.Execute(null);
        }
        else shell.SavePrefs(shell.Prefs with { ConvertPresets = [.. shell.Prefs.ConvertPresets!.Skip(1), ConvertPreset.ReadyMade[0] with { Name = "Changed" }] });

        await shell.UndoToastCommand.ExecuteAsync(null);

        string[] expected = window == "closed" ? ["MP3 320", "WAV", "AIFF", "FLAC", "AAC 256", "Changed"] : ["Changed", "MP3 320", "AIFF", "WAV", "FLAC", "AAC 256", "New preset"];
        Assert.Equal(expected, shell.Prefs.ConvertPresets!.Select(p => p.Name));
        if (window != "closed") Assert.Equal(("New preset", 7), (dialog.Name, dialog.Presets.Count));
    }

    [Avalonia.Headless.XUnit.AvaloniaTheory]
    [InlineData("{title", "A { has no }.")]
    [InlineData("{album}/", "The template gives no file name.")]
    public async Task ABrokenPresetInTheMenu_OpensTheWindowOnIt_AndWritesNothing(string template, string why)
    {
        var folder = NewFolder();
        var ui = await Shell(NewFolder(), folder);
        var shell = ui.Shell;
        // Typed halfway, then the window was closed
        shell.SavePrefs(shell.Prefs with { ConvertPresets = [ConvertPreset.ReadyMade[0], new("Mine", ConvertFormat.Mp3, Vbr: 0, Folder: folder, Template: template)] });

        shell.TrackMenu(new TrackTarget(Song)).First(m => m.Label == "Convert").Children!.First(c => c.Label == "Mine").Pick!();
        await Until(() => shell.Modal is ConvertDialog);

        var dialog = (ConvertDialog)shell.Modal!;
        Assert.Equal(("Mine", why, true), (dialog.Name, dialog.TemplateNote, dialog.TemplateIsWrong));
        Assert.False(dialog.ConvertCommand.CanExecute(null));
        await ui.Api.DidNotReceive().ConvertTrack(Arg.Any<Guid>(), Arg.Any<ConvertPreset>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>());
        Assert.Empty(Directory.GetFileSystemEntries(folder));

        // Put right in the window, it starts
        dialog.Template = "{title}";
        dialog.ConvertCommand.Execute(null);
        await Until(() => shell.Toast?.Text == "2 files converted.");
        Assert.Equal(["Low.mp3", "Tide.mp3"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task AFailedFileOpensTheList_CancelStops_AndAMissingFolderIsSaid()
    {
        var folder = NewFolder();
        var ui = await Shell(NewFolder(), folder);
        var shell = ui.Shell;
        var preset = ConvertPreset.ReadyMade[0] with { Folder = folder, Existing = ExistingFile.Skip };
        Task Start(ConvertPreset p) => shell.ConvertTracks(() => Task.FromResult<IReadOnlyList<SimpleTrackDto>>([Song]), p);

        ui.Api.ConvertTracks(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns([Track("Tide"), Track("")]);
        await Start(preset);
        await Until(() => shell.Modal is NotSavedDialog);
        var failed = (NotSavedDialog)shell.Modal!;
        Assert.Equal(("1 file not converted", "1 file converted.", "Title is empty."), (failed.Title, failed.Body, Assert.Single(failed.Files).Reason));
        shell.Modal = null;

        ui.Api.ConvertTracks(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns([Track("Slow")]);
        ui.Api.ConvertTrack(Arg.Any<Guid>(), Arg.Any<ConvertPreset>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(ci => Task.Delay(Timeout.Infinite, ci.ArgAt<CancellationToken>(3)));
        await Start(preset);
        await Until(() => shell.Toast?.Text == "Converting · 0 of 1");
        Assert.Equal("Cancel", shell.Toast!.Pill);
        shell.ToastPillCommand.Execute(null);
        await Until(() => shell.Toast?.Text == "Stopped. 0 files converted.");

        await Start(preset with { Folder = Path.Combine(folder, "gone") });
        Assert.Equal("Can’t find the folder.", shell.Toast!.Text);
        Assert.False(Directory.Exists(Path.Combine(folder, "gone")));
        shell.GoOffline();
        await Start(preset);
        Assert.Equal("Can’t convert offline.", shell.Toast!.Text);
    }
}
