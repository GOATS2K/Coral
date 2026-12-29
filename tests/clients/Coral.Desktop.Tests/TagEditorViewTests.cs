using System.Net;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// The tag editor drawn by the real views over the fake API, with made-up tracks: opened from the album menu,
/// Save only after a change, the PATCH a save sends, the "not saved" dialog with Save in Coral, and Fill from
/// filename. With CORAL_VIEW_OUT set, each frame is saved.
/// </summary>
[Collection(nameof(Snapshots))]
public partial class TagEditorViewTests
{
    private static readonly string? Out = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
    private static readonly Guid AlbumId = Guid.NewGuid();
    private const string Folder = "Test Artist/Made Up Album";

    private static readonly List<SimpleTrackDto> Tracks =
    [
        Make.Track("Paper Lantern", AlbumId, "Test Artist") with { TrackNumber = 1 },
        Make.Track("Quiet Harbour (feat. Guest Person)", AlbumId, "Test Artist") with { TrackNumber = 2 },
        Make.Track("Copper Field", AlbumId, "Test Artist") with { TrackNumber = 3 },
    ];

    private static TagValueDto Tag(string key, string value) => new() { Key = key, Value = value, CoralOnly = false, Count = 1 };

    /// <summary>The tags of track <paramref name="n"/> (1-based), named "0n - Title.flac".</summary>
    private static TrackTagsDto Tags(int n)
    {
        var t = Tracks[n - 1];
        return new TrackTagsDto
        {
            TrackId = t.Id, FileName = $"{n:00} - {t.Title}.flac", Folder = Folder, Format = "FLAC", Writable = true, Stamp = $"stamp-{n}",
            AppData = n == 1 ? [new AppDataDto { Name = "Serato Markers", Size = 120 }] : [],
            Tags =
            [
                Tag("title", t.Title), Tag("artist", "Test Artist"), Tag("album", "Made Up Album"), Tag("album_artist", "Test Artist"),
                Tag("date", "2021-05-14"), Tag("track", $"{n}"), Tag("genre", n == 3 ? "Ambient" : "Electronic"), Tag("mood", "calm"),
                Tag("label", "Tide Records; Other Org") with { Count = 2 },
            ],
        };
    }

    private static readonly IReadOnlyList<TrackTagsDto> Read = [Tags(1), Tags(2), Tags(3)];

    private static TagsSaveResultDto Saved(int saved, params FileResultDto[] results) => new() { Results = results, Saved = saved, CanUndo = true, AlbumMoves = [] };

    private static FileResultDto File(int n, FileOutcome outcome, string? reason = null) =>
        new() { TrackId = Tracks[n - 1].Id, FileName = Tags(n).FileName, Outcome = outcome, Reason = reason, CanSaveInCoral = reason is not null };

    private static ICoralApi Api(bool admin = true)
    {
        var api = Make.Api(admin);
        api.Album(AlbumId, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = AlbumId, Name = "Made Up Album", ReleaseYear = 2021, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false, Genres = [], Artists = [], Tracks = Tracks,
        });
        api.ReadTags(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(Read);
        api.TagEditorSettings(Arg.Any<CancellationToken>()).Returns(new TagEditorSettingsDto
        {
            SaveTo = SaveTarget.Files, RecentNameTemplates = [],
        });
        api.PreviewCredits(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult<IReadOnlyList<CreditDto>>(ci.ArgAt<string?>(1)?.Contains("feat.") == true
                ? [new CreditDto { Name = "Test Artist", Role = "Main" }, new CreditDto { Name = "Guest Person", Role = "Guest" }]
                : [new CreditDto { Name = "Test Artist", Role = "Main" }]));
        return api;
    }

    private static AlbumTarget Album => new(AlbumId, "Made Up Album", [], null);

    /// <summary>Picks Edit tags in the album menu and waits for the editor.</summary>
    private static async Task<TagEditorDialog> OpenFromAlbumMenu(ShellViewModel shell, Window window)
    {
        var entry = shell.AlbumMenu(Album).Single(e => e.Label == "Edit tags");
        entry.Pick!();
        await Pump(() => shell.Modal is TagEditorDialog && window.GetVisualDescendants().OfType<TagEditorView>().Any());
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        return Assert.IsType<TagEditorDialog>(shell.Modal);
    }

    [AvaloniaFact]
    public async Task EditTagsIsInTheTrackAlbumAndPlaylistMenusForAdminsOnly()
    {
        var admin = await ViewShell.Create(Api(), name: "tag-editor-menus");
        Assert.Contains("Edit tags", admin.Shell.TrackMenu(new TrackTarget(Tracks[0])).Select(e => e.Label));
        Assert.Contains("Edit tags", admin.Shell.AlbumMenu(Album).Select(e => e.Label));
        Assert.Contains("Edit tags", admin.Shell.PlaylistMenu(new PlaylistTarget(Guid.NewGuid(), "Made up list")).Select(e => e.Label));

        var user = await ViewShell.Create(Api(admin: false), name: "tag-editor-menus-user");
        Assert.DoesNotContain("Edit tags", user.Shell.TrackMenu(new TrackTarget(Tracks[0])).Select(e => e.Label));
        Assert.DoesNotContain("Edit tags", user.Shell.AlbumMenu(Album).Select(e => e.Label));
        Assert.DoesNotContain("Edit tags", user.Shell.PlaylistMenu(new PlaylistTarget(Guid.NewGuid(), "Made up list")).Select(e => e.Label));
    }

    [AvaloniaFact]
    public async Task TheAlbumMenuOpensTheEditorAndSaveWaitsForAChange()
    {
        var api = Api();
        TagsBatchSaveDto? sent = null;
        api.SaveTags(Arg.Any<IReadOnlyList<TrackTagsChangeDto>>(), Arg.Any<SaveTarget>(), Arg.Any<CancellationToken>(), Arg.Any<bool>())
            .Returns(ci =>
            {
                sent = new TagsBatchSaveDto { Tracks = ci.ArgAt<IReadOnlyList<TrackTagsChangeDto>>(0), SaveTo = ci.ArgAt<SaveTarget>(1), Remember = ci.ArgAt<bool>(3) };
                return Saved(3, File(1, FileOutcome.Saved), File(2, FileOutcome.Waiting), File(3, FileOutcome.Saved));
            });
        var view = await ViewShell.Create(api, name: "tag-editor-open");
        var window = view.Window();
        try
        {
            var editor = await OpenFromAlbumMenu(view.Shell, window);
            await api.Received(1).ReadTags(Arg.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(Tracks.Select(t => t.Id))), Arg.Any<CancellationToken>());
            var texts = Texts(window);
            foreach (var text in new[] { "Edit tags", "Made Up Album", "Test Artist · 3 files", "Fill from filename",
                         "Album", "Album artist", "Year", "Genre", "Other tags", "Add tag", "Save to", "Files", "Only Coral", "Cancel", "Save" })
                Assert.Contains(text, texts);
            // Several files: no Title or Artist field for all, a row each instead.
            Assert.Equal(3, Boxes(window, "Title").Count);
            Assert.Equal("Different values", Box(window, "Genre").Watermark);
            // Other apps' data is named once its line is opened
            Assert.DoesNotContain("Serato Markers", Texts(window));
            window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "AppDataButton").Command!.Execute(null);
            await Pump(() => Texts(window).Contains("Serato Markers"));
            Assert.Contains("Serato Markers", Texts(window));
            Assert.Equal("calm", Box(window, "MOOD").Text);
            // A field the files store twice says so, as on the web
            Assert.Contains("Label · 2 values", Texts(window));
            // The guest Coral reads from the second title, as a pill at its artist's end.
            await Pump(() => Texts(window).Contains("Guest Person"));
            Assert.Contains("Guest", Texts(window));
            Snap(window, "tag-editor-album");

            var save = Confirm(window);
            Assert.Equal("Save", save.Content);
            Assert.False(save.IsEffectivelyEnabled);

            // A change: a light edge, and Save works.
            var album = Box(window, "Album");
            album.Text = "Made Up Album (Deluxe)";
            Boxes(window, "Title")[2].Text = "Copper Fields";
            await Pump(() => save.IsEffectivelyEnabled);
            Assert.True(album.Classes.Contains("changed"));
            Snap(window, "tag-editor-changed");

            // Typing it back is no change.
            album.Text = "Made Up Album";
            Boxes(window, "Title")[2].Text = "Copper Field";
            await Pump(() => !save.IsEffectivelyEnabled);
            Assert.False(album.Classes.Contains("changed"));

            album.Text = "Made Up Album (Deluxe)";
            Boxes(window, "Title")[2].Text = "Copper Fields";
            // "Different values", typed in and emptied: removed from every file.
            Box(window, "Genre").Text = "A";
            Box(window, "Genre").Text = "";
            await Pump(() => save.IsEffectivelyEnabled);
            save.Command!.Execute(null);
            await Pump(() => view.Shell.Modal is null && sent is not null);

            Assert.NotNull(sent);
            Assert.Equal(SaveTarget.Files, sent.SaveTo);
            Assert.Equal(Tracks.Select(t => t.Id), sent.Tracks.Select(c => c.TrackId));
            Assert.Equal(["stamp-1", "stamp-2", "stamp-3"], sent.Tracks.Select(c => c.Stamp));
            // Shared fields go to every file; an emptied one is removed (""); a row's field only to its own file.
            Assert.Equal(new Dictionary<string, string> { ["album"] = "Made Up Album (Deluxe)", ["genre"] = "" }, sent.Tracks[0].Tags);
            Assert.Equal(new Dictionary<string, string> { ["album"] = "Made Up Album (Deluxe)", ["genre"] = "" }, sent.Tracks[1].Tags);
            Assert.Equal(new Dictionary<string, string> { ["album"] = "Made Up Album (Deluxe)", ["genre"] = "", ["title"] = "Copper Fields" }, sent.Tracks[2].Tags);

            // A waiting file counts as saved: no dialog, the toast with Undo.
            Assert.Equal("Saved 3 files.", view.Shell.Toast?.Text);
            Assert.True(view.Shell.Toast?.HasUndo);
            api.UndoTags(Arg.Any<CancellationToken>()).Returns(Saved(3));
            await view.Shell.UndoToastCommand.ExecuteAsync(null);
            await api.Received(1).UndoTags(Arg.Any<CancellationToken>());
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>The body the real client sends for a save: PATCH api/tracks/tags with each track's changes and where they go.</summary>
    [Fact]
    public async Task ASaveSendsThePatchBody()
    {
        var handler = new Recorder("""{"results":[],"saved":1,"canUndo":true,"albumMoves":[]}""");
        var api = new CoralApi(new Uri("http://203.0.113.5:5036/"), new Tokens("token", null), _ => { }, () => { }, handler);
        var id = Guid.NewGuid();

        await api.SaveTags([new TrackTagsChangeDto { TrackId = id, Tags = new Dictionary<string, string> { ["album"] = "New Name", ["genre"] = "" }, Stamp = "stamp-1" }],
            SaveTarget.Coral);

        Assert.Equal(HttpMethod.Patch, handler.Method);
        Assert.Equal("/api/tracks/tags", handler.Path);
        using var body = JsonDocument.Parse(handler.Body!);
        Assert.Equal("Coral", body.RootElement.GetProperty("saveTo").GetString());
        Assert.True(body.RootElement.GetProperty("remember").GetBoolean());
        var track = Assert.Single(body.RootElement.GetProperty("tracks").EnumerateArray());
        Assert.Equal(id, track.GetProperty("trackId").GetGuid());
        Assert.Equal("stamp-1", track.GetProperty("stamp").GetString());
        Assert.Equal("New Name", track.GetProperty("tags").GetProperty("album").GetString());
        Assert.Equal("", track.GetProperty("tags").GetProperty("genre").GetString());
    }

    [AvaloniaFact]
    public async Task FilesNotSavedOpenTheirDialogWithSaveInCoral()
    {
        var api = Api();
        var saves = new List<TagsBatchSaveDto>();
        api.SaveTags(Arg.Any<IReadOnlyList<TrackTagsChangeDto>>(), Arg.Any<SaveTarget>(), Arg.Any<CancellationToken>(), Arg.Any<bool>())
            .Returns(ci =>
            {
                var to = ci.ArgAt<SaveTarget>(1);
                saves.Add(new TagsBatchSaveDto { Tracks = ci.ArgAt<IReadOnlyList<TrackTagsChangeDto>>(0), SaveTo = to, Remember = ci.ArgAt<bool>(3) });
                return to == SaveTarget.Coral
                    ? Saved(1, File(2, FileOutcome.Saved))
                    : Saved(2, File(1, FileOutcome.Saved), File(2, FileOutcome.NotSaved, "This file is read-only."), File(3, FileOutcome.Saved));
            });
        var view = await ViewShell.Create(api, name: "tag-editor-not-saved");
        var window = view.Window();
        try
        {
            await OpenFromAlbumMenu(view.Shell, window);
            Box(window, "Album artist").Text = "Someone Else";
            var save = Confirm(window);
            await Pump(() => save.IsEffectivelyEnabled);
            save.Command!.Execute(null);
            await Pump(() => view.Shell.Modal is NotSavedDialog);
            await Pump(() => false, TimeSpan.FromMilliseconds(300));

            var texts = Texts(window);
            foreach (var text in new[] { "1 file not saved", "2 files saved.", "02 - Quiet Harbour (feat. Guest Person).flac", "This file is read-only.", "Save in Coral", "Done" })
                Assert.Contains(text, texts);
            Assert.Equal("Saved 2 files.", view.Shell.Toast?.Text);
            Snap(window, "tag-editor-not-saved");

            // Save in Coral sends only that file's change, only into Coral; the file leaves the list.
            var inCoral = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Save in Coral" && b.IsEffectivelyVisible);
            inCoral.Command!.Execute(null);
            await Pump(() => saves.Count == 2 && !Texts(window).Contains("This file is read-only."));
            Assert.Equal(SaveTarget.Coral, saves[1].SaveTo);
            // Save in Coral once leaves "Save to" as it was
            Assert.False(saves[1].Remember);
            Assert.True(saves[0].Remember);
            var only = Assert.Single(saves[1].Tracks);
            Assert.Equal(Tracks[1].Id, only.TrackId);
            Assert.Equal(new Dictionary<string, string> { ["album_artist"] = "Someone Else" }, only.Tags);
            Assert.Equal("Saved 1 file.", view.Shell.Toast?.Text);

            window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Done").Command!.Execute(null);
            Assert.Null(view.Shell.Modal);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>One track named with underscores: find and replace cleans the name, Coral picks the template that then fits.</summary>
    [AvaloniaFact]
    public async Task OneTrackFillFromFilename()
    {
        var api = Api();
        var raw = Tags(2) with { FileName = "Test_Artist_-_Quiet_Harbour.mp3", Tags = [Tag("title", "Test_Artist_-_Quiet_Harbour")] };
        api.ReadTags(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns([raw]);
        IReadOnlyList<TrackTagsChangeDto>? sent = null;
        api.SaveTags(Arg.Do<IReadOnlyList<TrackTagsChangeDto>>(c => sent = c), Arg.Any<SaveTarget>(), Arg.Any<CancellationToken>(), Arg.Any<bool>()).Returns(Saved(1));
        var view = await ViewShell.Create(api, name: "tag-editor-one");
        var window = view.Window();
        try
        {
            view.Shell.TrackMenu(new TrackTarget(Tracks[1])).Single(e => e.Label == "Edit tags").Pick!();
            await Pump(() => view.Shell.Modal is TagEditorDialog && window.GetVisualDescendants().OfType<TagEditorView>().Any());
            await Pump(() => false, TimeSpan.FromMilliseconds(400));
            var editor = Assert.IsType<TagEditorDialog>(view.Shell.Modal);
            // One file: Title, Artist and the numbers for all, and no track table.
            Assert.Equal("Test_Artist_-_Quiet_Harbour", Box(window, "Title").Text);
            Assert.Contains("Track number", Texts(window));
            Snap(window, "tag-editor-one");

            Press(window, "Fill from filename");
            await Pump(() => Texts(window).Contains("Becomes"));
            Assert.Equal(["Number, artist, title", "Artist and title", "Number and title"], editor.TemplatesMenu().Select(e => e.Label));
            Assert.Contains("The template does not match this filename", Texts(window));
            Box(window, "Find in filename").Text = "_";
            await Pump(() => Texts(window).Contains("TestArtist-QuietHarbour"));
            Snap(window, "tag-editor-fill-nothing");

            Box(window, "Replace with").Text = " ";
            await Pump(() => Box(window, "Title").Text == "Quiet Harbour");
            Assert.Contains("Space", Texts(window));
            Assert.Contains("Test Artist - Quiet Harbour", Texts(window));
            Assert.Equal("{artist} - {title}", editor.NamesTemplate);
            Assert.Equal("Test Artist", Box(window, "Artist").Text);
            Assert.DoesNotContain("The template does not match this filename", Texts(window));
            Snap(window, "tag-editor-fill-one");

            Press(window, "UPPER");
            await Pump(() => Box(window, "Title").Text == "QUIET HARBOUR");
            // Typed while filling: it stays, whatever the template does
            Box(window, "Album").Text = "Typed Album";
            Box(window, "Artist").Text = "Typed Artist";
            Press(window, "As is");
            await Pump(() => Box(window, "Title").Text == "Quiet Harbour");
            Assert.Equal("Typed Artist", Box(window, "Artist").Text);

            // Undo fill takes back only what the filename filled
            Press(window, "Undo fill");
            Assert.False(editor.Filling);
            Assert.Equal("Test_Artist_-_Quiet_Harbour", Box(window, "Title").Text);
            Assert.Equal("Typed Artist", Box(window, "Artist").Text);
            Assert.Equal("Typed Album", Box(window, "Album").Text);

            // Done keeps the values, also of a tag the file didn't have, and Save sends them with the typed ones
            Press(window, "Fill from filename");
            await Pump(() => Boxes(window, "Find in filename").Count == 1);
            Box(window, "Find in filename").Text = "_";
            Box(window, "Replace with").Text = " ";
            Box(window, "Template").Text = "{mix} - {title}";
            await Pump(() => Boxes(window, "MIX").Count == 1);
            Press(window, "Done");
            await editor.ConfirmCommand.ExecuteAsync(null);
            Assert.Equal(new Dictionary<string, string> { ["title"] = "Quiet Harbour", ["artist"] = "Typed Artist", ["album"] = "Typed Album", ["mix"] = "Test Artist" },
                Assert.Single(sent!).Tags);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Ctrl+Down and Ctrl+Up go to the same column of the next and previous track, and stay at the ends.</summary>
    [AvaloniaFact]
    public async Task CtrlDownAndUpMoveBetweenTracks()
    {
        var view = await ViewShell.Create(Api(), name: "tag-editor-keys");
        var window = view.Window();
        try
        {
            await OpenFromAlbumMenu(view.Shell, window);
            var artists = Boxes(window, "Artist");
            Assert.Contains(TagEditorDialog.TrackKeys, Texts(window));
            void Ctrl(PhysicalKey key) => window.KeyPressQwerty(key, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);

            artists[0].Focus();
            Ctrl(PhysicalKey.ArrowUp);
            Assert.True(artists[0].IsFocused);
            Ctrl(PhysicalKey.ArrowDown);
            Assert.True(artists[1].IsFocused);
            window.KeyTextInput("Typed over");
            Assert.Equal("Typed over", artists[1].Text);
            Ctrl(PhysicalKey.ArrowDown);
            Ctrl(PhysicalKey.ArrowDown);
            Assert.True(artists[2].IsFocused);
            Ctrl(PhysicalKey.ArrowUp);
            Assert.True(artists[1].IsFocused);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Several files: each row shows its filename, a name the template misses says so, and keeps its tags.</summary>
    [AvaloniaFact]
    public async Task SeveralFilesFillFromTheirFilenames()
    {
        var api = Api();
        api.ReadTags(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([Tags(1) with { FileName = "Alpha - One - Dub.flac" }, Tags(2) with { FileName = "Beta - Two - Techno.flac" }, Tags(3) with { FileName = "Other.flac" }]);
        var view = await ViewShell.Create(api, name: "tag-editor-fill-many");
        var window = view.Window();
        try
        {
            var editor = await OpenFromAlbumMenu(view.Shell, window);
            Box(window, "Genre").Text = "Typed";
            Press(window, "Fill from filename");
            Box(window, "Template").Text = "{artist} - {title} - {genre}";
            await Pump(() => Boxes(window, "Title")[0].Text == "One");

            Assert.Equal(["One", "Two", "Copper Field"], Boxes(window, "Title").Select(b => b.Text));
            Assert.Equal(["Alpha", "Beta", "Test Artist"], Boxes(window, "Artist").Select(b => b.Text));
            Assert.Contains("Alpha - One - Dub", Texts(window));
            Assert.Contains("No match", Texts(window));
            Assert.Contains("The template does not match 1 file", Texts(window));
            // A field for all files, with a value of its own for each
            Assert.Equal("Different values", Box(window, "Genre").Watermark);
            Snap(window, "tag-editor-fill-many");
            var changes = editor.TagChanges();
            Assert.Equal([Tracks[0].Id, Tracks[1].Id], changes.Select(c => c.TrackId));
            Assert.Equal(new Dictionary<string, string> { ["genre"] = "Dub", ["title"] = "One", ["artist"] = "Alpha" }, changes[0].Tags);

            Press(window, "Undo fill");
            Assert.Equal("Typed", Box(window, "Genre").Text);
            Assert.Equal("Paper Lantern", Boxes(window, "Title")[0].Text);
            Assert.DoesNotContain("No match", Texts(window));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>A save that empties the open album's page goes to the album its tracks are on now.</summary>
    [AvaloniaFact]
    public async Task AfterAnAlbumChangeTheAppGoesToTheNewAlbum()
    {
        var api = Api();
        var newAlbum = Guid.NewGuid();
        api.SaveTags(Arg.Any<IReadOnlyList<TrackTagsChangeDto>>(), Arg.Any<SaveTarget>(), Arg.Any<CancellationToken>(), Arg.Any<bool>())
            .Returns(Saved(3, File(1, FileOutcome.Saved), File(2, FileOutcome.Saved), File(3, FileOutcome.Saved))
                with { AlbumMoves = [new AlbumMoveDto { From = AlbumId, To = newAlbum }] });
        var view = await ViewShell.Create(api, name: "tag-editor-follow");
        var window = view.Window();
        try
        {
            view.Shell.OpenAlbum(AlbumId);
            var editor = await OpenFromAlbumMenu(view.Shell, window);
            Box(window, "Album").Text = "Made Up Album (Deluxe)";
            await Pump(() => Confirm(window).IsEffectivelyEnabled);
            await editor.ConfirmCommand.ExecuteAsync(null);
            await Pump(() => view.Shell.CurrentPage is AlbumPageViewModel { Id: var id } && id == newAlbum);
            Assert.Equal(newAlbum, Assert.IsType<AlbumPageViewModel>(view.Shell.CurrentPage).Id);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>A save that fails opens the editor again, with what was typed and the reason.</summary>
    [AvaloniaFact]
    public async Task ASaveThatFailsOpensTheEditorAgain()
    {
        var api = Api();
        var answer = new TaskCompletionSource<TagsSaveResultDto>();
        api.SaveTags(Arg.Any<IReadOnlyList<TrackTagsChangeDto>>(), Arg.Any<SaveTarget>(), Arg.Any<CancellationToken>(), Arg.Any<bool>()).Returns(_ => answer.Task);
        var view = await ViewShell.Create(api, name: "tag-editor-failed");
        var window = view.Window();
        try
        {
            var editor = await OpenFromAlbumMenu(view.Shell, window);
            Box(window, "Album").Text = "Made Up Album (Deluxe)";
            await Pump(() => Confirm(window).IsEffectivelyEnabled);
            _ = editor.ConfirmCommand.ExecuteAsync(null);
            Assert.Null(view.Shell.Modal);

            answer.SetException(new CoralApiException(new ApiError { Error = "The disk is full." }, System.Net.HttpStatusCode.Conflict));
            await Pump(() => Texts(window).Contains("The disk is full."));
            Assert.Same(editor, view.Shell.Modal);
            Assert.Null(view.Shell.Toast);
            Assert.Equal("Made Up Album (Deluxe)", Box(window, "Album").Text);
            Assert.True(Confirm(window).IsEffectivelyEnabled);
            Snap(window, "tag-editor-failed");
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Save closes the editor; a long save says how far it is in a toast.</summary>
    [AvaloniaFact]
    public async Task SaveClosesTheEditor_AndALongSaveSaysHowFarItIs()
    {
        var api = Api();
        var answer = new TaskCompletionSource<TagsSaveResultDto>();
        api.SaveTags(Arg.Any<IReadOnlyList<TrackTagsChangeDto>>(), Arg.Any<SaveTarget>(), Arg.Any<CancellationToken>(), Arg.Any<bool>()).Returns(_ => answer.Task);
        api.SaveProgress(Arg.Any<CancellationToken>()).Returns(new SaveProgressDto { Kind = SaveKind.Tags, Done = 1, Total = 3 });
        var view = await ViewShell.Create(api, name: "tag-editor-progress");
        var window = view.Window();
        try
        {
            var editor = await OpenFromAlbumMenu(view.Shell, window);
            Box(window, "Album").Text = "Made Up Album (Deluxe)";
            await Pump(() => Confirm(window).IsEffectivelyEnabled);
            _ = editor.ConfirmCommand.ExecuteAsync(null);
            Assert.Null(view.Shell.Modal);
            await Pump(() => view.Shell.Toast?.Text == "Saving · 1 of 3");
            Snap(window, "tag-editor-saving");
            Assert.Equal("Saving · 1 of 3", view.Shell.Toast?.Text);

            answer.SetResult(Saved(3, File(1, FileOutcome.Saved), File(2, FileOutcome.Saved), File(3, FileOutcome.Saved)));
            await Pump(() => view.Shell.Toast?.Text == "Saved 3 files.");
            Assert.Equal("Saved 3 files.", view.Shell.Toast?.Text);
            await Pump(() => false, TimeSpan.FromMilliseconds(700));
            Assert.Equal("Saved 3 files.", view.Shell.Toast?.Text);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Closing with changes asks first, and Keep editing goes back as it was.</summary>
    [AvaloniaFact]
    public async Task ClosingWithChangesAsksFirst()
    {
        var view = await ViewShell.Create(Api(), name: "tag-editor-discard");
        var window = view.Window();
        try
        {
            var editor = await OpenFromAlbumMenu(view.Shell, window);
            // No change: Cancel closes at once
            editor.CancelCommand.Execute(null);
            Assert.Null(view.Shell.Modal);

            editor = await OpenFromAlbumMenu(view.Shell, window);
            Box(window, "Album").Text = "Made Up Album (Deluxe)";
            await Pump(() => Boxes(window, "Album").Count == 1);
            Assert.Equal("Made Up Album (Deluxe)", Box(window, "Album").Text);

            view.Shell.CloseModalCommand.Execute(null);
            var ask = Assert.IsType<ConfirmDialog>(view.Shell.Modal);
            Assert.Equal("Discard your changes?", ask.Title);
            Assert.Equal("Keep editing", ask.CancelLabel);
            Assert.Equal("Discard", ask.ConfirmLabel);
            await Pump(() => Texts(window).Contains("Keep editing"));
            Snap(window, "tag-editor-discard");

            // Keep editing (Esc or its button): the same editor with the typed value
            view.Shell.CloseModalCommand.Execute(null);
            Assert.Same(editor, view.Shell.Modal);
            await Pump(() => Boxes(window, "Album").Count == 1);
            Assert.Equal("Made Up Album (Deluxe)", Box(window, "Album").Text);

            editor.CancelCommand.Execute(null);
            ask = Assert.IsType<ConfirmDialog>(view.Shell.Modal);
            await ask.ConfirmCommand.ExecuteAsync(null);
            Assert.Null(view.Shell.Modal);
        }
        finally
        {
            window.Close();
        }
    }

    private static void Press(Window w, string label) =>
        w.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == label && b.IsEffectivelyVisible).Command!.Execute(null);

    private static Button Confirm(Window w) => w.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ConfirmButton");

    private static List<TextBox> Boxes(Window w, string name) =>
        w.GetVisualDescendants().OfType<TextBox>().Where(b => AutomationProperties.GetName(b) == name && b.IsEffectivelyVisible).ToList();

    private static TextBox Box(Window w, string name) => Boxes(w, name).Single();

    private static List<string> Texts(Window w) =>
        w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text is not null).Select(t => t.Text!)
            .Concat(w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content is string).Select(b => (string)b.Content!)).ToList();

    private sealed class Recorder(string answer) : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public string? Path { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Method = request.Method;
            Path = request.RequestUri!.AbsolutePath;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, System.Text.Encoding.UTF8, "application/json") };
        }
    }

    private static void Snap(Window window, string name)
    {
        if (string.IsNullOrEmpty(Out)) return;
        Directory.CreateDirectory(Out);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.CaptureRenderedFrame()?.Save(Path.Combine(Out, name + ".png"));
    }

    private static async Task Pump(Func<bool> until, TimeSpan? max = null)
    {
        var end = DateTime.UtcNow + (max ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(20);
        }
    }
}
