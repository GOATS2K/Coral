using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Tag to filename in the tag editor.</summary>
public partial class TagEditorViewTests
{
    private static readonly CoralApiException Gone = new(new ApiError { Error = "The server is gone." }, System.Net.HttpStatusCode.InternalServerError);
    /// <param name="Track">1 for the first track.</param>
    private sealed record TrackProblem(int Track, NameProblem Problem);
    private sealed record WrongTemplate(string Template, string Says);

    private static NamesCheckDto Problems(params TrackProblem[] list) => new() { Problems = list.ToDictionary(p => Tracks[p.Track - 1].Id.ToString(), p => p.Problem), OldFolders = 0, Folders = new Dictionary<string, string>() };

    /// <summary>The app with the editor open. The server's files, its answers and what it was asked are here.</summary>
    private sealed class Names : IDisposable
    {
        public required ViewShell View { get; init; }
        public required Window Window { get; init; }
        public required TagEditorDialog Editor { get; init; }
        public IReadOnlyList<TrackTagsDto> Files { get; set; } = Read;
        public Func<IReadOnlyList<TrackNameDto>, Task<NamesCheckDto>> Check { get; set; } = _ => Task.FromResult(Problems());
        public Func<IReadOnlyList<TrackNameDto>, Task<TagsSaveResultDto>> Rename { get; set; } = n => Task.FromResult(Saved(n.Count));
        public List<IReadOnlyList<TrackNameDto>> Checked { get; } = [];
        public List<IReadOnlyList<TrackNameDto>> Renamed { get; } = [];
        public ShellViewModel Shell => View.Shell;
        public Button RenameFiles => Window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RenameFilesButton");
        public IEnumerable<string> Shown => Editor.NewNames.Select(n => n.Name);

        public static async Task<Names> Open(IReadOnlyList<string>? recent = null)
        {
            var api = Api();
            Names? app = null;
            api.TagEditorSettings(Arg.Any<CancellationToken>()).Returns(new TagEditorSettingsDto { SaveTo = SaveTarget.Files, RecentNameTemplates = recent ?? [] });
            api.ReadTags(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(_ => app?.Files ?? Read);
            api.CheckNames(Arg.Any<IReadOnlyList<TrackNameDto>>(), Arg.Any<CancellationToken>()).Returns(ci =>
            {
                app!.Checked.Add(ci.ArgAt<IReadOnlyList<TrackNameDto>>(0));
                return app.Check(app.Checked[^1]);
            });
            api.RenameFiles(Arg.Any<IReadOnlyList<TrackNameDto>>(), Arg.Any<CancellationToken>()).Returns(ci =>
            {
                app!.Renamed.Add(ci.ArgAt<IReadOnlyList<TrackNameDto>>(0));
                return app.Rename(app.Renamed[^1]);
            });
            var view = await ViewShell.Create(api, name: "tag-names");
            var window = view.Window();
            return app = new Names { View = view, Window = window, Editor = await OpenFromAlbumMenu(view.Shell, window) };
        }

        /// <summary>Opens the pane and waits until the server has checked the names.</summary>
        public async Task ToNames()
        {
            Press(Window, "Tag to filename");
            await Ready();
        }

        public async Task Ready()
        {
            await Pump(() => RenameFiles.IsEffectivelyEnabled);
            Assert.True(RenameFiles.IsEffectivelyEnabled);
        }

        public async Task Type(string template)
        {
            Box(Window, "Template").Text = template;
            await Pump(() => false, TimeSpan.FromMilliseconds(400));
        }

        /// <summary>The files as the server has them once they got the names asked for last.</summary>
        public void OnDisk() => Files = Files.Select(f => Renamed[^1].FirstOrDefault(n => n.TrackId == f.TrackId) is { } n ? f with { FileName = n.FileName } : f).ToList();

        public void Esc() => Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);

        public void Dispose() => Window.Close();
    }

    [AvaloniaFact]
    public async Task TagToFilenameShowsEveryNewNameRenamesTheFilesAndUndoes()
    {
        using var app = await Names.Open(recent: ["{track}. {title}"]);
        await app.ToNames();
        // The user's recent template comes first
        Assert.Equal("{track}. {title}", app.Editor.RenameTemplate);
        app.Editor.TemplatesMenu().Single(e => e.Label == "Number, artist, title").Pick!();
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        await app.Ready();
        var texts = Texts(app.Window);
        foreach (var text in new[] { "01 - Test Artist - Paper Lantern.flac", "Now 01 - Paper Lantern.flac", "Back", "Rename 3 files" })
            Assert.Contains(text, texts);
        foreach (var text in new[] { "Save to", "Save", "Cancel", "Add tag", "Album artist", "Your changes are not saved. New names use the saved tags." })
            Assert.DoesNotContain(text, texts);
        Snap(app.Window, "tag-names");

        app.Editor.TemplatesMenu().Single(e => e.Label == "{track}. {title}").Pick!();
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        await app.Ready();
        var shown = app.Shown.ToList();
        Assert.Equal(["01. Paper Lantern.flac", "02. Quiet Harbour (feat. Guest Person).flac", "03. Copper Field.flac"], shown);
        // Enter renames, as the button
        Box(app.Window, "Template").Focus();
        app.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Pump(() => app.Shell.Modal is null);
        Assert.Null(app.Shell.Modal);
        Assert.Equal(shown, Assert.Single(app.Renamed).Select(n => n.FileName));
        Assert.Equal(Tracks.Select(t => t.Id), app.Renamed[0].Select(n => n.TrackId));
        Assert.Equal("Renamed 3 files.", app.Shell.Toast?.Text);
        await app.View.Api.Received(1).SaveTagEditorSettings(Arg.Is<TagEditorSettingsDto>(s => s.RecentNameTemplates[0] == "{track}. {title}"), Arg.Any<CancellationToken>());

        app.View.Api.UndoTags(Arg.Any<CancellationToken>()).Returns(Saved(3));
        await app.Shell.UndoToastCommand.ExecuteAsync(null);
        await app.View.Api.Received(1).UndoTags(Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task AFolderInTheTemplateGroupsTheNamesAndIsSent()
    {
        using var app = await Names.Open(recent: ["{track}. {title}", "{artist}/{title}"]);
        // Fill from filename reads the name alone
        Assert.DoesNotContain(app.Editor.TemplatesMenu(), e => e.Label is "Album folder" or "{artist}/{title}");
        // The second track has no year: it stays where it is
        app.Files = Read.Select((f, i) => i == 1 ? f with { Tags = f.Tags.Where(t => t.Key != "date").ToList() } : f).ToList();
        app.Check = n => Task.FromResult(Problems() with
        {
            OldFolders = 1, Folders = n.Any(x => x.Folder == "Test Artist/2021 - Made Up Album") ? new Dictionary<string, string> { ["Test Artist/2021 - Made Up Album"] = "TEST artist/2021 - Made Up Album" } : [],
        });
        await app.ToNames();
        Assert.All(app.Editor.NewNames, n => Assert.Null(n.Folder));
        Assert.Contains("{artist}/{title}", app.Editor.TemplatesMenu().Select(e => e.Label));
        app.Editor.TemplatesMenu().Single(e => e.Label == "Album folder").Pick!();
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        await app.Ready();

        var texts = Texts(app.Window);
        foreach (var text in new[] { "TEST artist/2021 - Made Up Album", "Test Artist/Made Up Album", "The files move to this folder, with everything else in the old one.", "Year is empty", "Rename 2 files" })
            Assert.Contains(text, texts);
        Assert.Equal(["TEST artist/2021 - Made Up Album", null, "Test Artist/Made Up Album"], app.Editor.NewNames.Select(n => n.Folder));
        Snap(app.Window, "tag-names-folders");
        app.Editor.RenameCommand.Execute(null);
        await Pump(() => app.Shell.Modal is null);
        Assert.All(Assert.Single(app.Renamed), n => Assert.Equal("Test Artist/2021 - Made Up Album", n.Folder));
    }

    [AvaloniaTheory]
    [InlineData(0, "The files move to these folders.")]
    [InlineData(2, "The files move to these folders, with everything else in the old ones.")]
    public async Task TheLineAboutTheMoveSaysWhatElseGoes(int oldFolders, string line)
    {
        using var app = await Names.Open();
        app.Check = _ => Task.FromResult(Problems() with { OldFolders = oldFolders });
        await app.ToNames();
        app.Editor.RenameTemplate = "{title}/{track}";
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        await app.Ready();

        Assert.Contains(line, Texts(app.Window));
    }

    [AvaloniaFact]
    public async Task RenameWaitsForTheServersAnswerAboutTheNamesOnScreen()
    {
        using var app = await Names.Open();
        List<TaskCompletionSource<NamesCheckDto>> answers = [];
        app.Check = _ =>
        {
            answers.Add(new TaskCompletionSource<NamesCheckDto>());
            return answers[^1].Task;
        };
        Press(app.Window, "Tag to filename");
        await Pump(() => answers.Count == 1);
        Assert.Contains("Rename 3 files", Texts(app.Window));
        Assert.False(app.RenameFiles.IsEffectivelyEnabled);

        // A late answer for older names changes nothing
        await app.Type("{title}");
        Assert.Equal(2, answers.Count);
        answers[0].SetResult(Problems(new TrackProblem(1, NameProblem.Taken)));
        await Pump(() => false, TimeSpan.FromMilliseconds(100));
        Assert.False(app.RenameFiles.IsEffectivelyEnabled);
        Assert.Equal("Paper Lantern.flac", app.Shown.First());
        answers[1].SetResult(Problems());
        await app.Ready();

        // Off again with the next key, also before the check goes out
        Box(app.Window, "Template").Text = "{title} {track}";
        Assert.False(app.RenameFiles.IsEffectivelyEnabled);
        await Pump(() => answers.Count == 3);
        answers[2].SetException(Gone);
        await Pump(() => Texts(app.Window).Contains("The server is gone."));
        Assert.Contains("The server is gone.", Texts(app.Window));
        Assert.False(app.RenameFiles.IsEffectivelyEnabled);
        // The next key asks again
        app.Check = _ => Task.FromResult(Problems());
        await app.Type("{title}");
        await app.Ready();
        Assert.DoesNotContain("The server is gone.", Texts(app.Window));
    }

    [AvaloniaFact]
    public async Task AFileThatKeepsItsNameSaysWhy()
    {
        using var app = await Names.Open();
        app.Files = [Tags(1) with { Tags = [.. Tags(1).Tags.Where(t => t.Key is not ("artist" or "title"))] }, Tags(2), Tags(3)];
        app.Check = _ => Task.FromResult(Problems(new TrackProblem(2, NameProblem.Taken)));
        Press(app.Window, "Tag to filename");
        await Pump(() => app.RenameFiles.IsEffectivelyEnabled);
        Assert.Equal(["01 - Paper Lantern.flac", "02 - Quiet Harbour (feat. Guest Person).flac", "03 - Test Artist - Copper Field.flac"], app.Shown);
        Assert.Equal(["Artist & title are empty", "Another file is named 02 - Test Artist - Quiet Harbour (feat. Guest Person).flac", "Now 03 - Copper Field.flac"], app.Editor.NewNames.Select(n => n.Below));
        Assert.Equal([true, true, false], app.Editor.NewNames.Select(n => n.Needs));
        Snap(app.Window, "tag-names-kept");
        app.RenameFiles.Command!.Execute(null);
        await Pump(() => app.Renamed.Count == 1);
        Assert.Equal(Tracks[2].Id, Assert.Single(app.Renamed[0]).TrackId);
    }

    [AvaloniaFact]
    public async Task NamesThatCannotBeUsedAndTemplatesThatAreWrongSayWhy()
    {
        using var app = await Names.Open();
        app.Check = _ => Task.FromResult(Problems(new TrackProblem(1, NameProblem.Reserved), new TrackProblem(2, NameProblem.TooLong)));
        await app.ToNames();
        Assert.Equal(["Windows cannot use the name 01 - Test Artist - Paper Lantern.flac", "The new name is too long", "Now 03 - Copper Field.flac"], app.Editor.NewNames.Select(n => n.Below));

        foreach (var (template, says) in new WrongTemplate[]
                 {
                     new("{artist}//{title}", "The template gives no folder name."), new("{artist}/", "The template gives no file name."), new("{album}", "Some files would get the same name."),
                     new("...", "The template gives no file name."), new("{title", "A { has no }."), new("title}", "A } has no {."), new("{} {title}", "A {} has no tag name."),
                 })
        {
            var asked = app.Checked.Count;
            await app.Type(template);
            Assert.Contains(says, Texts(app.Window));
            Assert.Empty(app.Editor.NewNames);
            Assert.Equal("Rename", app.RenameFiles.Content);
            Assert.False(app.RenameFiles.IsEffectivelyEnabled);
            Assert.Equal(asked, app.Checked.Count);
        }

        // Every file has an empty tag
        await app.Type("{mix} {title}");
        Assert.Contains("Mix is empty. Fill in the tag first, or change the template.", Texts(app.Window));
        Assert.All(app.Editor.NewNames, n => Assert.Equal("Keeps its name", n.Below));
        // The names they have
        await app.Type("{track} - {title}");
        Assert.All(app.Editor.NewNames, n => Assert.Equal("Same name", n.Below));
        Assert.False(app.RenameFiles.IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public async Task TypedValuesStayAfterARenameAndUndoShowsTheOldNamesAgain()
    {
        using var app = await Names.Open();
        Box(app.Window, "Album").Text = "Typed Album";
        app.Rename = names =>
        {
            app.OnDisk();
            return Task.FromResult(Saved(names.Count));
        };
        await app.ToNames();
        Assert.Contains("Your changes are not saved. New names use the saved tags.", Texts(app.Window));
        app.RenameFiles.Command!.Execute(null);
        await Pump(() => !app.Editor.Renaming && app.Editor.Files[0].FileName == "01 - Test Artist - Paper Lantern.flac");
        Assert.Same(app.Editor, app.Shell.Modal);
        Assert.Equal("Typed Album", Box(app.Window, "Album").Text);
        Assert.Equal("Renamed 3 files.", app.Shell.Toast?.Text);

        Press(app.Window, "Tag to filename");
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        Assert.All(app.Editor.NewNames, n => Assert.Equal("Same name", n.Below));
        app.View.Api.UndoTags(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            app.Files = Read;
            return Saved(3);
        });
        await app.Shell.UndoToastCommand.ExecuteAsync(null);
        await Pump(() => app.Editor.NewNames[0].Changes);
        Assert.Equal("Now 01 - Paper Lantern.flac", app.Editor.NewNames[0].Below);

        // Back, then Save sends what was typed, with the stamps the server has now
        Press(app.Window, "Back");
        IReadOnlyList<TrackTagsChangeDto>? sent = null;
        app.View.Api.SaveTags(Arg.Do<IReadOnlyList<TrackTagsChangeDto>>(c => sent = c), Arg.Any<SaveTarget>(), Arg.Any<CancellationToken>(), Arg.Any<bool>()).Returns(Saved(3));
        await app.Editor.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(3, sent!.Count);
        Assert.All(sent, c => Assert.Equal(new Dictionary<string, string> { ["album"] = "Typed Album" }, c.Tags));
    }

    /// <summary>A file renamed by another app since the editor opened: the list has the name it has now.</summary>
    [AvaloniaFact]
    public async Task TheListShowsTheNamesOnTheServer()
    {
        using var app = await Names.Open();
        app.Files = [Tags(1) with { FileName = "other.flac" }, Tags(2), Tags(3)];
        await app.ToNames();
        Assert.Equal("Now other.flac", app.Editor.NewNames[0].Below);
    }

    [AvaloniaFact]
    public async Task ARenameThatFailsAndAFileNotRenamedSayWhy()
    {
        using var app = await Names.Open();
        app.Rename = _ => Task.FromException<TagsSaveResultDto>(Gone);
        await app.ToNames();
        app.RenameFiles.Command!.Execute(null);
        await Pump(() => Texts(app.Window).Contains("The server is gone."));
        Assert.Contains("The server is gone.", Texts(app.Window));
        Assert.True(app.Editor.Renaming);
        Assert.Equal(3, app.Editor.NewNames.Count);

        app.Rename = _ => Task.FromResult(Saved(2, File(1, FileOutcome.Saved), File(2, FileOutcome.NotSaved, "This file is in use.") with { CanSaveInCoral = false }, File(3, FileOutcome.Saved)));
        await app.Ready();
        app.RenameFiles.Command!.Execute(null);
        await Pump(() => Texts(app.Window).Contains("1 file not renamed"));
        var texts = Texts(app.Window);
        foreach (var text in new[] { "1 file not renamed", "2 files renamed.", "02 - Quiet Harbour (feat. Guest Person).flac", "This file is in use." })
            Assert.Contains(text, texts);
        Assert.DoesNotContain("Save in Coral", texts);
        app.Shell.CloseModalCommand.Execute(null);
        Assert.Null(app.Shell.Modal);
    }

    /// <summary>An error without a line for the user: the check and the rename say what did not work.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnUnexpectedErrorSaysTheFilesWereNotRenamed(bool rename)
    {
        using var app = await Names.Open();
        if (rename)
        {
            app.Rename = _ => Task.FromException<TagsSaveResultDto>(new InvalidOperationException("boom"));
            await app.ToNames();
            app.RenameFiles.Command!.Execute(null);
        }
        else
        {
            app.Check = _ => Task.FromException<NamesCheckDto>(new InvalidOperationException("boom"));
            Press(app.Window, "Tag to filename");
        }
        await Pump(() => Texts(app.Window).Contains("Coral could not rename the files."));
        Assert.Contains("Coral could not rename the files.", Texts(app.Window));
    }

    /// <summary>With nothing typed the editor closes, and a failure says why in a toast in place of the progress. The same for a tag save.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailureAfterTheEditorClosedShowsAToast(bool rename)
    {
        using var app = await Names.Open();
        var answer = new TaskCompletionSource<TagsSaveResultDto>();
        app.Rename = _ => answer.Task;
        app.View.Api.SaveTags(Arg.Any<IReadOnlyList<TrackTagsChangeDto>>(), Arg.Any<SaveTarget>(), Arg.Any<CancellationToken>(), Arg.Any<bool>()).Returns(_ => answer.Task);
        app.View.Api.SaveProgress(Arg.Any<CancellationToken>()).Returns(new SaveProgressDto { Kind = SaveKind.Tags, Done = 1, Total = 3 });
        if (rename)
        {
            await app.ToNames();
            app.RenameFiles.Focus();
            app.RenameFiles.Command!.Execute(null);
        }
        else
        {
            Box(app.Window, "Album").Text = "Typed Album";
            app.Editor.ConfirmCommand.Execute(null);
        }
        await Pump(() => app.Editor.Saving is not null);
        app.Esc();
        Assert.Null(app.Shell.Modal);
        await Pump(() => app.Shell.Toast?.HasProgress == true);
        Assert.True(app.Shell.Toast?.HasProgress);

        answer.SetException(Gone);
        await Pump(() => app.Shell.Toast?.Text == "The server is gone.");
        await Pump(() => false, TimeSpan.FromMilliseconds(600));
        Assert.Equal("The server is gone.", app.Shell.Toast?.Text);
        Assert.Null(app.Shell.Modal);
    }

    private enum End { Renamed, OneNot, Failed }

    [AvaloniaTheory]
    [InlineData((int)End.Renamed)]
    [InlineData((int)End.OneNot)]
    [InlineData((int)End.Failed)]
    public async Task EscDuringARenameWithTypedValuesAsksAndKeepEditingHasThem(int ends)
    {
        var end = (End)ends;
        using var app = await Names.Open();
        Box(app.Window, "Album").Text = "Typed Album";
        var answer = new TaskCompletionSource<TagsSaveResultDto>();
        app.Rename = _ => answer.Task;
        await app.ToNames();
        app.RenameFiles.Command!.Execute(null);
        await Pump(() => app.Editor.Busy);
        app.Shell.CloseModalCommand.Execute(null);
        var question = Assert.IsType<ConfirmDialog>(app.Shell.Modal);
        Assert.Equal("Discard your changes?", question.Title);

        if (end == End.Failed) answer.SetException(Gone);
        else answer.SetResult(end == End.Renamed ? Saved(3) : Saved(2, File(2, FileOutcome.NotSaved, "This file is in use.") with { CanSaveInCoral = false }));
        await Pump(() => !app.Editor.Busy);
        Assert.Equal(end switch { End.Renamed => "Renamed 3 files.", End.OneNot => "Renamed 2 files.", _ => "The server is gone." }, app.Shell.Toast?.Text);
        if (end == End.OneNot)
        {
            Assert.Equal("1 file not renamed", Assert.IsType<NotSavedDialog>(app.Shell.Modal).Title);
            app.Shell.CloseModalCommand.Execute(null);
        }
        Assert.Same(question, app.Shell.Modal);
        app.Shell.CloseModalCommand.Execute(null);
        Assert.Same(app.Editor, app.Shell.Modal);
        await Pump(() => Texts(app.Window).Contains("Edit tags"));
        Assert.Equal(end == End.Failed, app.Editor.Renaming);
        if (end == End.Failed)
        {
            Assert.Contains("The server is gone.", Texts(app.Window));
            Press(app.Window, "Back");
        }
        await Pump(() => Boxes(app.Window, "Album").Count == 1);
        Assert.Equal("Typed Album", Box(app.Window, "Album").Text);
    }

    [AvaloniaFact]
    public async Task DiscardDuringARenameClosesTheEditorAndTheRenameGoesOn()
    {
        using var app = await Names.Open();
        Box(app.Window, "Album").Text = "Typed Album";
        var answer = new TaskCompletionSource<TagsSaveResultDto>();
        app.Rename = _ => answer.Task;
        await app.ToNames();
        app.RenameFiles.Command!.Execute(null);
        await Pump(() => app.Editor.Busy);
        app.Shell.CloseModalCommand.Execute(null);
        await Assert.IsType<ConfirmDialog>(app.Shell.Modal).ConfirmCommand.ExecuteAsync(null);
        Assert.Null(app.Shell.Modal);
        answer.SetResult(Saved(3));
        await Pump(() => app.Shell.Toast?.Text == "Renamed 3 files.");
        Assert.Equal("Renamed 3 files.", app.Shell.Toast?.Text);
        Assert.Null(app.Shell.Modal);
    }

    [AvaloniaFact]
    public async Task TheTwoPanesCloseEachOtherAndEscWorksAfterBack()
    {
        using var app = await Names.Open();
        Press(app.Window, "Fill from filename");
        Assert.True(app.Editor.Filling);
        await app.ToNames();
        Assert.False(app.Editor.Filling);
        Press(app.Window, "Fill from filename");
        Assert.True(app.Editor is { Filling: true, Renaming: false });
        Press(app.Window, "Undo fill");

        await app.ToNames();
        var back = app.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "BackButton");
        back.Focus();
        app.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        app.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await Pump(() => app.Window.FocusManager?.GetFocusedElement() is Button { Name: "RenameButton" });
        Assert.False(app.Editor.Renaming);
        // The filenames' values are still in the fields, so Esc asks
        app.Esc();
        Assert.IsType<ConfirmDialog>(app.Shell.Modal);
    }

    /// <summary>The bodies the real client sends: POST api/tracks/names/check and PATCH api/tracks/names.</summary>
    [Fact]
    public async Task TheNamesGoToTheServer()
    {
        var id = Guid.NewGuid();
        foreach (var rename in new[] { false, true })
        {
            var handler = new Recorder(rename ? """{"results":[],"saved":1,"canUndo":true,"albumMoves":[]}""" : "{\"problems\":{\"" + id + "\":\"Taken\"},\"oldFolders\":0,\"folders\":{}}");
            var api = new CoralApi(new Uri("http://203.0.113.5:5036/"), new Tokens("token", null), _ => { }, () => { }, handler);
            TrackNameDto[] names = [new() { TrackId = id, FileName = "01 - Tide.flac" }];
            if (rename) Assert.Equal(1, (await api.RenameFiles(names)).Saved);
            else Assert.Equal(NameProblem.Taken, (await api.CheckNames(names)).Problems[id.ToString()]);
            Assert.Equal(rename ? HttpMethod.Patch : HttpMethod.Post, handler.Method);
            Assert.Equal(rename ? "/api/tracks/names" : "/api/tracks/names/check", handler.Path);
            using var body = JsonDocument.Parse(handler.Body!);
            var track = Assert.Single(body.RootElement.GetProperty("tracks").EnumerateArray());
            Assert.Equal(id, track.GetProperty("trackId").GetGuid());
            Assert.Equal("01 - Tide.flac", track.GetProperty("fileName").GetString());
        }
    }
}
