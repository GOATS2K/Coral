using System.Net;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// The tag editor (task 463) drawn by the real views over the fake API, with made-up tracks: opened from the album menu,
/// Save only after a change, the PATCH a save sends, the "not saved" dialog with Save in Coral, and the Tag to filename
/// tab's names from the server. With CORAL_VIEW_OUT set, each frame is saved.
/// </summary>
[Collection(nameof(Snapshots))]
public class TagEditorViewTests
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
            TrackId = t.Id, FileName = $"{n:00} - {t.Title}.flac", Folder = Folder, Format = "FLAC", Writable = true, HasCover = true, Stamp = $"stamp-{n}",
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
            SaveTo = SaveTarget.Files, RecentRenameTemplates = [], RecentNameTemplates = [],
        });
        api.CoverTargets(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(new CoverTargetsDto { FolderOffered = true });
        api.PreviewCredits(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult<IReadOnlyList<CreditDto>>(ci.ArgAt<string?>(1)?.Contains("feat.") == true
                ? [new CreditDto { Name = "Test Artist", Role = "Main" }, new CreditDto { Name = "Guest Person", Role = "Guest" }]
                : [new CreditDto { Name = "Test Artist", Role = "Main" }]));
        api.PreviewFromNames(Arg.Any<FromNamesRequestDto>(), Arg.Any<CancellationToken>()).Returns(new FromNamesPreviewDto { Names = [], Files = [], Misses = 0 });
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
            foreach (var text in new[] { "Edit tags", "Made Up Album", "Test Artist · 3 files", "Tags", "Tag to filename", "Filename to tag", "Cover",
                         "Album", "Album artist", "Year", "Genre", "Other tags", "Add tag", "Save to", "Files", "Only Coral", "Cancel", "Save" })
                Assert.Contains(text, texts);
            // Several files: no Title or Artist field for all, a row each instead; Folder is for a cover only.
            Assert.DoesNotContain("Folder", texts);
            Assert.Equal(3, Boxes(window, "Title").Count);
            Assert.Equal("Different values", Box(window, "Genre").Watermark);
            Assert.Equal("Data of another app, for example Serato", Box(window, "Serato Markers").Text);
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

    [AvaloniaFact]
    public async Task TagToFilenameShowsEachFilesNewNameFromTheServer()
    {
        var api = Api();
        var asked = new List<string>();
        api.PreviewRename(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(ci =>
        {
            var template = ci.ArgAt<string>(1);
            asked.Add(template);
            var named = template == "{title}";
            return new RenamePreviewDto
            {
                Error = null, CoverMoves = false, CueFiles = true, Count = 2,
                Files = Tracks.Select((t, i) => new RenameItemDto
                {
                    TrackId = t.Id, Now = Tags(i + 1).FileName, Name = i == 0 ? Tags(1).FileName : named ? $"{t.Title}.flac" : $"0{i + 1} - Test Artist - {t.Title}.flac",
                    Folder = "", Blocked = false, Needs = [], Moves = false, Changes = i > 0,
                }).ToList(),
            };
        });
        api.Rename(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Saved(2));
        var view = await ViewShell.Create(api, name: "tag-editor-rename");
        var window = view.Window();
        try
        {
            var editor = await OpenFromAlbumMenu(view.Shell, window);
            // The first ready-made template every file has the tags for.
            Assert.Equal("{track} - {artist} - {title}", editor.RenameTemplate);
            window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Tag to filename").Command!.Execute(null);
            await Pump(() => Texts(window).Contains("02 - Test Artist - Quiet Harbour (feat. Guest Person).flac"));
            await Pump(() => false, TimeSpan.FromMilliseconds(200));
            Assert.Equal(["{track} - {artist} - {title}"], asked);

            var texts = Texts(window);
            Assert.Contains("Same name", texts);
            Assert.Contains("Now 03 - Copper Field.flac", texts);
            Assert.Contains("Other apps, such as Rekordbox, lose renamed files.", texts);
            Assert.Contains("Coral does not change .cue files.", texts);
            // Renames go into the files: no Save to.
            Assert.DoesNotContain("Save to", texts);
            Assert.Equal("Rename 2 files", Confirm(window).Content);
            Snap(window, "tag-editor-rename");

            // The Templates menu: the ready-made ones.
            var templates = window.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == "Templates" && b.IsEffectivelyVisible);
            Assert.Equal(["Number, artist, title", "Artist and title", "Number and title", "Album folder, numbered"], editor.TemplatesMenu().Select(e => e.Label));
            templates.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Snap(window, "tag-editor-templates");
            foreach (var menu in window.GetVisualDescendants().OfType<ContextMenu>().ToList()) menu.Close();
            foreach (var layer in window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.OverlayLayer>())
            foreach (var menu in layer.GetVisualDescendants().OfType<ContextMenu>().ToList()) menu.Close();

            // A new template: the names come again from the server, a moment after typing.
            Boxes(window, "Template").First(b => b.IsEffectivelyVisible).Text = "{title}";
            await Pump(() => Texts(window).Contains("Paper Lantern.flac") || Texts(window).Contains("Copper Field.flac"));
            Assert.Equal("{title}", asked[^1]);
            Assert.Contains("Copper Field.flac", Texts(window));

            var rename = Confirm(window);
            await Pump(() => rename.IsEffectivelyEnabled);
            rename.Command!.Execute(null);
            await Pump(() => view.Shell.Modal is null);
            await api.Received(1).Rename(Arg.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(Tracks.Select(t => t.Id))), "{title}", Arg.Any<CancellationToken>());
            Assert.Equal("Renamed 2 files.", view.Shell.Toast?.Text);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task OneTrackFilenameToTagAndCover()
    {
        var api = Api();
        api.ReadTags(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns([Tags(2)]);
        var asked = new List<FromNamesRequestDto>();
        api.PreviewFromNames(Arg.Any<FromNamesRequestDto>(), Arg.Any<CancellationToken>()).Returns(ci =>
        {
            var request = ci.ArgAt<FromNamesRequestDto>(0);
            asked.Add(request);
            return new FromNamesPreviewDto
            {
                Names = ["TRACK", "TITLE"], Misses = 0,
                Files = [new FromNamesItemDto
                {
                    TrackId = Tracks[1].Id, FileName = Tags(2).FileName, Values = ["02", request.Case == NameCase.Upper ? "QUIET HARBOUR" : "Quiet Harbour"],
                    Changes = new Dictionary<string, string> { ["title"] = request.Case == NameCase.Upper ? "QUIET HARBOUR" : "Quiet Harbour" },
                }],
            };
        });
        api.SaveTags(Arg.Any<IReadOnlyList<TrackTagsChangeDto>>(), Arg.Any<SaveTarget>(), Arg.Any<CancellationToken>(), Arg.Any<bool>()).Returns(Saved(1));
        api.SaveCover(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<SaveTarget>(), Arg.Any<CancellationToken>()).Returns(Saved(1));
        var view = await ViewShell.Create(api, name: "tag-editor-one");
        var window = view.Window();
        try
        {
            view.Shell.TrackMenu(new TrackTarget(Tracks[1])).Single(e => e.Label == "Edit tags").Pick!();
            await Pump(() => view.Shell.Modal is TagEditorDialog && window.GetVisualDescendants().OfType<TagEditorView>().Any());
            await Pump(() => false, TimeSpan.FromMilliseconds(400));
            var editor = Assert.IsType<TagEditorDialog>(view.Shell.Modal);
            // One file: Title, Artist and the numbers for all, and no track table.
            Assert.Equal("Quiet Harbour (feat. Guest Person)", Box(window, "Title").Text);
            Assert.Equal("Test Artist", Box(window, "Artist").Text);
            Assert.Contains("Track number", Texts(window));
            Assert.Equal("Quiet Harbour (feat. Guest Person)", editor.Title);
            Snap(window, "tag-editor-one");

            window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Filename to tag").Command!.Execute(null);
            await Pump(() => Texts(window).Contains("Quiet Harbour"));
            // As Coral.Web: the first template that fits the most names.
            Assert.Equal("{artist} - {title}", editor.NamesTemplate);
            foreach (var text in new[] { "Find", "Replace with", "Case", "As is", "Title Case", "Sentence case", "lower", "UPPER", "Track number", "Title", "02" })
                Assert.Contains(text, Texts(window));
            window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "UPPER").Command!.Execute(null);
            await Pump(() => Texts(window).Contains("QUIET HARBOUR"));
            Assert.Equal(NameCase.Upper, asked[^1].Case);
            Snap(window, "tag-editor-names");
            var save = Confirm(window);
            Assert.True(save.IsEffectivelyEnabled);

            // Cover: Folder is offered, a picked picture is new until saved.
            window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Cover").Command!.Execute(null);
            await Pump(() => Texts(window).Contains("Folder"));
            Assert.Equal("Save cover", save.Content);
            Assert.False(save.IsEffectivelyEnabled);
            editor.TakePicture(Picture(), "new-cover.png");
            await Pump(() => save.IsEffectivelyEnabled);
            Assert.Contains("64 × 64 · 1 KB", Texts(window));
            window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Folder").Command!.Execute(null);
            Snap(window, "tag-editor-cover");
            save.Command!.Execute(null);
            await Pump(() => view.Shell.Modal is null);
            await api.Received(1).SaveCover(Arg.Is<IReadOnlyList<Guid>>(ids => ids.Single() == Tracks[1].Id), Arg.Any<byte[]>(), "new-cover.png", SaveTarget.Folder,
                Arg.Any<CancellationToken>());
            Assert.Equal("Saved the cover.", view.Shell.Toast?.Text);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>A 64 px picture, as a PNG file holds it.</summary>
    private static byte[] Picture()
    {
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(64, 64));
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return stream.ToArray();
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

    /// <summary>A long save says how far it is; closing the editor doesn't stop it, and a toast takes the progress.</summary>
    [AvaloniaFact]
    public async Task ALongSaveSaysHowFarItIs_AndGoesOnWhenTheEditorCloses()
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
            await Pump(() => editor.Saving == "Saving · 1 of 3");
            Assert.Equal("Saving · 1 of 3", editor.Saving);
            Assert.Contains("Saving · 1 of 3", Texts(window));
            Snap(window, "tag-editor-saving");

            // Esc: no question while it saves, and the toast shows how far it is
            view.Shell.CloseModalCommand.Execute(null);
            Assert.Null(view.Shell.Modal);
            await Pump(() => view.Shell.Toast?.HasProgress == true);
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

    /// <summary>Tags typed on the Tags tab stay when the Tag to filename tab renames: the editor stays open for them.</summary>
    [AvaloniaFact]
    public async Task TagsTypedOnAnotherTab_StayAfterARename()
    {
        var api = Api();
        api.PreviewRename(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new RenamePreviewDto
        {
            Files = Tracks.Select((t, i) => new RenameItemDto
            {
                TrackId = t.Id, Now = Tags(i + 1).FileName, Name = $"New {i + 1}.flac", Folder = "", Blocked = false, Needs = [], Moves = false, Changes = true,
            }).ToList(),
            Error = null, CoverMoves = false, CueFiles = false, Count = 3,
        });
        api.Rename(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Saved(3, File(1, FileOutcome.Saved), File(2, FileOutcome.Saved), File(3, FileOutcome.Saved)));
        var view = await ViewShell.Create(api, name: "tag-editor-tabs-kept");
        var window = view.Window();
        try
        {
            var editor = await OpenFromAlbumMenu(view.Shell, window);
            Box(window, "Genre").Text = "Dub";
            editor.Tab = TagTab.Rename;
            await Pump(() => editor.ConfirmCommand.CanExecute(null));
            await editor.ConfirmCommand.ExecuteAsync(null);

            Assert.Same(editor, view.Shell.Modal);
            Assert.Equal(TagTab.Tags, editor.Tab);
            Assert.All(editor.TagChanges(), c => Assert.Equal("Dub", c.Tags["genre"]));
            Assert.Equal(3, editor.TagChanges().Count);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Typed values stay across tabs; closing with changes asks first, and Keep editing goes back as it was.</summary>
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
            editor.Tab = TagTab.Rename;
            editor.Tab = TagTab.Tags;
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

    private static Button Confirm(Window w) => w.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ConfirmButton");

    private static List<TextBox> Boxes(Window w, string name) =>
        w.GetVisualDescendants().OfType<TextBox>().Where(b => AutomationProperties.GetName(b) == name).ToList();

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
