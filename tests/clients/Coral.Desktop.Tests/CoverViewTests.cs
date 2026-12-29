using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>
/// The cover of an album, drawn by the real views over the fake API: seen large by everyone, added, replaced and removed
/// by admins, from the album page and from the tag editor.
/// </summary>
[Collection(nameof(Snapshots))]
public class CoverViewTests
{
    private static readonly Guid AlbumId = Guid.NewGuid();
    private static readonly List<SimpleTrackDto> Tracks = [.. new[] { "One", "Two", "Three" }.Select(t => Make.Track(t, AlbumId))];
    // Drawn by Avalonia, so every test here is an AvaloniaFact: a plain Fact that ran first failed the whole class
    private static readonly byte[] Blue = Png(40);

    private static byte[] Png(int size)
    {
        using var picture = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        var stream = new MemoryStream();
        picture.Save(stream);
        return stream.ToArray();
    }

    private static AlbumDto Album(string? cover = "/art/1") => new()
    {
        Id = AlbumId, Name = "Low Tide", ReleaseYear = 2021, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false, Genres = [], Artists = [], Tracks = Tracks,
        Artworks = cover is null ? null : new ArtworkDto { Small = cover, Medium = cover, Original = cover, Colors = [] },
    };

    private static TagsSaveResultDto Saved(int saved = 3, params FileResultDto[] results) => new() { Results = results, Saved = saved, CanUndo = true, AlbumMoves = [], SaveId = "save-1" };
    private static FileResultDto ReadOnly(Guid track, string file = "01.flac") =>
        new() { TrackId = track, FileName = file, Outcome = FileOutcome.NotSaved, Reason = "This file is read-only.", CanSaveInCoral = true };

    private sealed record CoverSave(byte[]? Picture, CoverTarget SaveTo, IReadOnlyList<Guid>? TrackIds, string? SaveId);

    /// <summary>The app on the album's page, with each cover save kept and answered by <see cref="Answer"/>.</summary>
    private sealed class App : IAsyncDisposable
    {
        public required ViewShell View { get; init; }
        public required MainWindow Window { get; init; }
        public required List<CoverSave> Saves { get; init; }
        public Func<int, Task<TagsSaveResultDto>> Answer { get; set; } = _ => Task.FromResult(Saved());
        public ShellViewModel Shell => View.Shell;
        public ICoralApi Api => View.Api;
        public CoverDialog Cover => Assert.IsType<CoverDialog>(Shell.Modal);

        public static async Task<App> Open(bool admin = true, bool folder = true, string? cover = "/art/1")
        {
            var api = Make.Api(admin);
            App? app = null;
            List<CoverSave> saves = [];
            api.Album(AlbumId, Arg.Any<CancellationToken>()).Returns(Album(cover));
            // Nothing answers there: each cover shows the note
            api.Resolve(Arg.Any<string?>()).Returns(ci => ci.ArgAt<string?>(0) is { } path ? new Uri(new Uri("http://127.0.0.1:1/"), path) : null);
            api.AlbumCover(AlbumId, Arg.Any<CancellationToken>()).Returns(new AlbumCoverDto { Folder = folder });
            api.SaveAlbumCover(AlbumId, Arg.Any<byte[]?>(), Arg.Any<CoverTarget>(), Arg.Any<IReadOnlyList<Guid>?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(ci =>
            {
                saves.Add(new CoverSave(ci.ArgAt<byte[]?>(1), ci.ArgAt<CoverTarget>(2), ci.ArgAt<IReadOnlyList<Guid>?>(3), ci.ArgAt<string?>(4)));
                return app!.Answer(saves.Count);
            });
            api.UndoTags(Arg.Any<CancellationToken>()).Returns(Saved());
            api.ReadTags(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(ci => ci.ArgAt<IReadOnlyList<Guid>>(0).Select(id => Tags(id)).ToList());
            api.TagEditorSettings(Arg.Any<CancellationToken>()).Returns(new TagEditorSettingsDto { SaveTo = SaveTarget.Files, RecentNameTemplates = [] });
            api.PreviewCredits(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns([]);
            var view = await ViewShell.Create(api, name: "cover");
            app = new App { View = view, Window = view.Window(), Saves = saves };
            view.Shell.OpenAlbum(AlbumId);
            await Pump(() => view.Shell.CurrentPage is AlbumPageViewModel { Tracks.Count: 3 });
            await Pump(() => false, 300);
            return app;
        }

        // The dialog comes after the page under it
        public T Named<T>(string name) where T : Control => Window.GetVisualDescendants().OfType<T>().Last(c => c.Name == name && c.IsEffectivelyVisible);
        public Button Button(string text) => Window.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && (b.Content as string == text || AutomationProperties.GetName(b) == text));
        public bool Shows(string text) => Window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);

        public Point Middle(Control c) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), Window)!.Value;

        /// <summary>A real click with the mouse.</summary>
        public void Click(Control c)
        {
            Window.MouseMove(Middle(c));
            Window.MouseDown(Middle(c), MouseButton.Left);
            Window.MouseUp(Middle(c), MouseButton.Left);
        }

        public async Task OpenCover()
        {
            Click(Named<Button>("CoverButton"));
            await Pump(() => Shell.Modal is CoverDialog);
            await Pump(() => false, 200);
        }

        public Task Pick(byte[] file) => Cover.Take(() => Task.FromResult<Stream?>(new MemoryStream(file)));

        public Task Key(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPress(key, modifiers, PhysicalKey.None, null);
            return Pump(() => false, 200);
        }

        public void Drag(Control over, RawDragEventType type, params IStorageItem[] files)
        {
            var data = new DataTransfer();
            foreach (var file in files) data.Add(DataTransferItem.CreateFile(file));
            Window.DragDrop(Middle(over), type, data, DragDropEffects.Copy);
        }

        /// <summary>The editor on the first track of the album, with a new title typed.</summary>
        public async Task<TagEditorDialog> EditTags(params SimpleTrackDto[] tracks)
        {
            await Shell.OpenTagEditor(() => Task.FromResult<IReadOnlyList<SimpleTrackDto>>(tracks), null, null);
            await Pump(() => false, 300);
            var editor = Assert.IsType<TagEditorDialog>(Shell.Modal);
            var title = Window.GetVisualDescendants().OfType<TextBox>().First(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Title");
            title.Text = "Typed";
            return editor;
        }

        public ValueTask DisposeAsync()
        {
            Window.Close();
            return ValueTask.CompletedTask;
        }
    }

    private static TrackTagsDto Tags(Guid id, string stamp = "old", string title = "One") => new()
    {
        TrackId = id, FileName = "01.flac", Folder = "", Format = "FLAC", Writable = true, Stamp = stamp, AppData = [],
        Tags = [new TagValueDto { Key = "title", Value = title, CoralOnly = false, Count = 1 }, new TagValueDto { Key = "album", Value = "Low Tide", CoralOnly = false, Count = 1 }],
    };

    private static IStorageFile File(string name, byte[] bytes)
    {
        var file = Substitute.For<IStorageFile>();
        file.Name.Returns(name);
        file.OpenReadAsync().Returns(_ => new MemoryStream(bytes));
        return file;
    }

    private static async Task Pump(Func<bool> until, int max = 10_000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(max);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(10);
        }
    }

    [AvaloniaFact]
    public async Task APictureIsSavedForTheAlbumAndUndoTakesItBack()
    {
        await using var app = await App.Open();
        var page = (AlbumPageViewModel)app.Shell.CurrentPage!;
        var before = page.Cover;
        await app.OpenCover();
        await app.Pick(Blue);
        await Pump(() => app.Shows($"40 × 40 · {DownloadFormat.Size(Blue.Length)}"));
        Assert.True(app.Shows($"40 × 40 · {DownloadFormat.Size(Blue.Length)}"));
        app.Click(app.Button("Folder"));
        await Pump(() => false, 100);
        app.Click(app.Named<Button>("SaveButton"));
        await Pump(() => app.Shell.Modal is null);

        var save = Assert.Single(app.Saves);
        Assert.Equal((CoverTarget.Folder, null, null), (save.SaveTo, save.TrackIds, save.SaveId));
        Assert.Equal(Blue, save.Picture);
        Assert.Equal("Saved the cover.", app.Shell.Toast?.Text);
        // Another address: no picture kept in memory is shown for it
        var after = page.Cover;
        Assert.NotEqual(before, after);
        Assert.Equal(after, app.Named<Button>("CoverButton").GetVisualDescendants().OfType<Views.Controls.Cover>().Single().Source);

        await app.Shell.UndoToastCommand.ExecuteAsync(null);
        await app.Api.Received(1).UndoTags(Arg.Any<CancellationToken>());
        Assert.NotEqual(after, page.Cover);

        // The next time it starts at Files again
        await app.OpenCover();
        Assert.Equal(CoverTarget.Files, app.Cover.SaveTo);
    }

    [AvaloniaFact]
    public async Task RemoveSendsNoPictureAndFolderIsOfferedOnlyWhenTheServerSaysSo()
    {
        await using var app = await App.Open(folder: false);
        await app.OpenCover();
        app.Click(app.Button("Remove"));
        await Pump(() => app.Shows("The cover will be removed."));
        Assert.Equal(["Files", "Only Coral"], app.Cover.SaveToChoices.Select(c => c.Label));
        app.Click(app.Button("Undo"));
        await Pump(() => !app.Cover.HasChange);
        app.Click(app.Button("Remove"));
        await Pump(() => app.Cover.HasChange);
        app.Click(app.Button("Only Coral"));
        await Pump(() => app.Cover.SaveTo == CoverTarget.Coral);
        app.Cover.SaveCommand.Execute(null);
        await Pump(() => app.Shell.Modal is null);
        Assert.Equal(new CoverSave(null, CoverTarget.Coral, null, null), Assert.Single(app.Saves));
    }

    [AvaloniaFact]
    public async Task APictureIsDroppedOnTheAlbumsCoverOrAnywhereOverTheDialog()
    {
        await using var app = await App.Open();
        var cover = app.Named<Button>("CoverButton");
        app.Drag(cover, RawDragEventType.DragEnter, File("a.png", Blue));
        Assert.Contains(app.Window.GetVisualDescendants().OfType<Border>(), b => b.Name == "CoverRing" && b.IsVisible);
        app.Drag(cover, RawDragEventType.Drop, File("notes.txt", [1, 2]), File("a.PNG", Blue));
        await Pump(() => app.Shell.Modal is CoverDialog { HasNew: true });
        Assert.Equal(Blue, app.Cover.New!.File);
        Assert.DoesNotContain(app.Window.GetVisualDescendants().OfType<Border>(), b => b.Name == "CoverRing" && b.IsVisible);

        // On the scrim, beside the dialog
        var other = Png(50);
        app.Drag(app.Named<Border>("Scrim"), RawDragEventType.DragEnter, File("b.png", other));
        var corner = new Point(20, 20);
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile(File("b.png", other)));
        app.Window.DragDrop(corner, RawDragEventType.DragOver, data, DragDropEffects.Copy);
        Assert.True(app.Cover.Over);
        app.Window.DragDrop(corner, RawDragEventType.Drop, data, DragDropEffects.Copy);
        await Pump(() => app.Cover.New!.File.Length == other.Length);
        Assert.Equal(other, app.Cover.New!.File);
        Assert.False(app.Cover.Over);

        // A folder has no picture
        app.Drag(app.Named<Button>("PictureButton"), RawDragEventType.DragEnter, Substitute.For<IStorageFolder>());
        app.Drag(app.Named<Button>("PictureButton"), RawDragEventType.Drop, Substitute.For<IStorageFolder>());
        await Pump(() => app.Cover.Problem is not null);
        Assert.Equal("This file is not a picture.", app.Cover.Problem);
        Assert.Equal(other, app.Cover.New!.File);
    }

    [AvaloniaFact]
    public async Task ACopiedFileIsPastedAndCopiedTextDoesNothing()
    {
        await using var app = await App.Open();
        await app.OpenCover();
        await app.Window.Clipboard!.SetTextAsync("words");
        await app.Key(Avalonia.Input.Key.V, RawInputModifiers.Control);
        Assert.False(app.Cover.HasLine);
        await app.Window.Clipboard.SetFileAsync(File("a.png", Blue));
        await app.Key(Avalonia.Input.Key.V, RawInputModifiers.Control);
        await Pump(() => app.Cover.HasNew);
        Assert.Equal(Blue, app.Cover.New!.File);
        // The button that had the focus is gone; the keys still work: Esc closes
        await app.Key(Avalonia.Input.Key.Escape);
        Assert.Null(app.Shell.Modal);
    }

    /// <summary>The clicked choice under Save to is drawn again, so its button is gone with the focus.</summary>
    [AvaloniaTheory]
    [InlineData(Avalonia.Input.Key.Enter)]
    [InlineData(Avalonia.Input.Key.Escape)]
    [InlineData(Avalonia.Input.Key.V)]
    public async Task TheKeysWorkAfterAClickOnSaveTo(Key key)
    {
        await using var app = await App.Open();
        await app.OpenCover();
        await app.Pick(Blue);
        await Pump(() => false, 200);
        app.Click(app.Button("Only Coral"));
        await Pump(() => app.Cover.SaveTo == CoverTarget.Coral);
        await Pump(() => false, 200);
        var other = Png(50);
        await app.Window.Clipboard!.SetFileAsync(File("b.png", other));
        await app.Key(key, key == Avalonia.Input.Key.V ? RawInputModifiers.Control : RawInputModifiers.None);
        if (key == Avalonia.Input.Key.V)
        {
            await Pump(() => app.Cover.New!.File.Length == other.Length, 2000);
            Assert.Equal(other, app.Cover.New!.File);
            // Another picture keeps the choice, and Enter still saves
            await app.Key(Avalonia.Input.Key.Enter);
        }
        Assert.Null(app.Shell.Modal);
        Assert.Equal(key == Avalonia.Input.Key.Escape ? [] : [CoverTarget.Coral], app.Saves.Select(s => s.SaveTo));
    }

    /// <summary>Enter saves as soon as there is something to save, also again after an error.</summary>
    [AvaloniaFact]
    public async Task EnterSavesAPickedPicture()
    {
        await using var app = await App.Open();
        app.Answer = n => n == 1 ? throw new CoralApiException(new ApiError { Error = "No." }, HttpStatusCode.Conflict) : Task.FromResult(Saved());
        await app.OpenCover();
        await app.Pick(Blue);
        await Pump(() => false, 200);
        await app.Key(Avalonia.Input.Key.Enter);
        Assert.Equal("No.", app.Cover.Line);
        await app.Key(Avalonia.Input.Key.Enter);
        Assert.Null(app.Shell.Modal);
        Assert.Equal(2, app.Saves.Count);
    }

    [AvaloniaFact]
    public async Task ThePickersFileIsTheFirstPicture()
    {
        var storage = Substitute.For<IStorageProvider>();
        var picked = File("a.jpg", Blue);
        storage.OpenFilePickerAsync(Arg.Any<FilePickerOpenOptions>()).Returns([], [picked]);
        Assert.Null(await PictureInput.Pick(storage));
        Assert.Equal(Blue.Length, (await PictureInput.Pick(storage))!.Length);
    }

    [AvaloniaFact]
    public async Task WhatGoesWrongIsSaidInTheDialogWhichStaysOpen()
    {
        await using var app = await App.Open();
        app.Answer = n => n switch
        {
            1 => throw new CoralApiException(new ApiError { Error = "The change could not be saved." }, HttpStatusCode.Conflict),
            2 => throw new InvalidOperationException("boom"),
            _ => Task.FromResult(Saved()),
        };
        await app.OpenCover();
        await app.Pick("notes"u8.ToArray());
        Assert.Equal("This file is not a picture.", app.Cover.Line);
        await app.Pick(Blue[..40]);
        Assert.Equal("This file is not a picture.", app.Cover.Line);
        await app.Pick(new byte[CoverDialog.MaxBytes + 1]);
        Assert.Equal("This picture is too large.", app.Cover.Line);
        await app.Cover.Take(() => throw new IOException("the picker failed"));
        Assert.Equal("Something went wrong.", app.Cover.Line);
        await app.Pick(Blue);
        Assert.Null(app.Cover.Problem);
        // Cancel in the picker, and a file that is no picture, keep the picture picked before
        await app.Cover.Take(() => Task.FromResult<Stream?>(null));
        await app.Pick("notes"u8.ToArray());
        Assert.True(app.Cover.HasNew);

        await app.Cover.SaveCommand.ExecuteAsync(null);
        await Pump(() => app.Shows("The change could not be saved."));
        Assert.True(app.Shows("The change could not be saved."));
        await app.Cover.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Coral could not save the cover.", app.Cover.Line);
        await app.Cover.SaveCommand.ExecuteAsync(null);
        Assert.Null(app.Shell.Modal);
        Assert.Equal(3, app.Saves.Count);
    }

    [AvaloniaFact]
    public async Task ASaveThatRunsKeepsTheDialogUntilItsAnswer()
    {
        await using var app = await App.Open();
        var answer = new TaskCompletionSource<TagsSaveResultDto>();
        app.Answer = _ => answer.Task;
        await app.OpenCover();
        await app.Pick(Blue);
        await Pump(() => false, 200);
        app.Click(app.Named<Button>("SaveButton"));
        await Pump(() => app.Cover.Busy);
        var cover = app.Cover;
        Assert.False(app.Button("Cancel").IsEffectivelyEnabled);
        Assert.False(app.Button("Undo").IsEffectivelyEnabled);
        await app.Key(Avalonia.Input.Key.Escape);
        app.Shell.CloseModalCommand.Execute(null);
        await app.Pick(Png(50));
        Assert.Same(cover, app.Shell.Modal);
        Assert.Equal(Blue, cover.New!.File);

        answer.SetException(new CoralApiException(new ApiError { Error = "No." }, HttpStatusCode.Conflict));
        await Pump(() => !cover.Busy);
        await Pump(() => false, 200);
        Assert.Equal("No.", cover.Line);
        await app.Key(Avalonia.Input.Key.Escape);
        Assert.Null(app.Shell.Modal);
    }

    [AvaloniaFact]
    public async Task SaveInCoralJoinsTheFirstSaveAndItsErrorIsOnTheFilesLine()
    {
        await using var app = await App.Open();
        // An image in a read-only folder has no track: the empty id
        app.Answer = n => n == 2
            ? throw new CoralApiException(new ApiError { Error = "The last change is not done yet." }, HttpStatusCode.Conflict)
            : Task.FromResult(n == 1 ? Saved(0, ReadOnly(Guid.Empty, "cover.jpg")) : Saved());
        await app.OpenCover();
        await app.Pick(Blue);
        app.Cover.SaveTo = CoverTarget.Folder;
        await app.Cover.SaveCommand.ExecuteAsync(null);
        var failed = Assert.IsType<NotSavedDialog>(app.Shell.Modal);
        Assert.Null(app.Shell.Toast);
        var line = Assert.Single(failed.Files);
        Assert.Equal(("cover.jpg", "This file is read-only.", true), (line.FileName, line.Reason, line.CanSaveInCoral));
        await line.SaveInCoralCommand.ExecuteAsync(null);
        Assert.Equal("The last change is not done yet.", line.Reason);
        await line.SaveInCoralCommand.ExecuteAsync(null);
        Assert.Empty(failed.Files);
        Assert.Equal("Saved the cover.", app.Shell.Toast?.Text);
        Assert.Equal((CoverTarget.Coral, "save-1"), (app.Saves[2].SaveTo, app.Saves[2].SaveId));
        Assert.Equal([Guid.Empty], app.Saves[2].TrackIds);
        Assert.Equal(Blue, app.Saves[2].Picture);
    }

    [AvaloniaFact]
    public async Task FromTheTagEditorTheCoverIsForAllTracksAndWhatIsTypedStays()
    {
        await using var app = await App.Open();
        var editor = await app.EditTags(Tracks[0]);
        var small = editor.Cover;
        await app.OpenCover();
        Assert.True(app.Shows("This cover is for all 3 tracks."));
        await app.Key(Avalonia.Input.Key.Escape);
        Assert.Same(editor, app.Shell.Modal);
        Assert.Equal("Typed", app.Window.GetVisualDescendants().OfType<TextBox>().First(b => AutomationProperties.GetName(b) == "Title").Text);

        // One file fails: its dialog also goes back to the editor
        app.Answer = _ => Task.FromResult(Saved(2, ReadOnly(Tracks[1].Id)));
        await app.OpenCover();
        await app.Pick(Blue);
        await app.Cover.SaveCommand.ExecuteAsync(null);
        Assert.IsType<NotSavedDialog>(app.Shell.Modal);
        Assert.NotEqual(small, editor.Cover);
        app.Shell.CloseModalCommand.Execute(null);
        Assert.Same(editor, app.Shell.Modal);

        // The cover save wrote the file: the tags are saved for the file as it is now, unless another app changed it
        List<string?> stamps = [];
        app.Api.SaveTags(Arg.Any<IReadOnlyList<TrackTagsChangeDto>>(), Arg.Any<SaveTarget>(), Arg.Any<CancellationToken>(), Arg.Any<bool>())
            .Returns(ci =>
            {
                stamps.Add(ci.ArgAt<IReadOnlyList<TrackTagsChangeDto>>(0).Single().Stamp);
                return stamps.Count == 1 ? throw new CoralApiException(new ApiError { Error = "No." }, HttpStatusCode.Conflict) : Saved(1);
            });
        app.Api.ReadTags(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns([Tags(Tracks[0].Id, "new")], [Tags(Tracks[0].Id, "newer", "Changed elsewhere")]);
        await editor.ConfirmCommand.ExecuteAsync(null);
        await editor.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(["new", "old"], stamps);
    }

    [AvaloniaFact]
    public async Task ATagSaveThatEndsBehindTheCoverKeepsThePickedPicture()
    {
        await using var app = await App.Open();
        var editor = await app.EditTags(Tracks[0]);
        var saved = new TaskCompletionSource<TagsSaveResultDto>();
        app.Api.SaveTags(Arg.Any<IReadOnlyList<TrackTagsChangeDto>>(), Arg.Any<SaveTarget>(), Arg.Any<CancellationToken>(), Arg.Any<bool>()).Returns(saved.Task);
        var save = editor.ConfirmCommand.ExecuteAsync(null);
        // Save closed the editor: the cover opens from the album's page
        app.Shell.OpenCover(await app.Api.Album(AlbumId));
        await Pump(() => app.Shell.Modal is CoverDialog);
        await app.Pick(Blue);
        var cover = app.Cover;

        saved.SetResult(Saved(1, ReadOnly(Tracks[0].Id)));
        await save;
        Assert.Same(cover, app.Shell.Modal);
        Assert.Equal(Blue, cover.New!.File);
        // The files that failed wait behind it; the editor is done
        app.Shell.CloseModalCommand.Execute(null);
        Assert.IsType<NotSavedDialog>(app.Shell.Modal);
        app.Shell.CloseModalCommand.Execute(null);
        Assert.Null(app.Shell.Modal);
    }

    [AvaloniaFact]
    public async Task AnAlbumThatCannotBeReadShowsWhyAndTracksOfSeveralAlbumsHaveNoCoverToChange()
    {
        await using var app = await App.Open();
        await app.EditTags(Tracks[0]);
        app.Api.Album(AlbumId, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("boom"));
        await app.OpenCover();
        Assert.Equal("Low Tide", app.Cover.Title);
        Assert.True(app.Shows("Coral could not open the cover."));
        Assert.False(app.Cover.CanPick);
        app.Shell.CloseModalCommand.Execute(null);
        app.Shell.Modal = null;

        await app.EditTags(Tracks[0], Make.Track("Elsewhere"));
        Assert.DoesNotContain(app.Window.GetVisualDescendants().OfType<TagEditorView>().Single().GetVisualDescendants().OfType<Button>(), b => b.Name == "CoverButton" && b.IsEffectivelyVisible);
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task WhoCannotChangeTheCoverSeesItAlone(bool admin, bool offline)
    {
        await using var app = await App.Open(admin);
        app.Shell.Offline = offline;
        var cover = app.Named<Button>("CoverButton");
        app.Drag(cover, RawDragEventType.DragEnter, File("a.png", Blue));
        Assert.DoesNotContain(app.Window.GetVisualDescendants().OfType<Border>(), b => b.Name == "CoverRing" && b.IsVisible);
        app.Drag(cover, RawDragEventType.Drop, File("a.png", Blue));
        Assert.Null(app.Shell.Modal);
        await app.OpenCover();
        Assert.False(app.Window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "Under").IsVisible);
        await app.Pick(Blue);
        Assert.False(app.Cover.HasNew);
        await app.Api.DidNotReceive().AlbumCover(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task ACoverChangedInAnotherAppShowsWhenThePageLoadsAgain()
    {
        await using var app = await App.Open(cover: null);
        var page = (AlbumPageViewModel)app.Shell.CurrentPage!;
        await app.OpenCover();
        Assert.Equal("Add cover", app.Cover.ReplaceLabel);
        app.Shell.CloseModalCommand.Execute(null);
        var before = page.Cover;
        await page.Refresh();
        Assert.Equal(before, page.Cover);
        app.Api.Album(AlbumId, Arg.Any<CancellationToken>()).Returns(Album("/art/2"));
        await page.Refresh();
        Assert.NotEqual(before, page.Cover);
    }

    /// <summary>The real client: PUT with a form, made again after a 401.</summary>
    [AvaloniaFact]
    public async Task ASaveSendsTheFormAgainAfterANewToken()
    {
        var handler = new Forms();
        var api = new CoralApi(new Uri("http://203.0.113.5:5036/"), new Tokens("old", "refresh"), _ => { }, () => { }, handler);
        var result = await api.SaveAlbumCover(AlbumId, "picture"u8.ToArray(), CoverTarget.Coral, [Tracks[0].Id, Tracks[1].Id], "save-1");
        Assert.Equal("save-2", result.SaveId);
        Assert.Equal(2, handler.Sent.Count);
        foreach (var sent in handler.Sent)
            Assert.Equal([$"PUT /api/albums/{AlbumId}/cover", "SaveTo=Coral", "Picture=picture", $"TrackIds={Tracks[0].Id}", $"TrackIds={Tracks[1].Id}", "SaveId=save-1"], sent);
        await api.SaveAlbumCover(AlbumId, null, CoverTarget.Files);
        Assert.Equal([$"PUT /api/albums/{AlbumId}/cover", "SaveTo=Files"], handler.Sent[2]);
    }

    /// <summary>The server finishes a save the app stopped waiting for, so the app waits longer than the 15 s of other calls.</summary>
    [AvaloniaFact]
    public async Task ACoverSaveAndUndoWaitLongerThanOtherCalls()
    {
        var api = new CoralApi(new Uri("http://203.0.113.5:5036/"), new Tokens("token", null), _ => { }, () => { }, new Slow());
        var other = Assert.ThrowsAsync<CoralApiException>(() => api.ReadTags([AlbumId]));
        var saves = await Task.WhenAll(api.SaveAlbumCover(AlbumId, Blue, CoverTarget.Files), api.SaveAlbumCover(AlbumId, Blue, CoverTarget.Coral, [Tracks[0].Id], "save-1"), api.UndoTags());
        Assert.All(saves, s => Assert.Equal(1, s.Saved));
        Assert.True((await other).Unreachable);
    }

    private sealed class Slow : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(TimeSpan.FromSeconds(17), ct);
            return Forms.Json("""{"results":[],"saved":1,"canUndo":true,"albumMoves":[]}""");
        }
    }

    private sealed class Forms : HttpMessageHandler
    {
        public List<List<string>> Sent { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("refresh", StringComparison.Ordinal)) return Json("""{"accessToken":"new","refreshToken":"refresh"}""");
            List<string> parts = [$"{request.Method} {request.RequestUri.AbsolutePath}"];
            foreach (var part in (MultipartFormDataContent)request.Content!)
                parts.Add($"{part.Headers.ContentDisposition!.Name}={await part.ReadAsStringAsync(ct)}");
            Sent.Add(parts);
            return request.Headers.Authorization!.Parameter == "old" ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
                : Json("""{"results":[],"saved":1,"canUndo":true,"albumMoves":[],"saveId":"save-2"}""");
        }

        internal static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, System.Text.Encoding.UTF8, "application/json") };
    }
}
